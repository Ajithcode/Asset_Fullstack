using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories.Operations;
using static A360.Wip.Api.Endpoints.WipScreenSupport;

namespace A360.Wip.Api.Endpoints;

public sealed record UpdateIssueDetailsRequest(
    string? Title, string? IssueType, string? Description, string? Priority, string? JobOrderId, string? AssetId, string? AssetName, string? LocationId,
    double? EstimatedDelayHours, string? ProductionImpact, DateTime? RevisedCompletion, double? CostImpact, string? RootCause, string? RootCauseCategory,
    double? SlaTargetHours);

public sealed record IssueStatusRequest(string? Status, string? Note, string? AssignedOwner);

public sealed record IssueUpdateRequest(string? Text, string? Status);

public sealed record IssueActionRequest(string? Item, string? Owner, DateTime? Target, string? Status, string? Plan);

public sealed record IssueAttachmentRequest(string? FileName);

/// <summary>
/// WIP / Operations › Issues &amp; Delays screen additions on /api/wip-issues (logging, assigning, resolving and reopening
/// are the existing routes there): the screen list with delay in hours and SLA state, filter options, CSV export,
/// issue detail with workflow steps, editing, status moves (Open → Assigned → In Progress; Resolved via /resolve,
/// then Closed), progress updates (activity &amp; history), action-plan items and attachments.
/// </summary>
public static class IssueDelayEndpoints
{
    public const string Root = "/api/wip-issues";
    public static readonly string[] Types = ["Equipment Issue", "Material Issue", "Quality Issue", "Resource Issue", "Infrastructure Issue"];
    public static readonly string[] Priorities = ["Critical", "High", "Medium", "Low"];
    public static readonly string[] Statuses = ["Open", "Assigned", "In Progress", "Resolved", "Closed"];
    public static readonly string[] ActionStatuses = ["Pending", "In Progress", "Completed"];
    public static readonly string[] ActionPlans = ["Preliminary", "Resolution"];
    public static readonly string[] SlaStates = ["On Track", "At Risk", "Breached"];
    public const double AtRiskPercent = 85;

    public static IEndpointRouteBuilder MapIssueDelayEndpoints(this IEndpointRouteBuilder routes)
    {
        var g = routes.MapGroup(Root).WithTags("WipIssues");
        g.MapGet("/board", BoardAsync).WithName("GetIssueDelayBoard");
        g.MapGet("/filter-options", FilterOptionsAsync).WithName("GetWipIssueFilterOptions");
        g.MapGet("/export", ExportAsync).WithName("ExportWipIssues");
        g.MapGet("/{id}", GetAsync).WithName("GetWipIssue");
        g.MapPut("/{id}", UpdateAsync).WithName("UpdateWipIssue");
        g.MapPatch("/{id}/status", StatusAsync).WithName("UpdateWipIssueStatus");
        g.MapPost("/{id}/updates", AddUpdateAsync).WithName("AddWipIssueUpdate");
        g.MapPost("/{id}/actions", AddActionAsync).WithName("AddWipIssueAction");
        g.MapPut("/{id}/actions/{itemNo:int}", UpdateActionAsync).WithName("UpdateWipIssueAction");
        g.MapDelete("/{id}/actions/{itemNo:int}", DeleteActionAsync).WithName("DeleteWipIssueAction");
        g.MapPost("/{id}/attachments", AddAttachmentAsync).WithName("AddWipIssueAttachment");
        g.MapDelete("/{id}/attachments", RemoveAttachmentAsync).WithName("RemoveWipIssueAttachment");
        return routes;
    }

    private static DateTime Raised(IssueMaster i) => i.DetectedAt ?? i.ReportedDate ?? i.CreatedAt ?? DateTime.UtcNow;

    private static string StatusOf(IssueMaster i) => OneOf(Statuses, i.Status) ?? (Clean(i.AssignedOwner) is null ? "Open" : "Assigned");

