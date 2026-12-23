using A360.Security;
using A360.SharedPlatform.Api.RbacSecurityEngine.Shared;

namespace A360.SharedPlatform.Api.IssueExceptionEngine.Shared;

/// <summary>
/// Export of each Issue &amp; Exception list (Incident / Defect / Issue, Investigation, Root Cause, CAPA, Closure) as csv or xlsx.
/// Each takes the same filters as its list; <c>ids</c> (comma separated) exports only the rows ticked on screen.
/// </summary>
public static class IssueExportEndpoints
{
    /// <summary>The most rows one export holds.</summary>
    public const int MaxRows = 5000;

    public static void MapIssueExportEndpoints(this IEndpointRouteBuilder routes)
    {
        const string root = "/api/issue-exception-engine";
        routes.MapGet($"{root}/records/export", RecordsAsync).WithTags("Issue & Exception Engine").WithName("ExportIssueRecords");
        routes.MapGet($"{root}/investigations/export", InvestigationsAsync).WithTags("Issue & Exception Engine").WithName("ExportIssueInvestigations");
        routes.MapGet($"{root}/root-causes/export", RootCausesAsync).WithTags("Issue & Exception Engine").WithName("ExportIssueRootCauses");
        routes.MapGet($"{root}/capas/export", CapasAsync).WithTags("Issue & Exception Engine").WithName("ExportIssueCapas");
        routes.MapGet($"{root}/closures/export", ClosuresAsync).WithTags("Issue & Exception Engine").WithName("ExportIssueClosures");
    }

    /// <summary>The ticked ids, or null for all rows that match the filters.</summary>
    internal static HashSet<string>? Selected(string? ids)
    {
        var list = (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return list.Length == 0 ? null : list.ToHashSet(StringComparer.Ordinal);
    }

    private static IEnumerable<T> Pick<T>(IEnumerable<T> items, HashSet<string>? selected, Func<T, string> id, Func<T, string> number) =>
        selected is null ? items : items.Where(i => selected.Contains(id(i)) || selected.Contains(number(i)));

    private static string? Day(DateTime? at) => at?.ToString("yyyy-MM-dd");
    private static string? Time(DateTime? at) => at?.ToString("yyyy-MM-dd HH:mm");

    internal static Task<IResult> RecordsAsync(
        string? format, string? ids, string? type, string? category, string? priority, string? status, string? stage, string? assignedTo, string? search,
        HttpContext context, IssueRecordRepository records, IssueExceptionEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var statuses = string.IsNullOrWhiteSpace(status) ? null : IssueStatus.All.Where(s => s.Equals(status.Trim(), StringComparison.OrdinalIgnoreCase)).DefaultIfEmpty(status.Trim()).ToList();
            var (found, _) = await records.PageAsync(new IssueRecordQuery(caller.ClientId, type, category, priority, statuses, stage, assignedTo, search), 1, MaxRows, cancellationToken);
            var now = IssueTimes.Now();
            var rows = Pick(found.Select(r => IssueRecordSummary.From(r, now, settings)), Selected(ids), r => r.Id, r => r.Number);
            return RbacExport.File(format, "issue-records",
                ["Ref. No.", "Title / Summary", "Type", "Category", "Priority", "Status", "Stage", "Assigned To", "Asset", "Location", "Reported By", "Created (UTC)", "Due (UTC)", "SLA Status"],
                rows.Select(r => new[]
                {
                    r.Number, r.Title, r.Type, r.Category, r.Priority, r.Status, r.Stage, r.AssignedTo.Name ?? r.AssignedTo.Key, r.Asset, r.Location,
                    r.ReportedBy.Name ?? r.ReportedBy.Key, Time(r.CreatedAt), Time(r.DueAt), r.SlaStatus
                }));
        }, A360Actions.View);

