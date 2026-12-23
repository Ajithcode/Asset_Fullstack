using System.Globalization;
using System.Text;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.SlaEngine.Reporting;

/// <summary>
/// Reporting: compliance (targets met in time vs breached) and breach figures, grouped by SLA, module, target, record
/// type or period, the live dashboard, and a CSV export. Clocks count in the period they started in; cancelled ones are
/// left out; excluded breaches count as met. Needs the Shared Platform Services view permission.
/// </summary>
public static class SlaReportEndpoints
{
    private const int MaxDays = 1100;

    public static void MapSlaReportEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/sla-engine/reports").WithTags("SLA Engine · Reporting");
        group.MapGet("/options", () => Results.Ok(new { GroupBy = SlaReportGroups.All, DefaultDays = 30, MaxDays })).WithName("GetSlaReportOptions");
        group.MapGet("/dashboard", DashboardAsync).WithName("GetSlaDashboard");
        group.MapGet("/compliance", ComplianceAsync).WithName("GetSlaCompliance");
        group.MapGet("/compliance/export", ExportAsync).WithName("ExportSlaCompliance");
        group.MapGet("/breaches", BreachesAsync).WithName("GetSlaBreachReport");

        // The Reporting screen: charts, Generate Report (standard / custom) and Recent Reports.
        group.MapGet("/overview", OverviewAsync).WithName("GetSlaReportingOverview");
        group.MapGet("/standard", (SlaEngineSettings settings) => Results.Ok(new
        {
            Standard = SlaStandardReports.All,
            Custom = new
            {
                SlaStandardReports.CustomKind.Key,
                SlaStandardReports.CustomKind.Name,
                SlaStandardReports.CustomKind.Description,
                GroupBy = SlaReportBuilder.CustomGroups
            },
            Formats = SlaReportFormats.All,
            settings.BusinessServices,
            Priorities = SlaPriorityLevels.All,
            DefaultDays = 30,
            SlaPeriod.MaxDays
        })).WithName("GetSlaStandardReports");
        group.MapPost("/generate", GenerateAsync).WithName("GenerateSlaReport");
        group.MapGet("/runs", RunsAsync).WithName("GetRecentSlaReports");
        group.MapGet("/runs/{id}", RunAsync).WithName("GetSlaReportRun");
        group.MapGet("/runs/{id}/download", DownloadAsync).WithName("DownloadSlaReport");
        group.MapDelete("/runs/{id}", DeleteRunAsync).WithName("DeleteSlaReport");
    }

    /// <summary>
    /// The Reporting charts over the records started in the period (default the last 30 days): compliance and its daily
    /// trend, status distribution, breaches by business service, performance by priority.
    /// </summary>
    internal static Task<IResult> OverviewAsync(
        DateTime? from, DateTime? to, string? businessService, string? priority, HttpContext context, SlaTrackerRepository trackers, SlaEngineSettings settings,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var period = SlaPeriod.Of(from, to, DateTime.UtcNow);
            var list = await trackers.ForStatisticsAsync(new SlaTrackerQuery(caller.ClientId, BusinessService: businessService, PriorityLevel: priority,
                StartedFrom: period.From, StartedTo: period.To), settings.MaxStatisticsRecords, cancellationToken);
            var status = SlaStatistics.Count("all", "All", list);
            return Results.Ok(new
            {
                period.From,
                To = period.LastDay,
                status.CompliancePercent,
                Trend = SlaStatistics.ByDay(list).Select(d => new { Day = d.Key, d.Total, d.Breached, d.CompliancePercent }),
                Status = status,
                BreachesByService = SlaStatistics.ByService(list).Select(g => new { Service = g.Label, g.Breached, g.Total }).OrderByDescending(g => g.Breached),
                PerformanceByPriority = SlaStatistics.ByPriority(list).Select(g => new { Priority = g.Label, g.CompliancePercent, g.Total, g.Breached }),
                Truncated = list.Count >= settings.MaxStatisticsRecords
            });
        }, A360Actions.View);

    internal static Task<IResult> GenerateAsync(
        GenerateSlaReportRequest request, HttpContext context, SlaReportBuilder builder, SlaReportRunRepository runs, PlatformUsers users,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var errors = new Dictionary<string, string[]>();
            var kind = SlaStandardReports.Of(request.Type);
            if (kind is null) errors["Type"] = [$"Type is one of {string.Join(", ", SlaStandardReports.All.Select(k => k.Key))} or custom"];
            var format = request.Format is null ? SlaReportFormats.Csv
                : SlaReportFormats.All.FirstOrDefault(f => f.Equals(request.Format.Trim(), StringComparison.OrdinalIgnoreCase)
                                                           || (f == SlaReportFormats.Excel && request.Format.Trim().Equals("xlsx", StringComparison.OrdinalIgnoreCase)));
            if (format is null) errors["Format"] = [$"Format is {string.Join(" or ", SlaReportFormats.All)}"];
            string? groupBy = null;
            if (kind?.Key == SlaStandardReports.Custom)
            {
                groupBy = request.GroupBy is null ? SlaReportGroups.Service
                    : SlaReportBuilder.CustomGroups.FirstOrDefault(g => g.Equals(request.GroupBy.Trim(), StringComparison.OrdinalIgnoreCase));
                if (groupBy is null) errors["GroupBy"] = [$"Group by one of {string.Join(", ", SlaReportBuilder.CustomGroups)}"];
            }

            var name = SlaText.Clean(request.Name);
            if (name?.Length > 150) errors["Name"] = ["Name is at most 150 characters"];
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            var now = DateTime.UtcNow;
            var period = SlaPeriod.Of(request.From, request.To, now);
            var service = SlaText.Clean(request.BusinessService);
            var priority = SlaText.Clean(request.Priority);
            var services = SlaText.List(request.BusinessServices);
            if (services.Count > 50) throw PlatformException.Invalid("At most 50 business services.");
            var table = await builder.BuildAsync(kind!, period, caller.ClientId, service, priority, groupBy, now, cancellationToken, services);
            var content = SlaReportBuilder.Write(table, format!, $"{period.From:dd MMM yyyy} – {period.LastDay:dd MMM yyyy}"
                + (services.Count == 0 ? "" : $" · {string.Join(", ", services)}"));
            if (content.Length > SlaReportBuilder.MaxFileBytes)
            {
                return Results.Json(new { message = "The report is too large; choose a shorter period or a filter." }, statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            var filters = new Dictionary<string, string>();
            if (service is not null) filters["businessService"] = service;
            if (services.Count > 0) filters["businessServices"] = string.Join("; ", services);
            if (priority is not null) filters["priority"] = priority;
            if (groupBy is not null) filters["groupBy"] = groupBy;
            var names = await users.NamesAsync(caller.Actor.Keys, cancellationToken);
            var run = await runs.CreateAsync(new SlaReportRun
            {
                Name = name ?? $"{kind!.Name.Replace(" Report", "")} – {period.From:dd MMM yyyy} to {period.LastDay:dd MMM yyyy}",
                ReportType = kind!.Key, ReportTypeName = kind.Name, From = period.From, To = period.LastDay, Format = format!, Filters = filters,
                FileName = $"sla-{kind.Key}-{period.From:yyyyMMdd}-{period.LastDay:yyyyMMdd}.{SlaReportBuilder.ExtensionOf(format!)}",
                ContentType = SlaReportBuilder.ContentTypeOf(format!), RowCount = table.Rows.Count, SizeBytes = content.Length, Content = content,
                GeneratedByName = caller.Actor.Keys.Select(k => names.GetValueOrDefault(k)).FirstOrDefault(n => n is not null),
                Status = "Generated", ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now,
                UpdatedBy = caller.Actor.Name
            }, cancellationToken);
            await eventLogger.LogAsync("SlaReport", run.Id, run.Name, "Generated", cancellationToken);
            return Results.Created($"/api/sla-engine/reports/runs/{run.Id}", RunRow(run));
        }, A360Actions.View);

    /// <summary>Recent Reports, newest first.</summary>
    internal static Task<IResult> RunsAsync(
        string? type, int? limit, HttpContext context, SlaReportRunRepository runs, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(new
            {
                Items = (await runs.RecentAsync(caller.ClientId, type, limit ?? 20, cancellationToken)).Select(RunRow),
                Total = await runs.CountAsync(caller.ClientId, cancellationToken)
            }), A360Actions.View);

    internal static Task<IResult> RunAsync(
        string id, HttpContext context, SlaReportRunRepository runs, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await runs.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } run ? Results.Ok(RunRow(run)) : Results.NotFound(), A360Actions.View);

    internal static Task<IResult> DownloadAsync(
        string id, HttpContext context, SlaReportRunRepository runs, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await runs.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { Content: { } content } run
                ? Results.File(content, run.ContentType, run.FileName)
                : Results.NotFound(), A360Actions.View);

    /// <summary>Whoever generated the report, or someone with the delete permission, may remove it.</summary>
    internal static Task<IResult> DeleteRunAsync(
        string id, HttpContext context, SlaReportRunRepository runs, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await runs.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } run)
            {
                return Results.NotFound();
            }

            if (run.CreatedBy != caller.Actor.Name && !caller.Allows(A360Actions.Delete))
            {
                return PlatformAccess.Forbidden("Only whoever generated the report may delete it.");
            }

            run.IsDeleted = true;
            run.Content = null;
            run.UpdatedAt = DateTime.UtcNow;
            run.UpdatedBy = caller.Actor.Name;
            await runs.UpdateAsync(run.Id, run, cancellationToken);
            await eventLogger.LogAsync("SlaReport", run.Id, run.Name, "Deleted", cancellationToken);
            return Results.NoContent();
        }, A360Actions.View);

    private static object RunRow(SlaReportRun run) => new
    {
        run.Id,
        run.Name,
        Type = run.ReportTypeName,
        run.ReportType,
        Period = $"{run.From:dd MMM yyyy} – {run.To:dd MMM yyyy}",
        run.From,
        run.To,
        GeneratedOn = run.CreatedAt,
        GeneratedBy = run.GeneratedByName ?? run.CreatedBy,
        run.Format,
        run.FileName,
        run.RowCount,
        run.SizeBytes,
        run.Filters,
        DownloadUrl = $"/api/sla-engine/reports/runs/{run.Id}/download"
    };

    private static Task<IResult> ComplianceAsync(
        DateTime? from, DateTime? to, string? groupBy, string? sourceModule, string? recordType, string? definitionCode, string? targetKey, HttpContext context,
        SlaReportRepository reports, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var query = Query(caller, from, to, groupBy, sourceModule, recordType, definitionCode, targetKey);
            var overall = (await reports.ComplianceAsync(query with { GroupBy = SlaReportGroups.Overall }, cancellationToken)).FirstOrDefault() ?? Empty;
            var rows = await reports.ComplianceAsync(query, cancellationToken);
            return Results.Ok(new { query.From, query.To, query.GroupBy, Overall = overall, Rows = rows });
        }, A360Actions.View);

    private static Task<IResult> BreachesAsync(
        DateTime? from, DateTime? to, string? groupBy, string? sourceModule, string? recordType, string? definitionCode, string? targetKey, HttpContext context,
        SlaReportRepository reports, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var query = Query(caller, from, to, groupBy, sourceModule, recordType, definitionCode, targetKey);
            var overall = (await reports.BreachesAsync(query with { GroupBy = SlaReportGroups.Overall }, cancellationToken)).FirstOrDefault()
                          ?? new SlaBreachReportRow("all", "All", 0, 0, 0, 0, null);
            var rows = await reports.BreachesAsync(query, cancellationToken);
            return Results.Ok(new { query.From, query.To, query.GroupBy, Overall = overall, Rows = rows });
        }, A360Actions.View);

    /// <summary>Live clocks and alerts, compliance over the last 30 days with its daily trend, and the SLAs breached most.</summary>
    private static Task<IResult> DashboardAsync(
        HttpContext context, SlaReportRepository reports, SlaTrackerRepository trackers, SlaBreachRepository breaches, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var query = Query(caller, null, null, SlaReportGroups.Definition, null, null, null, null);
            var byDefinition = await reports.ComplianceAsync(query, cancellationToken);
            return Results.Ok(new
            {
                query.From,
                query.To,
                Clocks = await trackers.CountsAsync(caller.ClientId, null, cancellationToken),
                Alerts = new
                {
                    Open = await breaches.CountAsync(caller.ClientId, SlaBreachStatus.Open, null, cancellationToken),
                    Acknowledged = await breaches.CountAsync(caller.ClientId, SlaBreachStatus.Acknowledged, null, cancellationToken)
                },
                Compliance = (await reports.ComplianceAsync(query with { GroupBy = SlaReportGroups.Overall }, cancellationToken)).FirstOrDefault() ?? Empty,
                Trend = await reports.ComplianceAsync(query with { GroupBy = SlaReportGroups.Day }, cancellationToken),
                MostBreached = byDefinition.Where(r => r.Breached > 0).OrderByDescending(r => r.Breached).ThenBy(r => r.CompliancePercent).Take(5).ToList()
            });
        }, A360Actions.View);

    private static Task<IResult> ExportAsync(
        DateTime? from, DateTime? to, string? groupBy, string? sourceModule, string? recordType, string? definitionCode, string? targetKey, HttpContext context,
        SlaReportRepository reports, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var query = Query(caller, from, to, groupBy, sourceModule, recordType, definitionCode, targetKey);
            var rows = await reports.ComplianceAsync(query, cancellationToken);
            var csv = new StringBuilder("Group,Label,Total,Met,Breached,Pending,Excluded,Compliance %,Avg minutes to meet,Avg paused minutes\r\n");
            foreach (var row in rows)
            {
                csv.Append(string.Join(",", Cell(row.Group), Cell(row.Label), row.Total, row.Met, row.Breached, row.Pending, row.Excluded,
                    Number(row.CompliancePercent), Number(row.AverageMinutesToMeet), Number(row.AveragePausedMinutes))).Append("\r\n");
            }

            var name = $"sla-compliance-{query.GroupBy}-{query.From:yyyyMMdd}-{query.To.AddDays(-1):yyyyMMdd}.csv";
            return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray(), "text/csv", name);
        }, A360Actions.View);

    /// <summary>From / to as whole UTC days ([from, to] inclusive of the "to" day); the last 30 days when not given.</summary>
    private static SlaReportQuery Query(
        PlatformCaller caller, DateTime? from, DateTime? to, string? groupBy, string? sourceModule, string? recordType, string? definitionCode, string? targetKey)
    {
        var end = (to?.ToUniversalTime().Date ?? DateTime.UtcNow.Date).AddDays(1);
        var start = from?.ToUniversalTime().Date ?? end.AddDays(-30);
        if (start >= end)
        {
            throw PlatformException.Invalid("'from' must be on or before 'to'.");
        }

        if ((end - start).TotalDays > MaxDays)
        {
            throw PlatformException.Invalid($"A report covers at most {MaxDays} days.");
        }

        var group = groupBy is null ? SlaReportGroups.Definition
            : SlaReportGroups.All.FirstOrDefault(g => g.Equals(groupBy.Trim(), StringComparison.OrdinalIgnoreCase))
              ?? throw PlatformException.Invalid($"groupBy is one of {string.Join(", ", SlaReportGroups.All)}.");
        return new SlaReportQuery(caller.ClientId, start, end, group, sourceModule, recordType, definitionCode, targetKey);
    }

    private static readonly SlaComplianceRow Empty = new("all", "All", 0, 0, 0, 0, 0, null, null, null);

    private static string Cell(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var text = value.Length > 0 && "=+-@".Contains(value[0]) ? "'" + value : value;  // no formulas in spreadsheets
        return text.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
    }

    private static string Number(double? value) => value?.ToString("0.#", CultureInfo.InvariantCulture) ?? "";
}
