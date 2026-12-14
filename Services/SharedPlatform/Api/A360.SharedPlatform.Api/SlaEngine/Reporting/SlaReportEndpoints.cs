using System.Globalization;
using System.Text;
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
    }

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