    private static (double? TargetHours, double ElapsedHours, double? Percent, string State) Sla(IssueMaster i, DateTime now)
    {
        var raised = Raised(i);
        var done = IssueStatuses.Done.Contains(StatusOf(i));
        var elapsed = Math.Max(0, ((done ? i.ClosedDate ?? now : now) - raised).TotalHours);
        double? target = i.DueAt is { } due ? Math.Max(0.01, (due - raised).TotalHours) : null;
        double? pct = target is { } t ? Math.Min(100, Math.Round(elapsed / t * 100)) : null;
        var state = done ? (i.DueAt is { } d && i.ClosedDate > d ? "Breached" : "On Track") : pct >= 100 ? "Breached" : pct >= AtRiskPercent ? "At Risk" : "On Track";
        return (target is null ? null : Math.Round(target.Value, 1), Math.Round(elapsed, 1), pct, state);
    }

    private static double DelayHours(IssueMaster i, DateTime now) =>
        Math.Round((i.ActualDelayMinutes ?? (i.DelayStart is { } s ? ((i.DelayEnd ?? now) - s).TotalMinutes : (double?)null) ?? i.EstimatedDelayMinutes ?? 0) / 60, 1);

    private static object Row(IssueMaster i, JobOrder? job, DateTime now)
    {
        var sla = Sla(i, now);
        return new
        {
            id = i.Id, issueId = i.IssueId, title = i.Title ?? i.Description, description = i.Description, type = i.IssueType, source = i.IssueSource,
            jobOrderId = i.JobOrderId ?? i.JobId, jobOrderNo = job?.JobOrderNo, jobTitle = job?.JobName, assetId = i.AssetId, assetName = i.AssetName,
            location = i.LocationId, priority = i.Priority ?? i.Severity, delayHours = DelayHours(i, now), delayActive = i.DelayStart is not null && i.DelayEnd is null,
            status = StatusOf(i), slaDue = i.DueAt, slaTargetHours = sla.TargetHours, elapsedHours = sla.ElapsedHours, slaPercent = sla.Percent, slaState = sla.State,
            assignedOwner = i.AssignedOwner, reportedBy = i.ReportedBy ?? i.CreatedBy, reportedOn = Raised(i), openActions = i.ActionItems.Count(a => a.Status != "Completed"),
            attachments = i.Attachments.Count
        };
    }

    private static async Task<Dictionary<string, JobOrder>> JobsOfAsync(IEnumerable<IssueMaster> issues, IWipStore<JobOrder> jobs, ICurrentUserAccessor user, CancellationToken ct)
    {
        var ids = issues.Select(i => i.JobOrderId ?? i.JobId).OfType<string>().Distinct().ToList();
        return (await jobs.FindAsync(jobs.Scope(Client(user)) & jobs.Filter.In(x => x.Id, ids), cancellationToken: ct)).ToDictionary(j => j.Id);
    }

    private static async Task<List<IssueMaster>> IssuesAsync(IWipStore<IssueMaster> issues, ICurrentUserAccessor user, CancellationToken ct) =>
        await issues.FindAsync(issues.Scope(Client(user)), cancellationToken: ct);

    private static IEnumerable<IssueMaster> Filter(IEnumerable<IssueMaster> rows, Dictionary<string, JobOrder> jobs, string? status, string? priority, string? type, string? location,
        string? jobOrder, string? slaState, string? search, DateTime now) =>
        rows.Where(i => Clean(status) is null || Same(status, "All") || Same(StatusOf(i), status))
            .Where(i => Clean(priority) is null || Same(priority, "All") || Same(i.Priority ?? i.Severity, priority))
            .Where(i => Clean(type) is null || Same(type, "All") || Same(i.IssueType, type))
            .Where(i => Clean(location) is null || Same(location, "All") || Same(i.LocationId, location))
            .Where(i => Clean(jobOrder) is null || (i.JobOrderId ?? i.JobId) == jobOrder || Same(jobs.GetValueOrDefault(i.JobOrderId ?? i.JobId ?? "")?.JobOrderNo, jobOrder))
            .Where(i => Clean(slaState) is null || Same(slaState, "All") || Same(Sla(i, now).State, slaState))
            .Where(i => Matches(search, i.IssueId, i.Title, i.Description, i.AssetId, i.AssetName, i.LocationId, jobs.GetValueOrDefault(i.JobOrderId ?? i.JobId ?? "")?.JobOrderNo));

