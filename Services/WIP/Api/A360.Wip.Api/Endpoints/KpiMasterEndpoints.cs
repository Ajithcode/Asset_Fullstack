using System.Text;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Security;
using A360.Wip.Api.Contracts;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using static A360.Wip.Api.Endpoints.WipEndpointHelpers;

namespace A360.Wip.Api.Endpoints;

/// <summary>
/// KPI Configuration API of the WIP / Operations module: the KPI library (code, metric &amp; calculation, target and
/// thresholds, assignment, status), their actual values (readings) and the dashboard. Scoped to the signed-in user's
/// client. Readings are entered or imported, or posted by the calculation engine (connectivity work); a reading in
/// red raises an alert when the KPI's Alerts setting is on.
/// </summary>
public static class KpiMasterEndpoints
{
    private const string EntityName = "KpiMaster";
    private const string CsvHeader = "KPI Code,KPI Name,Category,Metric,Calculation,Unit,Direction,Target,Amber From,Assigned To,Status,Frequency,Description";

    public static RouteGroupBuilder MapKpiMasterEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/kpi-masters")
            .WithTags("KpiMasters");

        group.MapGet("", GetKpisAsync).WithName("GetKpiMasters");
        group.MapGet("/summary", GetSummaryAsync).WithName("GetKpiMasterSummary");
        group.MapGet("/filter-options", GetFilterOptionsAsync).WithName("GetKpiMasterFilterOptions");
        group.MapGet("/next-code", GetNextCodeAsync).WithName("GetNextKpiMasterCode");
        group.MapGet("/export", ExportAsync).WithName("ExportKpiMasters");
        group.MapGet("/import-template", GetImportTemplate).WithName("GetKpiMasterImportTemplate");
        group.MapPost("/import", ImportAsync).WithName("ImportKpiMasters").DisableAntiforgery();
        group.MapGet("/assignments", GetAssignmentsAsync).WithName("GetKpiMasterAssignments");
        group.MapGet("/readings", GetReadingsAsync).WithName("GetKpiReadings");
        group.MapGet("/readings/export", ExportReadingsAsync).WithName("ExportKpiReadings");
        group.MapGet("/asset/{assetId}", GetByAssetAsync).WithName("GetKpiMastersByAssetId");
        group.MapGet("/{id}", GetByIdAsync).WithName("GetKpiMasterById");
        group.MapGet("/{id}/readings", GetKpiReadingsAsync).WithName("GetKpiMasterReadings");
        group.MapGet("/{id}/trend", GetTrendAsync).WithName("GetKpiMasterTrend");

        group.MapPost("", CreateAsync).WithName("CreateKpiMaster");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateKpiMaster");
        group.MapPatch("/{id}/status", UpdateStatusAsync).WithName("UpdateKpiMasterStatus");
        group.MapPost("/{id}/duplicate", DuplicateAsync).WithName("DuplicateKpiMaster");
        group.MapPost("/{id}/readings", RecordReadingAsync).WithName("RecordKpiReading");
        group.MapDelete("/{id}/readings/{readingId}", DeleteReadingAsync).WithName("DeleteKpiReading");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteKpiMaster");
        group.MapPost("/bulk-delete", BulkDeleteAsync).WithName("BulkDeleteKpiMasters");

