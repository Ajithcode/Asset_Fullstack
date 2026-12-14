using System.Globalization;
using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Verification;
using A360.MovementCustody.Repository.Repositories;
using A360.Repository.Activity;
using A360.Security;
using MongoDB.Bson;
using MongoDB.Driver;
using static A360.MovementCustody.Api.Endpoints.EndpointSupport;

namespace A360.MovementCustody.Api.Reports;

public sealed class MovementCustodyReportSettings
{
    public const string SectionName = "MovementCustodyReports";

    public int DefaultDays { get; set; } = 30;

    public int MaxDays { get; set; } = 366;

    public int PreviewRows { get; set; } = 500;

    // Generated files up to this size are kept with the run for later download.
    public int KeepFileBytes { get; set; } = 5 * 1024 * 1024;

    // How often the scheduler looks for due reports; 0 turns scheduled runs off.
    public int SchedulerMinutes { get; set; } = 5;
}

/// <summary>
/// Movement &amp; Custody Reports: the catalogue and KPIs, Run / Preview, PDF / Excel / CSV downloads, schedules and
/// the generated runs. Rows come from <see cref="ReportDataBuilder"/>; files from <see cref="ReportRenderer"/>.
/// </summary>
public sealed class MovementCustodyReportService(
    IMovementCustodyReportRepository repository,
    ReportDataBuilder builder,
    IRegisteredAssetReader registered,
    ICustodyRecordRepository custodyRecords,
    IAssetCheckOutRepository checkOuts,
    IVerificationSourceReader places,
    MovementCustodyReportSettings settings,
    ICurrentUserAccessor currentUser,
    IEventLogger? eventLogger = null)
{
    public const string EntityName = "MovementCustodyReport";
    private static readonly string[] Days = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];

    // ---------------------------------------------------------------- catalogue

    public async Task<IResult> CatalogueAsync(string? search, string? category, string? clientId, CancellationToken cancellationToken)
    {
        var scope = ClientScope(currentUser, clientId);
        var schedules = await EnsureSchedulesAsync(scope, cancellationToken);
        var runs = await repository.GetRunsAsync(null, scope, DateTime.UtcNow.AddDays(-400), 1000, cancellationToken);
        var items = ReportCatalogue.All.Select(report => Item(report, schedules, runs)).ToList();
        var today = DateTime.UtcNow.Date;
        var shown = items
            .Where(item => string.IsNullOrWhiteSpace(category) || string.Equals(item.Category, category.Trim(), StringComparison.OrdinalIgnoreCase))
            .Where(item => string.IsNullOrWhiteSpace(search)
                           || $"{item.Code} {item.Name} {item.Category} {item.Description} {string.Join(" ", item.DataSources)}".Contains(search.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();
        return Results.Ok(new ReportCatalogueResponse(
            items.Count,
            items.Count(item => item.Schedule.Enabled && item.Schedule.Frequency != ReportFrequency.OnDemand),
            items.Count(item => !item.Schedule.Enabled || item.Schedule.Frequency == ReportFrequency.OnDemand),
            runs.Count(run => run.GeneratedAt >= today),
            ReportCategories.All.Count,
            ReportCategories.All.ToDictionary(name => name, name => items.Count(item => item.Category == name)),
            shown));
    }

    public async Task<IResult> GetAsync(string code, string? clientId, CancellationToken cancellationToken)
    {
        var report = ReportCatalogue.Find(code);
        if (report is null)
        {
            return NotFound(code);
        }

        var scope = ClientScope(currentUser, clientId);
        var schedules = await EnsureSchedulesAsync(scope, cancellationToken);
        var runs = await repository.GetRunsAsync(report.Code, scope, null, 20, cancellationToken);
        var (from, to) = DefaultRange();
        return Results.Ok(new ReportDetailResponse(
            Item(report, schedules, runs),
            report.Columns.Select(column => new ReportColumnResponse(column.Key, column.Label)).ToList(),
            report.Snapshot ? ["Site", "Asset Category", "Custodian"] : ["From", "To", "Site", "Asset Category", "Custodian"],
            from, to,
            runs.Select(MapRun).ToList()));
    }

    public async Task<IResult> OptionsAsync(string? clientId, CancellationToken cancellationToken)
    {
        var scope = ClientScope(currentUser, clientId);
        var sites = await places.GetSitesAsync(null, scope, 500, cancellationToken);
        var categories = (await registered.GetAllAsync(scope, cancellationToken)).Select(asset => asset.Category).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        var custodians = (await custodyRecords.SearchAsync(new CustodyRecordFilter(null, null, null, null, false, scope), cancellationToken)).Select(record => record.Custodian)
            .Concat((await checkOuts.GetAllAsync(scope, cancellationToken)).Select(checkOut => checkOut.CheckedOutTo))
            .Where(custodian => !string.IsNullOrWhiteSpace(custodian.CustodianName))
            .GroupBy(custodian => custodian.CustodianId ?? custodian.CustodianName, StringComparer.OrdinalIgnoreCase)
            .Select(group => new ReportOptionItem(group.Key, group.First().CustodianName))
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return Results.Ok(new ReportOptionsResponse(sites.Select(site => new ReportOptionItem(site.Id, site.Name)).ToList(), categories, custodians,
            ReportCategories.All, ReportFormat.All, ReportFrequency.All));
    }

    // ---------------------------------------------------------------- run / preview / download

    public async Task<IResult> PreviewAsync(string code, ReportRunRequest request, int? limit, CancellationToken cancellationToken)
    {
        var report = ReportCatalogue.Find(code);
        if (report is null)
        {
            return NotFound(code);
        }

        var (filter, errors) = await FilterAsync(request, cancellationToken);
        if (errors is not null)
        {
            return Results.ValidationProblem(errors);
        }

        var table = await builder.BuildAsync(report, filter!, cancellationToken);
        var take = Math.Clamp(limit ?? settings.PreviewRows, 1, 5000);
        return Results.Ok(new ReportPreviewResponse(report.Code, report.Name, ReportRenderer.Describe(table), filter!.From, filter.To, DateTime.UtcNow,
            report.Columns.Select(column => new ReportColumnResponse(column.Key, column.Label)).ToList(),
            table.Rows.Take(take).ToList(), table.Rows.Count, table.Rows.Count > take, table.Summary));
    }

    public async Task<IResult> ExportAsync(string code, string? format, ReportRunRequest request, CancellationToken cancellationToken)
    {
        var report = ReportCatalogue.Find(code);
        if (report is null)
        {
            return NotFound(code);
        }

        var kind = ReportFormat.Normalize(format ?? "csv");
        if (kind is null || !report.Formats.Contains(kind))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Format"] = [$"{report.Name} is available as {string.Join(", ", report.Formats)}."] });
        }

        var (filter, errors) = await FilterAsync(request, cancellationToken);
        if (errors is not null)
        {
            return Results.ValidationProblem(errors);
        }

        var now = DateTime.UtcNow;
        var table = await builder.BuildAsync(report, filter!, cancellationToken);
        var file = ReportRenderer.Render(table, kind, now, Actor(currentUser));
        var run = NewRun(table, kind, file, now, "Manual", Actor(currentUser), []);
        await repository.InsertRunAsync(run, cancellationToken);
        await LogAsync(run, cancellationToken);
        return Results.File(file.Content, file.ContentType, file.FileName);
    }

    public async Task<IResult> RunsAsync(string? code, int? limit, string? clientId, CancellationToken cancellationToken) =>
        Results.Ok((await repository.GetRunsAsync(ReportCatalogue.Find(code)?.Code ?? (string.IsNullOrWhiteSpace(code) ? null : code.Trim()),
            ClientScope(currentUser, clientId), null, limit ?? 50, cancellationToken)).Select(MapRun).ToList());

    public async Task<IResult> DownloadRunAsync(string id, CancellationToken cancellationToken)
    {
        var run = await repository.GetRunAsync(id, cancellationToken);
        if (!Visible(run, currentUser))
        {
            return Results.NotFound(new { message = "Report run not found." });
        }

        return run!.Content is { Length: > 0 } content
            ? Results.File(content, run.ContentType, run.FileName)
            : Results.Conflict(new { message = "This run's file was not kept; run the report again." });
    }

    // ---------------------------------------------------------------- schedules

    public async Task<IResult> GetScheduleAsync(string code, string? clientId, CancellationToken cancellationToken)
    {
        var report = ReportCatalogue.Find(code);
        if (report is null)
        {
            return NotFound(code);
        }

        var schedules = await EnsureSchedulesAsync(ClientScope(currentUser, clientId), cancellationToken);
        return Results.Ok(Schedule(report, schedules.FirstOrDefault(item => item.ReportCode == report.Code)));
    }

    public async Task<IResult> UpdateScheduleAsync(string code, ReportScheduleRequest request, string? clientId, CancellationToken cancellationToken)
    {
        var report = ReportCatalogue.Find(code);
        if (report is null)
        {
            return NotFound(code);
        }

        var scope = ClientScope(currentUser, clientId);
        var schedule = await repository.GetScheduleAsync(report.Code, scope, cancellationToken) ?? Default(report, scope);
        var errors = new Dictionary<string, string[]>();
        var frequency = request.Frequency is null ? schedule.Frequency
            : ReportFrequency.All.FirstOrDefault(item => string.Equals(item.Replace(" ", ""), request.Frequency.Replace(" ", "").Trim(), StringComparison.OrdinalIgnoreCase));
        if (frequency is null)
        {
            errors["Frequency"] = [$"Frequency must be one of: {string.Join(", ", ReportFrequency.All)}."];
        }

        var time = request.Time?.Trim() ?? schedule.Time;
        if (!TimeOnly.TryParseExact(time, ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedTime))
        {
            errors["Time"] = ["Time must be HH:mm (UTC)."];
        }

        var day = request.DayOfWeek is null ? schedule.DayOfWeek : Days.FirstOrDefault(item => item.StartsWith(request.DayOfWeek.Trim(), StringComparison.OrdinalIgnoreCase) && request.DayOfWeek.Trim().Length >= 3);
        if (frequency == ReportFrequency.Weekly && day is null)
        {
            errors["DayOfWeek"] = ["Choose the day of the week."];
        }

        var dayOfMonth = request.DayOfMonth ?? schedule.DayOfMonth;
        if (frequency == ReportFrequency.Monthly && dayOfMonth is not (>= 1 and <= 28))
        {
            errors["DayOfMonth"] = ["Day of month must be between 1 and 28."];
        }

        var formats = request.Formats?.Select(ReportFormat.Normalize).ToList();
        if (formats is not null && (formats.Count == 0 || formats.Any(item => item is null || !report.Formats.Contains(item))))
        {
            errors["Formats"] = [$"Choose from {string.Join(", ", report.Formats)}."];
        }

        var recipients = new List<string>();
        foreach (var recipient in request.Recipients ?? schedule.Recipients)
        {
            var user = await places.GetUserAsync(recipient.Trim(), scope, cancellationToken);
            if (user is null || !user.IsActive)
            {
                errors["Recipients"] = [user is null ? $"'{recipient}' is not a user in User Management." : $"{user.Name} is {user.Status}."];
                break;
            }

            recipients.Add(user.Email ?? user.UserId);
        }

        if (request.SiteId is { Length: > 0 } siteId && await places.GetSiteAsync(siteId.Trim(), scope, cancellationToken) is null)
        {
            errors["SiteId"] = [$"Site '{siteId}' was not found in Master Data."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        schedule.Frequency = frequency!;
        schedule.Time = parsedTime.ToString("HH:mm", CultureInfo.InvariantCulture);
        schedule.DayOfWeek = frequency == ReportFrequency.Weekly ? day : null;
        schedule.DayOfMonth = frequency == ReportFrequency.Monthly ? dayOfMonth : null;
        schedule.Formats = formats?.OfType<string>().Distinct().ToList() ?? (schedule.Formats.Count > 0 ? schedule.Formats : [report.Formats[0]]);
        schedule.Recipients = recipients.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (request.SiteId is not null) schedule.SiteId = Clean(request.SiteId);
        if (request.Category is not null) schedule.Category = Clean(request.Category);
        if (request.Custodian is not null) schedule.Custodian = Clean(request.Custodian);
        schedule.Enabled = request.Enabled ?? schedule.Enabled;
        schedule.NextRunAt = schedule.Enabled && schedule.Frequency != ReportFrequency.OnDemand ? NextRun(schedule, DateTime.UtcNow) : null;
        Stamp(schedule, currentUser);
        await repository.SaveScheduleAsync(schedule, cancellationToken);
        if (eventLogger is not null)
        {
            await eventLogger.LogAsync(EntityName, schedule.Id, $"{report.Code}: schedule {Label(schedule)}", "Schedule Updated", cancellationToken);
        }

        return Results.Ok(Schedule(report, schedule));
    }

    /// <summary>Runs every due schedule (all clients); used by the scheduler.</summary>
    public async Task<int> RunDueSchedulesAsync(DateTime now, CancellationToken cancellationToken)
    {
        var count = 0;
        foreach (var schedule in await repository.GetDueSchedulesAsync(now, cancellationToken))
        {
            var report = ReportCatalogue.Find(schedule.ReportCode);
            var due = schedule.NextRunAt;
            if (report is null || !await repository.TryAdvanceAsync(schedule, due, NextRun(schedule, now), now, cancellationToken))
            {
                continue;
            }

            var to = due ?? now;
            var from = schedule.Frequency switch
            {
                ReportFrequency.Weekly => to.AddDays(-7),
                ReportFrequency.Monthly => to.AddMonths(-1),
                _ => to.AddDays(-1)
            };
            var filter = new ReportFilter(from, to, schedule.SiteId, schedule.Category, schedule.Custodian, schedule.ClientId);
            try
            {
                var table = await builder.BuildAsync(report, filter, cancellationToken);
                foreach (var format in schedule.Formats.DefaultIfEmpty(report.Formats[0]))
                {
                    var file = ReportRenderer.Render(table, format, now, "Scheduler");
                    var run = NewRun(table, format, file, now, "Scheduled", "Scheduler", schedule.Recipients, keep: true);
                    run.ClientId = schedule.ClientId;
                    await repository.InsertRunAsync(run, cancellationToken);
                    count++;
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                await repository.InsertRunAsync(new ReportRun
                {
                    ReportCode = report.Code, ReportName = report.Name, Trigger = "Scheduled", GeneratedAt = now, GeneratedBy = "Scheduler",
                    From = from, To = to, ClientId = schedule.ClientId, Error = exception.Message, FileName = "", Recipients = schedule.Recipients
                }, cancellationToken);
            }
        }

        return count;
    }

    /// <summary>The client's schedules, creating the catalogue defaults it does not have yet.</summary>
    public async Task<IReadOnlyList<ReportSchedule>> EnsureSchedulesAsync(string? clientId, CancellationToken cancellationToken)
    {
        var existing = (await repository.GetSchedulesAsync(clientId, cancellationToken)).ToList();
        foreach (var report in ReportCatalogue.All.Where(report => existing.All(item => item.ReportCode != report.Code)))
        {
            var schedule = Default(report, clientId);
            try
            {
                await repository.SaveScheduleAsync(schedule, cancellationToken);
                existing.Add(schedule);
            }
            catch (MongoException)
            {
                // Created at the same moment by another request.
                if (await repository.GetScheduleAsync(report.Code, clientId, cancellationToken) is { } stored)
                {
                    existing.Add(stored);
                }
            }
        }

        return existing;
    }

    // ---------------------------------------------------------------- helpers

    private async Task<(ReportFilter? Filter, Dictionary<string, string[]>? Errors)> FilterAsync(ReportRunRequest request, CancellationToken cancellationToken)
    {
        var (defaultFrom, defaultTo) = DefaultRange();
        var from = request.From?.ToUniversalTime() ?? defaultFrom;
        var to = request.To?.ToUniversalTime() ?? defaultTo;
        if (to.TimeOfDay == TimeSpan.Zero)
        {
            to = to.AddDays(1).AddMilliseconds(-1);
        }

        var errors = new Dictionary<string, string[]>();
        if (to < from)
        {
            errors["To"] = ["To must not be before From."];
        }
        else if ((to - from).TotalDays > settings.MaxDays)
        {
            errors["To"] = [$"A report covers at most {settings.MaxDays} days."];
        }

        var scope = ClientScope(currentUser, request.ClientId);
        if (!string.IsNullOrWhiteSpace(request.SiteId) && await places.GetSiteAsync(request.SiteId.Trim(), scope, cancellationToken) is null)
        {
            errors["SiteId"] = [$"Site '{request.SiteId}' was not found in Master Data."];
        }

        return errors.Count > 0
            ? (null, errors)
            : (new ReportFilter(from, to, Clean(request.SiteId), Clean(request.Category), Clean(request.Custodian), scope), null);
    }

    private (DateTime From, DateTime To) DefaultRange()
    {
        var today = DateTime.UtcNow.Date;
        return (today.AddDays(1 - settings.DefaultDays), today.AddDays(1).AddMilliseconds(-1));
    }

    private ReportRun NewRun(ReportTable table, string format, RenderedReport file, DateTime now, string trigger, string? by, List<string> recipients, bool keep = false) => new()
    {
        Id = ObjectId.GenerateNewId().ToString(),
        ClientId = table.Filter.ClientId,
        ReportCode = table.Report.Code,
        ReportName = table.Report.Name,
        Trigger = trigger,
        Format = format,
        GeneratedAt = now,
        GeneratedBy = by,
        From = table.Report.Snapshot ? null : table.Filter.From,
        To = table.Report.Snapshot ? null : table.Filter.To,
        SiteId = table.Filter.SiteId,
        Category = table.Filter.Category,
        Custodian = table.Filter.Custodian,
        RowCount = table.Rows.Count,
        FileName = file.FileName,
        ContentType = file.ContentType,
        Content = keep || file.Content.Length <= settings.KeepFileBytes ? file.Content : null,
        HasFile = keep || file.Content.Length <= settings.KeepFileBytes,
        Recipients = recipients,
        CreatedAt = now,
        CreatedBy = by
    };

    private static ReportSchedule Default(ReportDefinition report, string? clientId)
    {
        var schedule = new ReportSchedule
        {
            Id = ObjectId.GenerateNewId().ToString(),
            ClientId = clientId,
            ReportCode = report.Code,
            Frequency = report.Frequency,
            Time = report.Time,
            DayOfWeek = report.DayOfWeek,
            DayOfMonth = report.DayOfMonth,
            Formats = report.Formats.ToList(),
            Enabled = report.Frequency != ReportFrequency.OnDemand,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "system"
        };
        schedule.NextRunAt = schedule.Enabled ? NextRun(schedule, DateTime.UtcNow) : null;
        return schedule;
    }

    /// <summary>The first run time after <paramref name="after"/> (UTC).</summary>
    public static DateTime NextRun(ReportSchedule schedule, DateTime after)
    {
        var time = TimeOnly.TryParseExact(schedule.Time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) ? parsed : new TimeOnly(7, 0);
        var candidate = after.Date.Add(time.ToTimeSpan());
        switch (schedule.Frequency)
        {
            case ReportFrequency.Weekly:
                var target = (DayOfWeek)((Array.IndexOf(Days, schedule.DayOfWeek ?? "Monday") + 1) % 7);
                while (candidate.DayOfWeek != target || candidate <= after) candidate = candidate.AddDays(1);
                return candidate;
            case ReportFrequency.Monthly:
                var day = Math.Clamp(schedule.DayOfMonth ?? 1, 1, 28);
                candidate = new DateTime(after.Year, after.Month, day, time.Hour, time.Minute, 0, DateTimeKind.Utc);
                return candidate > after ? candidate : candidate.AddMonths(1);
            default:
                return candidate > after ? candidate : candidate.AddDays(1);
        }
    }

    private static string Label(ReportSchedule schedule) => schedule.Frequency switch
    {
        ReportFrequency.Daily => $"Daily · {schedule.Time}",
        ReportFrequency.Weekly => $"Weekly · {schedule.DayOfWeek?[..3]} {schedule.Time}",
        ReportFrequency.Monthly => $"Monthly · {Ordinal(schedule.DayOfMonth ?? 1)} {schedule.Time}",
        _ => "On demand"
    };

    private static string Ordinal(int day) => day + (day is 11 or 12 or 13 ? "th" : (day % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    private static ReportScheduleResponse Schedule(ReportDefinition report, ReportSchedule? schedule)
    {
        var value = schedule ?? Default(report, null);
        return new ReportScheduleResponse(value.Enabled ? value.Frequency : ReportFrequency.OnDemand, value.Enabled ? Label(value) : "On demand",
            value.Time, value.DayOfWeek, value.DayOfMonth, value.Formats, value.Recipients, value.SiteId, value.Category, value.Custodian,
            value.Enabled, value.NextRunAt, value.LastRunAt, schedule?.UpdatedAt is null);
    }

    private static ReportCatalogueItem Item(ReportDefinition report, IReadOnlyList<ReportSchedule> schedules, IReadOnlyList<ReportRun> runs) =>
        new(report.Code, report.Name, report.Category, report.Description, report.DataSources, report.Formats, report.Snapshot,
            Schedule(report, schedules.FirstOrDefault(item => item.ReportCode == report.Code)),
            runs.Where(run => run.ReportCode == report.Code && run.Error is null).Select(run => (DateTime?)run.GeneratedAt).Max());

    private static ReportRunResponse MapRun(ReportRun run) => new(
        run.Id, run.ReportCode, run.ReportName, run.Trigger, run.Format, run.GeneratedAt, run.GeneratedBy, run.From, run.To, run.SiteId, run.Category,
        run.Custodian, run.RowCount, run.FileName, run.Error is null && run.HasFile, run.Recipients, run.Error);

    private static IResult NotFound(string code) => Results.NotFound(new { message = $"Report '{code}' is not in the catalogue." });

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private Task LogAsync(ReportRun run, CancellationToken cancellationToken) =>
        eventLogger?.LogAsync(EntityName, run.Id, $"{run.ReportCode} {run.ReportName} ({run.Format}, {run.RowCount} rows)", "Generated", cancellationToken) ?? Task.CompletedTask;
}

/// <summary>Runs scheduled reports when due, after making sure every client with assets has its schedules.</summary>
public sealed class ReportSchedulerWorker(
    IServiceScopeFactory scopes, IMongoDatabase database, MovementCustodyReportSettings settings, ILogger<ReportSchedulerWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (settings.SchedulerMinutes <= 0)
        {
            return;
        }

        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            var seeded = DateTime.MinValue;
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    var service = scope.ServiceProvider.GetRequiredService<MovementCustodyReportService>();
                    if (seeded < DateTime.UtcNow.AddHours(-6))
                    {
                        var clients = await database.GetCollection<BsonDocument>("AssetRegistration")
                            .Distinct<BsonValue>("client_id", Builders<BsonDocument>.Filter.Ne("is_deleted", true)).ToListAsync(stoppingToken);
                        foreach (var clientId in clients.Select(value => value.IsString ? value.AsString : null).Distinct())
                        {
                            await service.EnsureSchedulesAsync(clientId, stoppingToken);
                        }

                        seeded = DateTime.UtcNow;
                    }

                    await service.RunDueSchedulesAsync(DateTime.UtcNow, stoppingToken);
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning(exception, "Movement & Custody report scheduler failed.");
                }

                await Task.Delay(TimeSpan.FromMinutes(settings.SchedulerMinutes), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