    private static async Task<IResult> BoardAsync(IWipStore<IssueMaster> issues, IWipStore<JobOrder> jobs, ICurrentUserAccessor user, CancellationToken ct, string? status = null,
        string? priority = null, string? type = null, string? location = null, string? jobOrder = null, string? slaState = null, string? search = null, int? page = null,
        int? pageSize = null)
    {
        var now = DateTime.UtcNow;
        var all = await IssuesAsync(issues, user, ct);
        var jobRows = await JobsOfAsync(all, jobs, user, ct);
        var rows = Filter(all, jobRows, status, priority, type, location, jobOrder, slaState, search, now)
            .OrderBy(i => IssueStatuses.Done.Contains(StatusOf(i))).ThenBy(i => Array.IndexOf(Priorities, i.Priority ?? "Medium")).ThenByDescending(Raised)
            .Select(i => Row(i, jobRows.GetValueOrDefault(i.JobOrderId ?? i.JobId ?? ""), now))
            .ToList();
        var open = all.Where(i => !IssueStatuses.Done.Contains(StatusOf(i))).ToList();
        return Results.Ok(new
        {
            kpis = new
            {
                total = all.Count,
                open = open.Count,
                critical = open.Count(i => Same(i.Priority ?? i.Severity, "Critical")),
                inProgress = all.Count(i => StatusOf(i) == "In Progress"),
                resolved = all.Count(i => StatusOf(i) is "Resolved" or "Closed"),
                breached = open.Count(i => Sla(i, now).State == "Breached"),
                atRisk = open.Count(i => Sla(i, now).State == "At Risk"),
                totalDelayHours = Math.Round(open.Sum(i => DelayHours(i, now)), 1),
                byStatus = Statuses.ToDictionary(s => s, s => all.Count(i => StatusOf(i) == s))
            },
            page = Page(rows, page, pageSize, 10)
        });
    }

    private static async Task<IResult> FilterOptionsAsync(IWipStore<IssueMaster> issues, IWipStore<JobOrder> jobs, ICurrentUserAccessor user, CancellationToken ct)
    {
        var all = await IssuesAsync(issues, user, ct);
        return Results.Ok(new
        {
            types = WipEndpointHelpers.Merge(Types, all.Select(i => i.IssueType)),
            priorities = Priorities,
            statuses = Statuses,
            slaStates = SlaStates,
            locations = WipEndpointHelpers.Merge([], all.Select(i => i.LocationId)),
            sources = WipEndpointHelpers.Merge(["Manual"], all.Select(i => i.IssueSource)),
            owners = WipEndpointHelpers.Merge([], all.Select(i => i.AssignedOwner)),
            actionStatuses = ActionStatuses,
            actionPlans = ActionPlans,
            jobs = (await AllAsync(jobs, user, ct)).Where(j => !JobOrderStatuses.Closed.Contains(JobOrderStatuses.Normalize(j.Status) ?? JobOrderStatuses.NotStarted))
                .OrderBy(j => j.JobOrderNo).Select(j => new { id = j.Id, jobOrderNo = j.JobOrderNo, jobName = j.JobName })
        });
    }

    private static async Task<IResult> ExportAsync(IWipStore<IssueMaster> issues, IWipStore<JobOrder> jobs, ICurrentUserAccessor user, CancellationToken ct, string? status = null,
        string? priority = null, string? type = null, string? location = null, string? jobOrder = null, string? slaState = null, string? search = null)
    {
        var now = DateTime.UtcNow;
        var all = await IssuesAsync(issues, user, ct);
        var jobRows = await JobsOfAsync(all, jobs, user, ct);
        var rows = Filter(all, jobRows, status, priority, type, location, jobOrder, slaState, search, now).OrderByDescending(Raised);
        return WipEndpointHelpers.CsvFile("issues-delays", "Issue ID,Title,Type,Job Order,Related Asset,Location,Priority,Delay (h),Status,SLA Due,SLA State,Owner,Reported On",
            rows.Select(i => new[]
            {
                Cell(i.IssueId), Cell(i.Title ?? i.Description), Cell(i.IssueType), Cell(jobRows.GetValueOrDefault(i.JobOrderId ?? i.JobId ?? "")?.JobOrderNo),
                Cell(i.AssetName ?? i.AssetId), Cell(i.LocationId), Cell(i.Priority ?? i.Severity), Cell(DelayHours(i, now)), Cell(StatusOf(i)), Cell(i.DueAt),
                Cell(Sla(i, now).State), Cell(i.AssignedOwner), Cell(Raised(i))
            }));
    }