    internal static Task<IResult> InvestigationsAsync(
        string? format, string? ids, string? type, string? priority, string? status, string? owner, string? search, HttpContext context,
        IssueInvestigationRepository investigations, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (found, _) = await investigations.PageAsync(caller.ClientId, type, priority, status, owner, search, 1, MaxRows, cancellationToken);
            var rows = Pick(found.Select(IssueInvestigationSummary.From), Selected(ids), i => i.Id, i => i.Record.Number);
            return RbacExport.File(format, "issue-investigations",
                ["Investigation No.", "Ref. No.", "Title / Summary", "Type", "Priority", "Investigation Type", "Severity", "Status", "Investigator", "Evidence", "Started (UTC)", "Completed (UTC)"],
                rows.Select(i => new[]
                {
                    i.Number, i.Record.Number, i.Record.Title, i.Record.Type, i.Record.Priority, i.InvestigationType, i.Severity, i.Status, i.Owner.Name ?? i.Owner.Key,
                    i.EvidenceCount.ToString(), Time(i.StartedAt), Time(i.CompletedAt)
                }));
        }, A360Actions.View);

    internal static Task<IResult> RootCausesAsync(
        string? format, string? ids, string? type, string? priority, string? status, string? search, HttpContext context, IssueRootCauseRepository rootCauses,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (found, _) = await rootCauses.PageAsync(caller.ClientId, type, priority, status, search, 1, MaxRows, cancellationToken);
            var rows = Pick(found.Select(IssueRootCauseSummary.From), Selected(ids), r => r.Id, r => r.Number);
            return RbacExport.File(format, "issue-root-causes",
                ["RCA No.", "Ref. No.", "Title / Summary", "Type", "Priority", "RCA Owner", "Status", "Root Cause", "Created (UTC)", "Completed (UTC)"],
                rows.Select(r => new[]
                {
                    r.Number, r.Record.Number, r.Record.Title, r.Record.Type, r.Record.Priority, r.Owner.Name ?? r.Owner.Key, r.Status, r.RootCause,
                    Time(r.CreatedAt), Time(r.CompletedAt)
                }));
        }, A360Actions.View);

    internal static Task<IResult> CapasAsync(
        string? format, string? ids, string? type, string? priority, string? status, string? owner, string? record, bool? overdue, string? search,
        HttpContext context, IssueCapaRepository capas, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = IssueTimes.Now();
            var (found, _) = await capas.PageAsync(new IssueCapaQuery(caller.ClientId, type, priority, status, owner, record, search, overdue == true, now), 1, MaxRows, cancellationToken);
            var rows = Pick(found.Select(c => IssueCapaSummary.From(c, now)), Selected(ids), c => c.Id, c => c.Number);
            return RbacExport.File(format, "issue-capas",
                ["CAPA Ref.", "Title / Summary", "Type", "Priority", "Status", "Owner", "Due Date", "Overdue", "Related Record", "RCA", "Completed (UTC)"],
                rows.Select(c => new[]
                {
                    c.Number, c.Title, c.CapaType, c.Priority, c.Status, c.Owner.Name ?? c.Owner.Key, Day(c.DueDate), c.Overdue ? "Yes" : "No",
                    $"{c.Record.Number} – {c.Record.Title}", c.RootCauseNumber, Time(c.CompletedAt)
                }));
        }, A360Actions.View);

    internal static Task<IResult> ClosuresAsync(
        string? format, string? ids, string? view, string? type, string? priority, string? search, HttpContext context, IssueRecordRepository records,
        IssueCapaRepository capas, IssueExceptionEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var query = view?.Replace(" ", "").ToLowerInvariant() switch
            {
                "closed" => new IssueRecordQuery(caller.ClientId, type, null, priority, [IssueStatus.Closed], Search: search),
                "all" => new IssueRecordQuery(caller.ClientId, type, null, priority, [IssueStatus.Open, IssueStatus.InProgress, IssueStatus.PendingAction, IssueStatus.Resolved, IssueStatus.Closed], Search: search),
                _ => new IssueRecordQuery(caller.ClientId, type, null, priority, Search: search, ToClose: true)
            };
            var (found, _) = await records.PageAsync(query, 1, MaxRows, cancellationToken);
            var capaStatuses = await capas.StatusesByRecordAsync(found.Select(r => r.Id), cancellationToken);
            var now = IssueTimes.Now();
            var rows = Pick(found.Select(r => IssueClosureEndpoints.Row(r, capaStatuses.GetValueOrDefault(r.Id) ?? [], now, settings)), Selected(ids),
                r => r.Record.Id, r => r.Record.Number);
            return RbacExport.File(format, "issue-closures",
                ["Ref. No.", "Title / Summary", "Type", "Priority", "CAPA Status", "Resolution Status", "Approval", "Closure Step", "Status", "SLA Status"],
                rows.Select(r => new[]
                {
                    r.Record.Number, r.Record.Title, r.Record.Type, r.Record.Priority, r.CapaStatus, r.ResolutionStatus, r.ApprovalStatus, r.ClosureStep,
                    r.Record.Status, r.Record.SlaStatus
                }));
        }, A360Actions.View);
}