        return group;
    }

    // ------------------------------------------------------------------ queries

    /// <summary>
    /// The grid (Library / Configuration / Targets &amp; Thresholds tabs). Filters: search (code, name, metric,
    /// calculation), category, status, assignedTo, performance (Green / Amber / Red / No Data), frequency.
    /// sortBy: kpiCode (default), kpiName, category, target, assignedTo, status, lastValue, score, updatedAt.
    /// </summary>
    private static async Task<IResult> GetKpisAsync(
        IKpiMasterRepository repository,
        IJobMasterRepository jobMasters,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? category = null,
        string? status = null,
        string? assignedTo = null,
        string? performance = null,
        string? frequency = null,
        string? sortBy = null,
        string? sortDir = null,
        int page = 1,
        int pageSize = 10)
    {
        (page, pageSize) = Paging(page, pageSize);
        var rows = Sort(await QueryAsync(repository, jobMasters, currentUser, search, category, status, assignedTo, performance, frequency, cancellationToken), sortBy, sortDir);
        return Results.Ok(new KpiPageResponse(PageOf(rows, page, pageSize), rows.Count, page, pageSize));
    }

    /// <summary>The cards and the dashboard charts (see <see cref="KpiSummaryResponse"/>). category / assignedTo narrow them.</summary>
    private static async Task<IResult> GetSummaryAsync(
        IKpiMasterRepository repository,
        IKpiReadingRepository readings,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? category = null,
        string? assignedTo = null)
    {
        var clientId = ClientOf(currentUser);
        var kpis = (await repository.GetAllForClientAsync(clientId, null, cancellationToken))
            .Where(k => Clean(category) is null || Same(k.Category ?? KpiDefaults.DefaultCategory, category))
            .Where(k => Clean(assignedTo) is null || Same(k.AssignedTo ?? KpiDefaults.DefaultTeam, assignedTo))
            .ToList();

        var now = DateTime.UtcNow;
        var today = now.Date;
        var windowStart = today.AddDays(-29);
        var previousStart = windowStart.AddDays(-30);
        var byId = kpis.ToDictionary(k => k.Id);

        var all = (await readings.GetMeasuredAsync(clientId, null, previousStart, today.AddDays(1), cancellationToken))
            .Where(r => byId.ContainsKey(r.KpiMasterId))
            .ToList();

        var active = kpis.Where(k => KpiStatuses.Of(k.Status) == KpiStatuses.Active).ToList();

        double? Overall(DateTime from, DateTime to)
        {
            var scores = active
                .Select(k => all.LastOrDefault(r => r.KpiMasterId == k.Id && r.MeasuredAt >= from && r.MeasuredAt < to) is { } r
                    ? KpiMath.Score(r.Value, r.Target ?? k.ThresholdGreen, KpiDefaults.IsLowerBetter(k))
                    : null)
                .OfType<double>()
                .ToList();

            return scores.Count == 0 ? null : Math.Round(scores.Average(), 1);
        }

        var current = Overall(windowStart, today.AddDays(1));
        var previous = Overall(previousStart, windowStart);

        var overviewRows = active.Select(k => KpiResponse.From(k)).ToList();
        var overview = KpiPerformance.All
            .Select(p =>
            {
                var count = overviewRows.Count(r => r.Performance == p);
                return new KpiOverviewSlice(p, KpiPerformance.Label(p), count, overviewRows.Count == 0 ? 0 : Math.Round(100.0 * count / overviewRows.Count, 1));
            })
            .ToList();

        var trend = Enumerable.Range(0, 30)
            .Select(i => windowStart.AddDays(i))
            .Select(day =>
            {
                var ofDay = all.Where(r => r.MeasuredAt >= day && r.MeasuredAt < day.AddDays(1)).Select(r => KpiReadingResponse.From(r, byId[r.KpiMasterId])).ToList();
                var scores = ofDay.Select(r => r.Score).OfType<double>().ToList();

                return new KpiTrendPoint(day, day.ToString("dd MMM"), scores.Count == 0 ? null : Math.Round(scores.Average(), 1), ofDay.Count,
                    ofDay.Count(r => r.Performance == KpiPerformance.Green), ofDay.Count(r => r.Performance == KpiPerformance.Amber), ofDay.Count(r => r.Performance == KpiPerformance.Red));
            })
            .ToList();

        var byCategory = Merge(KpiDefaults.Categories, kpis.Select(k => k.Category))
            .Select(c =>
            {
                var ofCategory = kpis.Where(k => Same(k.Category ?? KpiDefaults.DefaultCategory, c)).Select(k => KpiResponse.From(k)).ToList();
                var scores = ofCategory.Where(k => k.Status == KpiStatuses.Active).Select(k => k.Score).OfType<double>().ToList();
                return new KpiCategoryCount(c, ofCategory.Count, ofCategory.Count(k => k.Status == KpiStatuses.Active), scores.Count == 0 ? null : Math.Round(scores.Average(), 1));
            })
            .ToList();

        return Results.Ok(new KpiSummaryResponse(
            kpis.Count,
            active.Count,
            kpis.Count(k => KpiStatuses.Of(k.Status) == KpiStatuses.Paused),
            kpis.Count(k => KpiStatuses.Of(k.Status) == KpiStatuses.Inactive),
            current,
            previous,
            current is { } c && previous is { } p ? Math.Round(c - p, 1) : null,
            overview,
            trend,
            byCategory));
    }

    private static async Task<IResult> GetFilterOptionsAsync(IKpiMasterRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var kpis = await repository.GetAllForClientAsync(ClientOf(currentUser), null, cancellationToken);

        return Results.Ok(new
        {
            Categories = Merge(KpiDefaults.Categories, kpis.Select(k => k.Category)),
            DefaultCategory = KpiDefaults.DefaultCategory,
            Statuses = KpiStatuses.All,
            DefaultStatus = KpiStatuses.Active,
            AssignedTo = Merge(KpiDefaults.Teams, kpis.Select(k => k.AssignedTo)),
            DefaultAssignedTo = KpiDefaults.DefaultTeam,
            Directions = KpiDefaults.Directions,
            Units = Merge(KpiDefaults.Units, kpis.Select(k => k.Unit)),
            DefaultUnit = KpiDefaults.DefaultUnit,
            Frequencies = KpiDefaults.Frequencies,
            DefaultFrequency = KpiDefaults.DefaultFrequency,
            WidgetTypes = KpiDefaults.WidgetTypes,
            DataSources = KpiDefaults.DataSources,
            Performance = KpiPerformance.All.Select(p => new { Value = p, Label = KpiPerformance.Label(p) }),
            AlertSeverities = AlertDefaults.Severities,
            DefaultTarget = KpiDefaults.DefaultTarget,
            DefaultAmberFrom = KpiDefaults.DefaultAmberFrom
        });
    }

    /// <summary>The code a new KPI of this category would get, e.g. KPI-PRO-006.</summary>
    private static async Task<IResult> GetNextCodeAsync(IKpiMasterRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken, string? category = null) =>
        Results.Ok(new { KpiCode = await NextCodeAsync(repository, ClientOf(currentUser), Clean(category) ?? KpiDefaults.DefaultCategory, cancellationToken) });

    private static async Task<IResult> ExportAsync(
        IKpiMasterRepository repository,
        IJobMasterRepository jobMasters,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? category = null,
        string? status = null,
        string? assignedTo = null,
        string? performance = null,
        string? frequency = null,
        string? sortBy = null,
        string? sortDir = null)
    {
        var rows = Sort(await QueryAsync(repository, jobMasters, currentUser, search, category, status, assignedTo, performance, frequency, cancellationToken), sortBy, sortDir);

        return CsvFile(
            "kpis",
            CsvHeader + ",Green,Amber,Red,Last Value,Last Value At,Performance,Score",
            rows.Select(k => new[]
            {
                Csv(k.KpiCode), Csv(k.KpiName), Csv(k.Category), Csv(k.Metric), Csv(k.Calculation), Csv(k.Unit), Csv(k.Direction), Num(k.Target), Num(k.AmberFrom),
                Csv(k.AssignedTo), Csv(k.Status), Csv(k.Frequency), Csv(k.Description), Csv(k.GreenText), Csv(k.AmberText), Csv(k.RedText),
                Num(k.LastValue), Date(k.LastValueAt), Csv(k.PerformanceLabel), Num(k.Score, "0.#")
            }));
    }

    /// <summary>An empty import file with the columns Import reads, and one example row.</summary>
    private static IResult GetImportTemplate() =>
        CsvFile("kpi-import-template", CsvHeader, [[
            string.Empty, "Output Achievement", "Production / Output", "Output Achievement %", Csv("Actual Output / Planned Output × 100"), "%",
            KpiDefaults.HigherIsBetter, "98", "95", "Operations", "Active", "Daily", Csv("Share of the planned output produced")
        ]]);

    /// <summary>
    /// Import: a CSV file (multipart field "file", or a text/csv body) with the template's columns, or JSON
    /// { rows: [...] }. KPI Code blank = a new code. A row whose code exists is updated when updateExisting is true
    /// (form field / query / JSON), else skipped. Each row is checked like Add KPI; bad rows are reported, not saved.
    /// </summary>
    private static async Task<IResult> ImportAsync(
        HttpRequest http,
        IKpiMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken,
        bool? updateExisting = null)
    {
        List<SaveKpiRequest> rows;
        var update = updateExisting ?? false;
        string? requestUser = null;

        try
        {
            if (http.HasFormContentType)
            {
                var form = await http.ReadFormAsync(cancellationToken);
                var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();

                if (file is null)
                {
                    return Invalid("File", "Attach a CSV file.");
                }

                using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8);
                rows = ParseCsv(await reader.ReadToEndAsync(cancellationToken));
                update = updateExisting ?? bool.TryParse(form["updateExisting"], out var u) && u;
            }
            else if (http.ContentType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true)
            {
                var body = await http.ReadFromJsonAsync<ImportKpisRequest>(cancellationToken);
                rows = body?.Rows ?? [];
                update = updateExisting ?? body?.UpdateExisting ?? false;
                requestUser = body?.UserName;
            }
            else
            {
                using var reader = new StreamReader(http.Body, Encoding.UTF8);
                rows = ParseCsv(await reader.ReadToEndAsync(cancellationToken));
            }
        }
        catch (Exception ex) when (ex is FormatException or System.Text.Json.JsonException or InvalidDataException)
        {
            return Invalid("File", $"The file could not be read: {ex.Message}");
        }

        if (rows.Count == 0)
        {
            return Invalid("Rows", "The file has no KPI rows.");
        }

        var user = currentUser.GetCurrentUser();
        var clientId = user?.ClientId;
        var userName = user?.UserName ?? requestUser;
        var existing = (await repository.GetAllForClientAsync(clientId, null, cancellationToken)).ToList();
        var results = new List<KpiImportRowResult>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var rowNo = i + 2;
            var code = Clean(row.KpiCode);
            var match = code is null ? null : existing.FirstOrDefault(k => Same(k.KpiId, code));

            if (code is not null && !seen.Add(code))
            {
                results.Add(new KpiImportRowResult(rowNo, code, row.KpiName, "Failed", "The code appears twice in the file."));
                continue;
            }

            if (match is not null && !update)
            {
                results.Add(new KpiImportRowResult(rowNo, code, row.KpiName, "Skipped", "A KPI with this code exists."));
                continue;
            }

            var errors = row.Validate(isCreate: match is null);

            if (errors.Count > 0)
            {
                results.Add(new KpiImportRowResult(rowNo, code, row.KpiName, "Failed", string.Join(" ", errors.Values.SelectMany(v => v))));
                continue;
            }

            if (match is not null)
            {
                row.ApplyTo(match);

                if (KpiMath.ThresholdError(match) is { } thresholdError)
                {
                    results.Add(new KpiImportRowResult(rowNo, code, match.KpiName, "Failed", thresholdError));
                    continue;
                }

                match.UpdatedAt = DateTime.UtcNow;
                match.UpdatedBy = userName;
                await repository.UpdateAsync(match.Id, match, cancellationToken);
                await eventLogger.LogAsync(EntityName, match.Id, match.KpiId, EventAction.Updated, cancellationToken);
                results.Add(new KpiImportRowResult(rowNo, match.KpiId, match.KpiName, "Updated", null));
                continue;
            }

            var kpi = NewKpi(row, user, userName);
            kpi.KpiId = code ?? await NextCodeAsync(repository, clientId, kpi.Category!, cancellationToken);

            if (KpiMath.ThresholdError(kpi) is { } error)
            {
                results.Add(new KpiImportRowResult(rowNo, code, kpi.KpiName, "Failed", error));
                continue;
            }

            kpi = await repository.CreateAsync(kpi, cancellationToken);
            existing.Add(kpi);
            seen.Add(kpi.KpiId);
            await eventLogger.LogAsync(EntityName, kpi.Id, kpi.KpiId, EventAction.Created, cancellationToken);
            results.Add(new KpiImportRowResult(rowNo, kpi.KpiId, kpi.KpiName, "Created", null));
        }

        return Results.Ok(new KpiImportResponse(
            results.Count(r => r.Outcome == "Created"),
            results.Count(r => r.Outcome == "Updated"),
            results.Count(r => r.Outcome == "Skipped"),
            results.Count(r => r.Outcome == "Failed"),
            results));
    }

    /// <summary>Assignments tab: the KPIs of each team, with the job templates whose SLA &amp; KPIs section uses them.</summary>
    private static async Task<IResult> GetAssignmentsAsync(IKpiMasterRepository repository, IJobMasterRepository jobMasters, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var clientId = ClientOf(currentUser);
        var kpis = await repository.GetAllForClientAsync(clientId, null, cancellationToken);
        var templates = await jobMasters.GetByKpiMasterIdsAsync(clientId, kpis.Select(k => k.Id).ToList(), cancellationToken);

        var templatesOf = kpis.ToDictionary(
            k => k.Id,
            k => templates.Where(t => t.Kpis.Any(x => x.KpiMasterId == k.Id))
                .Select(t => new { t.Id, t.TemplateCode, t.TemplateName, Target = t.Kpis.First(x => x.KpiMasterId == k.Id).TargetValue })
                .ToList());

        return Results.Ok(kpis
            .GroupBy(k => k.AssignedTo ?? KpiDefaults.DefaultTeam, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new
            {
                AssignedTo = g.Key,
                Count = g.Count(),
                Active = g.Count(k => KpiStatuses.Of(k.Status) == KpiStatuses.Active),
                Kpis = g.OrderBy(k => k.KpiId, StringComparer.OrdinalIgnoreCase).Select(k =>
                {
                    var row = KpiResponse.From(k, templatesOf[k.Id].Count);
                    return new { row.Id, row.KpiCode, row.KpiName, row.Category, row.Status, row.TargetText, row.Performance, row.PerformanceLabel, Templates = templatesOf[k.Id] };
                })
            }));
    }

    /// <summary>Calculations / Reports tabs: readings of every KPI (or kpiId) in a period (default last 30 days), newest first.</summary>
    private static async Task<IResult> GetReadingsAsync(
        IKpiMasterRepository repository,
        IKpiReadingRepository readings,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? kpiId = null,
        string? performance = null,
        string? period = null,
        DateTime? from = null,
        DateTime? to = null,
        int page = 1,
        int pageSize = 20)
    {
        (page, pageSize) = Paging(page, pageSize, 20, 500);
        var rows = await ReadingRowsAsync(repository, readings, currentUser, kpiId, performance, period, from, to, cancellationToken);
        return Results.Ok(new { Items = PageOf(rows, page, pageSize), Total = rows.Count, Page = page, PageSize = pageSize });
    }

    private static async Task<IResult> ExportReadingsAsync(
        IKpiMasterRepository repository,
        IKpiReadingRepository readings,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? kpiId = null,
        string? performance = null,
        string? period = null,
        DateTime? from = null,
        DateTime? to = null)
    {
        var rows = await ReadingRowsAsync(repository, readings, currentUser, kpiId, performance, period, from, to, cancellationToken);

        return CsvFile(
            "kpi-readings",
            "KPI Code,KPI Name,Measured At,Value,Target,Amber From,Performance,Score,Source,Remarks,Alert",
            rows.Select(r => new[]
            {
                Csv(r.Reading.KpiCode), Csv(r.KpiName), Date(r.Reading.MeasuredAt), Num(r.Reading.Value), Num(r.Reading.Target), Num(r.Reading.AmberFrom),
                Csv(KpiPerformance.Label(r.Reading.Performance)), Num(r.Reading.Score, "0.#"), Csv(r.Reading.Source), Csv(r.Reading.Remarks), Csv(r.Reading.AlertId)
            }));
    }

    private static async Task<IResult> GetByAssetAsync(string assetId, IKpiMasterRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var kpis = await repository.GetByAssetIdAsync(assetId, cancellationToken);
        return Results.Ok(kpis.Where(k => Visible(k, currentUser)).Select(k => KpiResponse.From(k)));
    }

    private static async Task<IResult> GetByIdAsync(string id, IKpiMasterRepository repository, IJobMasterRepository jobMasters, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var (kpi, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (kpi is null)
        {
            return error!;
        }

        var templates = await jobMasters.GetByKpiMasterIdsAsync(kpi.ClientId, [kpi.Id], cancellationToken);
        await eventLogger.LogAsync(EntityName, kpi.Id, kpi.KpiId, EventAction.Viewed, cancellationToken);
        return Results.Ok(KpiResponse.From(kpi, templates.Count));
    }

    private static async Task<IResult> GetKpiReadingsAsync(
        string id,
        IKpiMasterRepository repository,
        IKpiReadingRepository readings,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? period = null,
        DateTime? from = null,
        DateTime? to = null)
    {
        var (kpi, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (kpi is null)
        {
            return error!;
        }

        var window = Window(period, from, to, DateTime.UtcNow);
        var list = await readings.GetMeasuredAsync(kpi.ClientId, kpi.Id, window.From, window.To, cancellationToken);
        return Results.Ok(list.OrderByDescending(r => r.MeasuredAt).Select(r => KpiReadingResponse.From(r, kpi)));
    }

    /// <summary>One KPI's daily trend over the last <paramref name="days"/> days (default 30): the day's last value, its performance and score.</summary>
    private static async Task<IResult> GetTrendAsync(string id, IKpiMasterRepository repository, IKpiReadingRepository readings, ICurrentUserAccessor currentUser, CancellationToken cancellationToken, int days = 30)
    {
        var (kpi, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (kpi is null)
        {
            return error!;
        }

        days = Math.Clamp(days, 1, 366);
        var start = DateTime.UtcNow.Date.AddDays(1 - days);
        var list = await readings.GetMeasuredAsync(kpi.ClientId, kpi.Id, start, null, cancellationToken);

        var points = Enumerable.Range(0, days)
            .Select(i => start.AddDays(i))
            .Select(day =>
            {
                var last = list.LastOrDefault(r => r.MeasuredAt >= day && r.MeasuredAt < day.AddDays(1));
                var row = last is null ? null : KpiReadingResponse.From(last, kpi);
                return new { Date = day, Label = day.ToString("dd MMM"), Value = row?.Value, row?.Performance, row?.Score };
            });

        return Results.Ok(new { Kpi = KpiResponse.From(kpi), Target = kpi.ThresholdGreen, AmberFrom = kpi.ThresholdAmber, Points = points });
    }

    // ------------------------------------------------------------------ commands

    private static async Task<IResult> CreateAsync(SaveKpiRequest request, IKpiMasterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var errors = request.Validate(isCreate: true);

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var user = currentUser.GetCurrentUser();
        var kpi = NewKpi(request, user, user?.UserName ?? request.UserName);

        if (KpiMath.ThresholdError(kpi) is { } thresholdError)
        {
            return Invalid("AmberFrom", thresholdError);
        }

        if (Clean(request.KpiCode) is { } code)
        {
            if (await repository.ValueExistsAsync(kpi.ClientId, "kpi_id", code, null, cancellationToken))
            {
                return Results.Conflict(new { message = $"KPI code '{code}' is already used." });
            }

            kpi.KpiId = code;
        }
        else
        {
            kpi.KpiId = await NextCodeAsync(repository, kpi.ClientId, kpi.Category!, cancellationToken);
        }

        kpi = await repository.CreateAsync(kpi, cancellationToken);

        await eventLogger.LogAsync(EntityName, kpi.Id, kpi.KpiId, EventAction.Created, cancellationToken);
        return Results.Created($"/api/kpi-masters/{kpi.Id}", KpiResponse.From(kpi));
    }

    /// <summary>Edit. The code can be changed to another unused code; target / threshold changes apply to new readings.</summary>
    private static async Task<IResult> UpdateAsync(string id, SaveKpiRequest request, IKpiMasterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var (kpi, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (kpi is null)
        {
            return error!;
        }

        var errors = request.Validate(isCreate: false);

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        if (Clean(request.KpiCode) is { } code && !Same(code, kpi.KpiId))
        {
            if (await repository.ValueExistsAsync(kpi.ClientId, "kpi_id", code, kpi.Id, cancellationToken))
            {
                return Results.Conflict(new { message = $"KPI code '{code}' is already used." });
            }

            kpi.KpiId = code;
        }

        request.ApplyTo(kpi);

        if (KpiMath.ThresholdError(kpi) is { } thresholdError)
        {
            return Invalid("AmberFrom", thresholdError);
        }

        return await SaveAsync(kpi, UserOf(currentUser, request.UserName), repository, eventLogger, cancellationToken);
    }

    /// <summary>Active / Paused / Inactive.</summary>
    private static async Task<IResult> UpdateStatusAsync(string id, UpdateKpiStatusRequest request, IKpiMasterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        if (Clean(request.Status) is not { } status || !KpiStatuses.All.Contains(status, StringComparer.OrdinalIgnoreCase))
        {
            return Invalid("Status", $"Status must be one of: {string.Join(", ", KpiStatuses.All)}.");
        }

        var (kpi, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (kpi is null)
        {
            return error!;
        }

        kpi.Status = KpiStatuses.Of(status);
        return await SaveAsync(kpi, UserOf(currentUser, request.UserName), repository, eventLogger, cancellationToken);
    }

    /// <summary>Copy: same settings, a new code, name "… (Copy)" unless given, no readings.</summary>
    private static async Task<IResult> DuplicateAsync(string id, DuplicateKpiRequest? request, IKpiMasterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var (source, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (source is null)
        {
            return error!;
        }

        var copy = new KpiMaster
        {
            KpiId = await NextCodeAsync(repository, source.ClientId, source.Category ?? KpiDefaults.DefaultCategory, cancellationToken),
            KpiName = Clean(request?.KpiName) ?? $"{source.KpiName} (Copy)",
            Category = source.Category,
            Metric = source.Metric,
            FormulaDefinition = source.FormulaDefinition,
            Unit = source.Unit,
            Direction = source.Direction,
            ThresholdGreen = source.ThresholdGreen,
            ThresholdAmber = source.ThresholdAmber,
            ThresholdRed = source.ThresholdRed,
            AssignedTo = source.AssignedTo,
            Description = source.Description,
            RefreshFrequency = source.RefreshFrequency,
            WidgetType = source.WidgetType,
            DataSource = source.DataSource,
            AlertOnBreach = source.AlertOnBreach,
            AlertSeverity = source.AlertSeverity,
            Status = KpiStatuses.Active,
            ClientId = source.ClientId,
            TenantId = source.TenantId,
            CreatedBy = UserOf(currentUser, request?.UserName),
            CreatedAt = DateTime.UtcNow
        };

        copy = await repository.CreateAsync(copy, cancellationToken);

        await eventLogger.LogAsync(EntityName, copy.Id, copy.KpiId, EventAction.Created, cancellationToken);
        return Results.Created($"/api/kpi-masters/{copy.Id}", KpiResponse.From(copy));
    }

    /// <summary>
    /// Records an actual value (Active KPIs only). The target and amber limit in force are stored with it. When it is the
    /// latest value it updates the grid; when it is red and the KPI's Alerts setting is on, an alert is raised (once:
    /// not while an earlier alert for the KPI is still unresolved).
    /// </summary>
    private static async Task<IResult> RecordReadingAsync(
        string id,
        RecordKpiReadingRequest request,
        IKpiMasterRepository repository,
        IKpiReadingRepository readings,
        IAlertMasterRepository alerts,
        IAlertChannelSettingsRepository channels,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (request.Value is not { } value || double.IsNaN(value) || double.IsInfinity(value))
        {
            return Invalid("Value", "Value is required.");
        }

        if (request.MeasuredAt is { } at && at.ToUniversalTime() > DateTime.UtcNow.AddMinutes(5))
        {
            return Invalid("MeasuredAt", "Measured at cannot be in the future.");
        }

        var (kpi, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (kpi is null)
        {
            return error!;
        }

        if (KpiStatuses.Of(kpi.Status) != KpiStatuses.Active)
        {
            return Results.Conflict(new { message = $"KPI {kpi.KpiId} is {KpiStatuses.Of(kpi.Status)}; activate it to record values." });
        }

        var userName = UserOf(currentUser, request.UserName);
        var reading = await PostReadingAsync(
            kpi, value, request.MeasuredAt?.ToUniversalTime() ?? DateTime.UtcNow, Clean(request.Source) ?? "Manual", Clean(request.Remarks), userName,
            repository, readings, alerts, channels, cancellationToken);

        await eventLogger.LogAsync(EntityName, kpi.Id, kpi.KpiId, EventAction.Updated, cancellationToken);
        return Results.Created($"/api/kpi-masters/{kpi.Id}/readings/{reading.Id}", KpiReadingResponse.From(reading, kpi));
    }

    /// <summary>
    /// Stores a reading for a KPI (manual entry or a System calculation), rates it against the target, raises one
    /// alert when it falls into red (and the KPI alerts on breach), and moves the KPI's latest value forward.
    /// </summary>
    internal static async Task<KpiReading> PostReadingAsync(
        KpiMaster kpi,
        double value,
        DateTime measuredAt,
        string source,
        string? remarks,
        string? userName,
        IKpiMasterRepository repository,
        IKpiReadingRepository readings,
        IAlertMasterRepository alerts,
        IAlertChannelSettingsRepository channels,
        CancellationToken cancellationToken)
    {
        var lower = KpiDefaults.IsLowerBetter(kpi);
        var reading = new KpiReading
        {
            KpiMasterId = kpi.Id,
            KpiCode = kpi.KpiId,
            Value = value,
            MeasuredAt = measuredAt,
            Target = kpi.ThresholdGreen,
            AmberFrom = kpi.ThresholdAmber,
            Performance = KpiMath.PerformanceOf(value, kpi.ThresholdGreen, kpi.ThresholdAmber, lower),
            Source = source,
            Remarks = remarks,
            ClientId = kpi.ClientId,
            TenantId = kpi.TenantId,
            CreatedBy = userName,
            CreatedAt = DateTime.UtcNow
        };

        if (reading.Performance == KpiPerformance.Red && kpi.AlertOnBreach && !await HasOpenAlertAsync(kpi, alerts, cancellationToken))
        {
            var alert = await AlertMasterEndpoints.RaiseAsync(
                new AlertMaster
                {
                    Title = $"{kpi.KpiName} below threshold",
                    Description = $"{kpi.KpiId}: {KpiMath.Format(value, kpi.Unit)} against a target of {(lower ? "≤" : "≥")}{KpiMath.Format(kpi.ThresholdGreen ?? 0, kpi.Unit)}.",
                    Category = AlertCategoryOf(kpi.Category),
                    Severity = kpi.AlertSeverity ?? "High",
                    RelatedType = "KPI",
                    RelatedId = kpi.Id,
                    RelatedTo = kpi.KpiId,
                    RaisedAt = reading.MeasuredAt,
                    Source = "KPI",
                    AssignedTo = kpi.AssignedTo,
                    ClientId = kpi.ClientId,
                    TenantId = kpi.TenantId
                },
                null,
                userName,
                alerts,
                channels,
                cancellationToken);

            reading.AlertId = alert.AlertId;
        }

        reading = await readings.CreateAsync(reading, cancellationToken);

        if (kpi.LastValueAt is null || reading.MeasuredAt >= kpi.LastValueAt)
        {
            kpi.LastValue = reading.Value;
            kpi.LastValueAt = reading.MeasuredAt;
            kpi.UpdatedAt = DateTime.UtcNow;
            kpi.UpdatedBy = userName;
            await repository.UpdateAsync(kpi.Id, kpi, cancellationToken);
        }

        return reading;
    }

    /// <summary>Removes a reading; the KPI's latest value falls back to the one before.</summary>
    private static async Task<IResult> DeleteReadingAsync(string id, string readingId, IKpiMasterRepository repository, IKpiReadingRepository readings, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var (kpi, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (kpi is null)
        {
            return error!;
        }

        var reading = MongoObjectId.IsValid(readingId) ? await readings.GetByIdAsync(readingId, cancellationToken) : null;

        if (reading is null || reading.IsDeleted || reading.KpiMasterId != kpi.Id)
        {
            return Results.NotFound();
        }

        await readings.SoftDeleteAsync(reading.Id, UserOf(currentUser), cancellationToken);

        var latest = await readings.GetLatestAsync(kpi.Id, cancellationToken);
        kpi.LastValue = latest?.Value;
        kpi.LastValueAt = latest?.MeasuredAt;
        await SaveAsync(kpi, UserOf(currentUser), repository, eventLogger, cancellationToken);

        return Results.NoContent();
    }

    /// <summary>Delete (with its readings). Refused (409) while a job template's SLA &amp; KPIs section uses it.</summary>
    private static async Task<IResult> DeleteAsync(string id, IKpiMasterRepository repository, IKpiReadingRepository readings, IJobMasterRepository jobMasters, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var (kpi, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (kpi is null)
        {
            return error!;
        }

        var templates = await jobMasters.GetByKpiMasterIdsAsync(kpi.ClientId, [kpi.Id], cancellationToken);

        if (templates.Count > 0)
        {
            return Results.Conflict(new
            {
                message = $"{kpi.KpiId} is used by {templates.Count} job template(s): {string.Join(", ", templates.Take(5).Select(t => t.TemplateCode))}. Remove it there or set it Inactive.",
                templates = templates.Select(t => new { t.Id, t.TemplateCode, t.TemplateName })
            });
        }

        var userName = UserOf(currentUser);

        if (!await repository.SoftDeleteAsync(kpi.Id, userName, cancellationToken))
        {
            return Results.NotFound();
        }

        await readings.SoftDeleteByKpiAsync([kpi.Id], userName, cancellationToken);
        await eventLogger.LogAsync(EntityName, kpi.Id, kpi.KpiId, EventAction.Deleted, cancellationToken);
        return Results.NoContent();
    }

    /// <summary>Deletes the selected KPIs no job template uses; returns the count and the codes kept.</summary>
    private static async Task<IResult> BulkDeleteAsync(BulkDeleteKpisRequest request, IKpiMasterRepository repository, IKpiReadingRepository readings, IJobMasterRepository jobMasters, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        if (request.Ids is null || request.Ids.Count == 0)
        {
            return Invalid("Ids", "Select at least one KPI.");
        }

        var clientId = ClientOf(currentUser);
        var selected = (await repository.GetAllForClientAsync(clientId, null, cancellationToken)).Where(k => request.Ids.Contains(k.Id)).ToList();
        var templates = await jobMasters.GetByKpiMasterIdsAsync(clientId, selected.Select(k => k.Id).ToList(), cancellationToken);
        var used = templates.SelectMany(t => t.Kpis).Select(k => k.KpiMasterId).OfType<string>().ToHashSet();

        var deletable = selected.Where(k => !used.Contains(k.Id)).Select(k => k.Id).ToList();
        var userName = UserOf(currentUser, request.UserName);
        var deleted = await repository.SoftDeleteManyAsync(deletable, clientId, userName, cancellationToken);
        await readings.SoftDeleteByKpiAsync(deletable, userName, cancellationToken);

        return Results.Ok(new { deleted, keptInUse = selected.Where(k => used.Contains(k.Id)).Select(k => k.KpiId) });
    }

    // ------------------------------------------------------------------ helpers

    private static KpiMaster NewKpi(SaveKpiRequest request, CurrentUser? user, string? userName)
    {
        var kpi = new KpiMaster
        {
            Category = KpiDefaults.DefaultCategory,
            Unit = KpiDefaults.DefaultUnit,
            Direction = KpiDefaults.HigherIsBetter,
            AssignedTo = KpiDefaults.DefaultTeam,
            RefreshFrequency = KpiDefaults.DefaultFrequency,
            DataSource = "Manual",
            Status = KpiStatuses.Active,
            ClientId = user?.ClientId,
            TenantId = user?.TenantId,
            CreatedBy = userName,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        request.ApplyTo(kpi);
        kpi.Category ??= KpiDefaults.DefaultCategory;
        kpi.ThresholdGreen ??= KpiDefaults.DefaultTarget;
        kpi.ThresholdAmber ??= kpi.ThresholdGreen == KpiDefaults.DefaultTarget && !KpiDefaults.IsLowerBetter(kpi) && kpi.Unit == "%"
            ? KpiDefaults.DefaultAmberFrom
            : KpiMath.DefaultAmber(kpi.ThresholdGreen.Value, KpiDefaults.IsLowerBetter(kpi), kpi.Unit);
        kpi.ThresholdRed = kpi.ThresholdAmber;
        return kpi;
    }

    /// <summary>KPI-{category}-NNN; the number runs across categories (KPI-PRO-001, KPI-MNT-002, KPI-WIP-003, …).</summary>
    private static async Task<string> NextCodeAsync(IKpiMasterRepository repository, string? clientId, string category, CancellationToken cancellationToken)
    {
        var highest = await repository.HighestNumberAsync(clientId, "kpi_id", "^KPI-[A-Za-z]+-(\\d+)$", cancellationToken);
        return $"KPI-{KpiDefaults.Abbreviation(category)}-{highest + 1:D3}";
    }

    private static string AlertCategoryOf(string? kpiCategory) => KpiDefaults.Abbreviation(kpiCategory) switch
    {
        "MNT" => "Maintenance",
        "SLA" => "SLA / Delay",
        "SAF" => "Compliance",
        _ => "Operations"
    };

    private static async Task<bool> HasOpenAlertAsync(KpiMaster kpi, IAlertMasterRepository alerts, CancellationToken cancellationToken)
    {
        var open = await alerts.FindAllAsync(
            new AlertQuery(kpi.ClientId, [AlertStatuses.Open, AlertStatuses.Acknowledged, AlertStatuses.InProgress], null, null, "KPI", null, "KPI", null, kpi.KpiId, null, null, null, true),
            cancellationToken);

        return open.Any(a => a.RelatedId == kpi.Id);
    }

    private sealed record ReadingRow(KpiReadingResponse Reading, string KpiName, string? Category);

    private static async Task<List<ReadingRow>> ReadingRowsAsync(
        IKpiMasterRepository repository,
        IKpiReadingRepository readings,
        ICurrentUserAccessor currentUser,
        string? kpiId,
        string? performance,
        string? period,
        DateTime? from,
        DateTime? to,
        CancellationToken cancellationToken)
    {
        var clientId = ClientOf(currentUser);
        var kpis = (await repository.GetAllForClientAsync(clientId, null, cancellationToken)).ToDictionary(k => k.Id);
        var window = period is null && from is null && to is null ? Window("last30Days", null, null, DateTime.UtcNow) : Window(period, from, to, DateTime.UtcNow);
        var target = Clean(kpiId) is { } k ? kpis.Values.FirstOrDefault(x => x.Id == k || Same(x.KpiId, k))?.Id ?? k : null;

        return (await readings.GetMeasuredAsync(clientId, target, window.From, window.To, cancellationToken))
            .Where(r => kpis.ContainsKey(r.KpiMasterId))
            .Select(r => new ReadingRow(KpiReadingResponse.From(r, kpis[r.KpiMasterId]), kpis[r.KpiMasterId].KpiName, kpis[r.KpiMasterId].Category))
            .Where(r => Clean(performance) is null || Same(r.Reading.Performance, performance))
            .OrderByDescending(r => r.Reading.MeasuredAt)
            .ToList();
    }

    /// <summary>Reads the import CSV: the header names the columns (template / export headers, case and spacing ignored).</summary>
    private static List<SaveKpiRequest> ParseCsv(string text)
    {
        var lines = CsvRows(text.TrimStart('﻿')).Where(r => r.Any(c => c.Trim().Length > 0)).ToList();

        if (lines.Count < 2)
        {
            return [];
        }

        static string Key(string header) => new(header.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

        var index = lines[0].Select((h, i) => (Key(h), i)).GroupBy(x => x.Item1).ToDictionary(g => g.Key, g => g.First().i);

        string? Cell(IReadOnlyList<string> row, params string[] names)
        {
            foreach (var name in names)
            {
                if (index.TryGetValue(name, out var i) && i < row.Count && row[i].Trim().Length > 0)
                {
                    return row[i].Trim();
                }
            }

            return null;
        }

        double? Number(IReadOnlyList<string> row, params string[] names)
        {
            var value = Cell(row, names)?.TrimEnd('%').Replace("≥", string.Empty).Replace("≤", string.Empty).Trim();

            if (value is null)
            {
                return null;
            }

            return double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n)
                ? n
                : double.NaN; // reported for the row by Validate
        }

        return lines.Skip(1).Select(row => new SaveKpiRequest(
            KpiName: Cell(row, "kpiname", "name"),
            Category: Cell(row, "category"),
            Metric: Cell(row, "metric"),
            Calculation: Cell(row, "calculation", "formula", "formuladefinition"),
            Unit: Cell(row, "unit"),
            Direction: Cell(row, "direction"),
            Target: Number(row, "target", "targetpercent"),
            AmberFrom: Number(row, "amberfrom", "amber", "amberfrompercent"),
            AssignedTo: Cell(row, "assignedto", "owner"),
            Status: Cell(row, "status"),
            Description: Cell(row, "description"),
            Frequency: Cell(row, "frequency", "refreshfrequency"),
            KpiCode: Cell(row, "kpicode", "code", "kpiid"))).ToList();
    }

    /// <summary>RFC 4180 rows: quoted cells may hold commas, doubled quotes and line breaks.</summary>
    private static IEnumerable<List<string>> CsvRows(string text)
    {
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];

            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    cell.Append(c);
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == ',')
            {
                row.Add(cell.ToString());
                cell.Clear();
            }
            else if (c is '\n' or '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                row.Add(cell.ToString());
                cell.Clear();
                yield return row;
                row = [];
            }
            else
            {
                cell.Append(c);
            }
        }

        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString());
            yield return row;
        }
    }

    private static bool Visible(KpiMaster k, ICurrentUserAccessor currentUser)
    {
        var clientId = ClientOf(currentUser);
        return !k.IsDeleted && (string.IsNullOrWhiteSpace(clientId) || k.ClientId == clientId);
    }

    private static async Task<(KpiMaster? Kpi, IResult? Error)> LoadAsync(string id, IKpiMasterRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return (null, Results.BadRequest(new { message = "Invalid KPI id." }));
        }

        var kpi = await repository.GetByIdAsync(id, cancellationToken);
        return kpi is null || !Visible(kpi, currentUser) ? (null, Results.NotFound()) : (kpi, null);
    }

    private static async Task<IResult> SaveAsync(KpiMaster kpi, string? userName, IKpiMasterRepository repository, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        kpi.UpdatedBy = userName;
        kpi.UpdatedAt = DateTime.UtcNow;

        if (!await repository.UpdateAsync(kpi.Id, kpi, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, kpi.Id, kpi.KpiId, EventAction.Updated, cancellationToken);
        return Results.Ok(KpiResponse.From(kpi));
    }

    private static async Task<List<KpiResponse>> QueryAsync(
        IKpiMasterRepository repository,
        IJobMasterRepository jobMasters,
        ICurrentUserAccessor currentUser,
        string? search,
        string? category,
        string? status,
        string? assignedTo,
        string? performance,
        string? frequency,
        CancellationToken cancellationToken)
    {
        var clientId = ClientOf(currentUser);
        var kpis = await repository.GetAllForClientAsync(clientId, null, cancellationToken);
        var templates = await jobMasters.GetByKpiMasterIdsAsync(clientId, kpis.Select(k => k.Id).ToList(), cancellationToken);
        var usage = templates.SelectMany(t => t.Kpis.Select(k => k.KpiMasterId).OfType<string>().Distinct()).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());

        IEnumerable<KpiResponse> rows = kpis.Select(k => KpiResponse.From(k, usage.GetValueOrDefault(k.Id)));

        if (Clean(category) is { } c) rows = rows.Where(r => Same(r.Category, c));
        if (Clean(status) is { } s) rows = rows.Where(r => Same(r.Status, s));
        if (Clean(assignedTo) is { } a) rows = rows.Where(r => Same(r.AssignedTo, a));
        if (Clean(frequency) is { } f) rows = rows.Where(r => Same(r.Frequency, f));
        if (Clean(performance) is { } p) rows = rows.Where(r => Same(r.Performance, p) || Same(r.PerformanceLabel, p) || (Same(p, "NoData") && r.Performance == KpiPerformance.NoData));

        if (Clean(search) is { } text)
        {
            rows = rows.Where(r => Has(r.KpiCode, text) || Has(r.KpiName, text) || Has(r.Metric, text) || Has(r.Calculation, text) || Has(r.Description, text));
        }

        return rows.ToList();
    }

    private static List<KpiResponse> Sort(List<KpiResponse> rows, string? sortBy, string? sortDir)
    {
        var text = StringComparer.OrdinalIgnoreCase;
        var key = sortBy?.Trim().ToLowerInvariant();
        var desc = IsDescending(sortDir);

        var ordered = key switch
        {
            "kpiname" or "name" => Order(rows, r => r.KpiName, text, desc),
            "category" => Order(rows, r => r.Category, text, desc),
            "target" => Order(rows, r => r.Target, Comparer<double?>.Default, desc),
            "assignedto" => Order(rows, r => r.AssignedTo, text, desc),
            "status" => Order(rows, r => r.Status, text, desc),
            "lastvalue" => Order(rows, r => r.LastValue, Comparer<double?>.Default, desc),
            "score" or "performance" => Order(rows, r => r.Score, Comparer<double?>.Default, desc),
            "updatedat" => Order(rows, r => r.UpdatedAt ?? r.CreatedAt, Comparer<DateTime?>.Default, desc),
            _ => Order(rows, r => r.KpiCode, text, desc)
        };

        return ordered.ThenBy(r => r.KpiCode, text).ToList();
    }
}