    private static async Task<IResult> DetailAsync(IssueMaster i, IWipStore<JobOrder> jobs, ICurrentUserAccessor user, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var job = Clean(i.JobOrderId ?? i.JobId) is { } jid ? await jobs.GetScopedAsync(jid, Client(user), ct) : null;
        var reached = new Dictionary<string, DateTime?> { ["Open"] = Raised(i) };
        foreach (var u in i.Updates.Where(u => u.Status is not null).OrderBy(u => u.At)) reached.TryAdd(u.Status!, u.At);
        if (Clean(i.AssignedOwner) is not null) reached.TryAdd("Assigned", null);
        if (IssueStatuses.Done.Contains(StatusOf(i))) reached.TryAdd("Resolved", i.ClosedDate);
        var current = Array.IndexOf(Statuses, StatusOf(i));
        return Results.Ok(new
        {
            issue = Row(i, job, now),
            detail = new
            {
                i.Description, i.ProductionImpact, i.RevisedCompletion, i.CostImpact, i.RootCause, i.RootCauseCategory, i.CorrectiveAction, i.ResolutionRemarks,
                i.ResolutionVerifiedBy, i.DelayStart, i.DelayEnd, i.EstimatedDelayMinutes, i.ActualDelayMinutes, i.MaintenanceWorkOrderId, i.InspectionFindingId,
                i.MaterialShortageItem, i.AffectedQuantity, i.StageNo, i.StationId, i.SourceRef
            },
            steps = Statuses.Select((s, n) => new { status = s, at = reached.GetValueOrDefault(s), reached = n <= current }),
            actions = i.ActionItems.OrderBy(a => a.ItemNo),
            attachments = i.Attachments.Concat(i.EvidenceUrls).Distinct().ToList(),
            history = i.Updates.OrderByDescending(u => u.At),
            reopenHistory = i.ReopenHistory
        });
    }

    private static async Task<IResult> GetAsync(string id, IWipStore<IssueMaster> issues, IWipStore<JobOrder> jobs, ICurrentUserAccessor user, CancellationToken ct) =>
        await ScopedAsync(issues, id, user, ct) is { } i ? await DetailAsync(i, jobs, user, ct) : NotFound("Issue");

    private static void Note(IssueMaster i, ICurrentUserAccessor user, string text, string? status = null) =>
        i.Updates.Add(new IssueUpdate { At = DateTime.UtcNow, By = UserName(user), Text = text, Status = status });

    private static async Task<IResult> UpdateAsync(string id, UpdateIssueDetailsRequest r, IWipStore<IssueMaster> issues, IWipStore<JobOrder> jobs, IEventLogger log,
        ICurrentUserAccessor user, CancellationToken ct)
    {
        var i = await ScopedAsync(issues, id, user, ct);
        if (i is null) return NotFound("Issue");
        var errors = new Dictionary<string, string[]>();
        if (Clean(r.Title) is null) errors["Title"] = ["Title is required."];
        var priority = Clean(r.Priority) is { } p ? OneOf(Priorities, p) : i.Priority;
        if (Clean(r.Priority) is not null && priority is null) errors["Priority"] = ["Priority must be Critical, High, Medium or Low."];
        if (r.EstimatedDelayHours is < 0 || r.CostImpact is < 0) errors["EstimatedDelayHours"] = ["Delay and cost cannot be negative."];
        if (r.SlaTargetHours is <= 0) errors["SlaTargetHours"] = ["SLA target must be more than zero hours."];
        JobOrder? job = null;
        if (Clean(r.JobOrderId) is { } jobKey && (job = await JobAsync(jobs, jobKey, Client(user), ct)) is null) errors["JobOrderId"] = ["Job order not found."];
        if (errors.Count > 0) return Invalid(errors);

        i.Title = Clean(r.Title);
        i.IssueType = Clean(r.IssueType) ?? i.IssueType;
        i.Description = Clean(r.Description) ?? i.Description;
        i.Priority = priority;
        if (job is not null) (i.JobOrderId, i.JobId) = (job.Id, job.Id);
        (i.AssetId, i.AssetName) = (Clean(r.AssetId) ?? i.AssetId, Clean(r.AssetName) ?? i.AssetName);
        i.LocationId = Clean(r.LocationId) ?? i.LocationId;
        if (r.EstimatedDelayHours is { } h) i.EstimatedDelayMinutes = Math.Round(h * 60, 1);
        i.ProductionImpact = Clean(r.ProductionImpact) ?? i.ProductionImpact;
        i.RevisedCompletion = Utc(r.RevisedCompletion) ?? i.RevisedCompletion;
        i.CostImpact = r.CostImpact ?? i.CostImpact;
        i.RootCause = Clean(r.RootCause) ?? i.RootCause;
        i.RootCauseCategory = Clean(r.RootCauseCategory) ?? i.RootCauseCategory;
        if (r.SlaTargetHours is { } target) i.DueAt = Raised(i).AddHours(target);
        Note(i, user, "Issue details updated");
        await issues.UpdateAsync(i.Id, Touch(i, user), ct);
        await log.LogAsync("IssueMaster", i.Id, i.IssueId, EventAction.Updated, ct);
        return await DetailAsync(i, jobs, user, ct);
    }

    /// <summary>Moves the issue along Open → Assigned → In Progress; Closed only after Resolved (use /resolve to resolve).</summary>
    private static async Task<IResult> StatusAsync(string id, IssueStatusRequest r, IWipStore<IssueMaster> issues, IWipStore<JobOrder> jobs, ICurrentUserAccessor user,
        CancellationToken ct)
    {
        var i = await ScopedAsync(issues, id, user, ct);
        if (i is null) return NotFound("Issue");
        var status = OneOf(Statuses, r.Status);
        var current = StatusOf(i);
        if (status is null) return Invalid("Status", "Status must be Open, Assigned, In Progress or Closed.");
        if (status == current) return Conflict($"{i.IssueId} is already {status}.");
        if (status == "Resolved") return Conflict("Resolve the issue with POST /api/wip-issues/{id}/resolve (corrective action is required).");
        if (status == "Closed" && current != "Resolved") return Conflict($"{i.IssueId} is {current}; resolve it before closing.");
        if (IssueStatuses.Done.Contains(current) && status != "Closed") return Conflict($"{i.IssueId} is {current}; reopen it with /reopen.");
        if (status == "Assigned" && Clean(r.AssignedOwner) is null && Clean(i.AssignedOwner) is null) return Invalid("AssignedOwner", "Give the owner to assign to.");

        i.AssignedOwner = Clean(r.AssignedOwner) ?? i.AssignedOwner;
        i.Status = status;
        if (status == "Closed") i.ClosedDate ??= DateTime.UtcNow;
        Note(i, user, Clean(r.Note) ?? $"Status changed to {status}{(status == "Assigned" ? $" ({i.AssignedOwner})" : "")}", status);
        await issues.UpdateAsync(i.Id, Touch(i, user), ct);
        return await DetailAsync(i, jobs, user, ct);
    }

    private static async Task<IResult> AddUpdateAsync(string id, IssueUpdateRequest r, IWipStore<IssueMaster> issues, IWipStore<JobOrder> jobs, ICurrentUserAccessor user, CancellationToken ct)
    {
        var i = await ScopedAsync(issues, id, user, ct);
        if (i is null) return NotFound("Issue");
        if (Clean(r.Text) is not { } text) return Invalid("Text", "Write the update.");
        if (Clean(r.Status) is { } s)
        {
            var status = OneOf(["Open", "Assigned", "In Progress"], s);
            if (status is null) return Invalid("Status", "An update can move the issue to Open, Assigned or In Progress.");
            if (IssueStatuses.Done.Contains(StatusOf(i))) return Conflict($"{i.IssueId} is {StatusOf(i)}; reopen it first.");
            i.Status = status;
            Note(i, user, text, status);
        }
        else Note(i, user, text);

        await issues.UpdateAsync(i.Id, Touch(i, user), ct);
        return await DetailAsync(i, jobs, user, ct);
    }

    private static IResult? ApplyAction(IssueActionItem a, IssueActionRequest r)
    {
        if (Clean(r.Item) is null) return Invalid("Item", "Describe the action item.");
        var status = OneOf(ActionStatuses, r.Status ?? a.Status ?? "Pending");
        var plan = OneOf(ActionPlans, r.Plan ?? a.Plan ?? "Resolution");
        if (status is null) return Invalid("Status", "Status must be Pending, In Progress or Completed.");
        if (plan is null) return Invalid("Plan", "Plan must be Preliminary or Resolution.");
        (a.Item, a.Owner, a.Target, a.Status, a.Plan) = (Clean(r.Item)!, Clean(r.Owner), Utc(r.Target), status, plan);
        return null;
    }

    private static async Task<IResult> AddActionAsync(string id, IssueActionRequest r, IWipStore<IssueMaster> issues, IWipStore<JobOrder> jobs, ICurrentUserAccessor user, CancellationToken ct)
    {
        var i = await ScopedAsync(issues, id, user, ct);
        if (i is null) return NotFound("Issue");
        var action = new IssueActionItem { ItemNo = i.ActionItems.Select(a => a.ItemNo).DefaultIfEmpty(0).Max() + 1 };
        if (ApplyAction(action, r) is { } error) return error;
        i.ActionItems.Add(action);
        Note(i, user, $"Action item added: {action.Item}");
        await issues.UpdateAsync(i.Id, Touch(i, user), ct);
        return await DetailAsync(i, jobs, user, ct);
    }

    private static async Task<IResult> UpdateActionAsync(string id, int itemNo, IssueActionRequest r, IWipStore<IssueMaster> issues, IWipStore<JobOrder> jobs,
        ICurrentUserAccessor user, CancellationToken ct)
    {
        var i = await ScopedAsync(issues, id, user, ct);
        if (i is null) return NotFound("Issue");
        var action = i.ActionItems.FirstOrDefault(a => a.ItemNo == itemNo);
        if (action is null) return NotFound("Action item");
        var before = action.Status;
        if (ApplyAction(action, r with { Item = r.Item ?? action.Item }) is { } error) return error;
        if (before != action.Status) Note(i, user, $"Action item {itemNo} {action.Status.ToLowerInvariant()}: {action.Item}");
        await issues.UpdateAsync(i.Id, Touch(i, user), ct);
        return await DetailAsync(i, jobs, user, ct);
    }

    private static async Task<IResult> DeleteActionAsync(string id, int itemNo, IWipStore<IssueMaster> issues, IWipStore<JobOrder> jobs, ICurrentUserAccessor user, CancellationToken ct)
    {
        var i = await ScopedAsync(issues, id, user, ct);
        if (i is null) return NotFound("Issue");
        if (i.ActionItems.RemoveAll(a => a.ItemNo == itemNo) == 0) return NotFound("Action item");
        await issues.UpdateAsync(i.Id, Touch(i, user), ct);
        return await DetailAsync(i, jobs, user, ct);
    }

    private static async Task<IResult> AddAttachmentAsync(string id, IssueAttachmentRequest r, IWipStore<IssueMaster> issues, IWipStore<JobOrder> jobs, ICurrentUserAccessor user,
        CancellationToken ct)
    {
        var i = await ScopedAsync(issues, id, user, ct);
        if (i is null) return NotFound("Issue");
        if (Clean(r.FileName) is not { } name) return Invalid("FileName", "Give the file name or URL.");
        if (i.Attachments.Any(a => Same(a, name))) return Conflict($"{name} is already attached.");
        i.Attachments.Add(name);
        Note(i, user, $"Attachment added: {name}");
        await issues.UpdateAsync(i.Id, Touch(i, user), ct);
        return await DetailAsync(i, jobs, user, ct);
    }

    private static async Task<IResult> RemoveAttachmentAsync(string id, string? name, IWipStore<IssueMaster> issues, IWipStore<JobOrder> jobs, ICurrentUserAccessor user,
        CancellationToken ct)
    {
        var i = await ScopedAsync(issues, id, user, ct);
        if (i is null) return NotFound("Issue");
        if (Clean(name) is not { } file || i.Attachments.RemoveAll(a => Same(a, file)) == 0) return NotFound("Attachment");
        Note(i, user, $"Attachment removed: {file}");
        await issues.UpdateAsync(i.Id, Touch(i, user), ct);
        return await DetailAsync(i, jobs, user, ct);
    }
}
