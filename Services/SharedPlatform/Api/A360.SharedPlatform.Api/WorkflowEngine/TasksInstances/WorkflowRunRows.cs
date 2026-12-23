using A360.Security;

namespace A360.SharedPlatform.Api.WorkflowEngine.TasksInstances;

/// <summary>The open task of a run, for its buttons: one the caller can act on when there is one.</summary>
/// <param name="ActingFor">Whose approval it is, when it was delegated to the caller.</param>
public sealed record WorkflowRunTask(
    string Id, string Number, string Kind, IReadOnlyList<string> Outcomes, IReadOnlyList<string> Actions, IReadOnlyList<string> Assignees, DateTime AssignedAt,
    DateTime? DueAt, string SlaState, bool CanAct, bool CanSendBack, bool CanHandOn, string? ActingFor);

/// <param name="State">done, current or todo.</param>
public sealed record WorkflowTrailEntry(string Label, string? By, DateTime? At, string State, string? Remarks);

/// <param name="Mine">The caller asked for it, or has (had) a task in it.</param>
public sealed record WorkflowRunRow(
    string Id, string Number, string DefinitionCode, string Workflow, string WorkflowType, string? Title, string? Module, string? RecordType, string? SourceNumber,
    string? AssetCode, string? Location, string? Requester, DateTime StartedAt, string? Priority, string Status, bool SentBack, string? CurrentStep,
    DateTime? RequiredBy, decimal? EstimatedCost, string? Description, DateTime? CompletedAt, WorkflowRunTask? Task, bool Mine, bool CanCancel,
    IReadOnlyList<WorkflowAttachment> Attachments, IReadOnlyList<WorkflowComment> Comments, IReadOnlyList<WorkflowTrailEntry> Trail);

/// <param name="Action">Submitted, Approved, Rejected, Sent Back, Resubmitted, Cancelled, or a task's outcome.</param>
public sealed record WorkflowHistoryRow(string RunId, string Number, string? Title, string? Step, string Action, string? By, DateTime At, string? Comment);

/// <summary>
/// Runs as the Approvals and Tasks / Instances screens list them, with what the caller may do on each. Everyone's with the
/// view permission; otherwise those the caller started or has (had) a task in, their own or delegated to them.
/// </summary>
public static class WorkflowRunRowEndpoints
{
    public static void MapWorkflowRunRowEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/workflow-engine/instances/rows", RowsAsync).WithTags("Workflow Engine · Instances").WithName("GetWorkflowInstanceRows");
        routes.MapGet("/api/workflow-engine/approvals/history", HistoryAsync).WithTags("Workflow Engine · Approvals").WithName("GetApprovalHistory");
    }

    /// <param name="type">Approval Workflow, Process Workflow …; none = all.</param>
    private static Task<IResult> RowsAsync(
        string? type, int? limit, HttpContext context, WorkflowInstanceRepository instances, WorkflowTaskRepository tasks, WorkflowSetupRepository setups,
        WorkflowDelegations delegations, PlatformUsers users, WorkflowEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var delegated = await delegations.ForAsync(caller.Actor, caller.ClientId, cancellationToken);
            var (runs, mine) = await VisibleAsync(type, limit ?? 1000, caller, delegated, instances, tasks, setups, cancellationToken);
            var open = (await tasks.OpenForInstancesAsync(runs.Select(r => r.Id).ToList(), cancellationToken)).ToLookup(t => t.InstanceId);
            var names = await users.NamesAsync(
                runs.Select(r => r.StartedBy).Concat(open.SelectMany(g => g).SelectMany(t => t.AssignedUsers)).Concat(runs.SelectMany(r => r.History.Select(h => h.By))), cancellationToken);
            var now = DateTime.UtcNow;
            return Results.Ok(runs.Select(r => Row(r, open[r.Id].ToList(), mine.Contains(r.Id), caller, delegated, names, settings, now)));
        });

    /// <summary>What was decided on approval requests, newest first.</summary>
    private static Task<IResult> HistoryAsync(
        int? limit, HttpContext context, WorkflowInstanceRepository instances, WorkflowTaskRepository tasks, WorkflowSetupRepository setups, WorkflowDelegations delegations,
        PlatformUsers users, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var delegated = await delegations.ForAsync(caller.Actor, caller.ClientId, cancellationToken);
            var (runs, _) = await VisibleAsync(WorkflowTypes.Approval, 1000, caller, delegated, instances, tasks, setups, cancellationToken);
            var rows = runs.SelectMany(r => r.History.Where(h => ActionOf(h) is not null)
                    .Select(h => new WorkflowHistoryRow(r.Id, r.Number, r.Title, h.StepName, ActionOf(h)!, h.By, h.At, CommentOf(h))))
                .OrderByDescending(h => h.At).Take(Math.Clamp(limit ?? 500, 1, 2000)).ToList();
            var names = await users.NamesAsync(rows.Select(h => h.By), cancellationToken);
            return Results.Ok(rows.Select(h => h with { By = Name(h.By, names) }));
        });

    private static async Task<(IReadOnlyList<WorkflowInstance> Runs, HashSet<string> Mine)> VisibleAsync(
        string? type, int limit, PlatformCaller caller, IReadOnlyList<DelegatedAccess> delegated, WorkflowInstanceRepository instances, WorkflowTaskRepository tasks,
        WorkflowSetupRepository setups, CancellationToken cancellationToken)
    {
        var setup = await setups.InForceAsync(caller.ClientId, cancellationToken);
        var involved = (await tasks.InstanceIdsForAsync(caller.Actor.AssigneeKeys, caller.ClientId, cancellationToken)).ToHashSet();
        foreach (var access in delegated)
        {
            var theirs = await tasks.SearchAsync(new WorkflowTaskQuery(caller.ClientId, WorkflowTaskStatus.Open, WorkflowStepTypes.Approval, DefinitionCode: access.WorkflowCode,
                AssigneeKeys: access.AssigneeKeys, Limit: 1000), cancellationToken);
            involved.UnionWith(theirs.Where(access.Covers).Select(t => t.InstanceId));
        }

        var query = new WorkflowInstanceQuery(caller.ClientId, WorkflowType: type, Limit: limit, ArchivedBefore: setup.ArchivedBefore(DateTime.UtcNow));
        if (!caller.Allows(A360Actions.View))
        {
            query = query with { StartedByKeys = caller.Actor.Keys, InstanceIds = involved };
        }

        var runs = await instances.SearchAsync(query, cancellationToken);
        involved.UnionWith(runs.Where(r => caller.Actor.IsRequesterOf(r.StartedByKeys)).Select(r => r.Id));
        return (runs, involved);
    }

    public static WorkflowRunRow Row(
        WorkflowInstance run, IReadOnlyList<WorkflowTask> open, bool mine, PlatformCaller caller, IReadOnlyList<DelegatedAccess> delegated,
        IReadOnlyDictionary<string, string> names, WorkflowEngineSettings settings, DateTime now)
    {
        var requesterBlocked = (WorkflowTask t) => t.Kind == WorkflowStepTypes.Approval && !t.AllowRequesterDecision && caller.Actor.IsRequesterOf(t.RequestedByKeys);
        DelegatedAccess? For(WorkflowTask t) => caller.Actor.IsAssignee(t) ? null : delegated.FirstOrDefault(d => d.Covers(t));
        bool CanAct(WorkflowTask t) => !requesterBlocked(t) && (caller.Actor.CanAct(t) || For(t) is not null);

        var task = open.FirstOrDefault(t => caller.Actor.IsAssignee(t) && CanAct(t)) ?? open.FirstOrDefault(CanAct) ?? open.FirstOrDefault();
        var assignees = open.SelectMany(t => t.AssignedUsers.Select(u => Name(u, names)!).Concat(t.AssignedRoles)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var running = run.Status == WorkflowInstanceStatus.Running;
        return new WorkflowRunRow(
            run.Id, run.Number, run.DefinitionCode, run.WorkflowName, WorkflowTypes.Of(run.WorkflowType), run.Title, run.SourceModule, run.RecordType, run.SourceNumber,
            run.AssetCode, run.Location, Name(run.StartedBy, names), run.StartedAt, run.Priority, run.Status ?? WorkflowInstanceStatus.Running, run.SentBack,
            run.CurrentStepName, run.RequiredBy, run.EstimatedCost, run.Description, run.CompletedAt,
            task is null ? null : new WorkflowRunTask(
                task.Id, task.Number, task.Kind, task.Outcomes, task.Actions, assignees, task.AssignedAt, task.DueAt, WorkflowSlaMonitor.StateOf(task, now, settings.AtRiskPercent),
                CanAct(task),
                CanAct(task) && task.Kind == WorkflowStepTypes.Approval && !string.IsNullOrWhiteSpace(run.StartedBy) && WorkflowStepActions.Allows(task.Actions, WorkflowStepActions.SendBack),
                caller.Allows(A360Actions.Edit) || (caller.Actor.IsAssignee(task) && task.AllowReassignment && WorkflowStepActions.Allows(task.Actions, WorkflowStepActions.Delegate)),
                For(task)?.From),
            mine, running && (caller.Allows(A360Actions.Edit) || caller.Actor.IsRequesterOf(run.StartedByKeys)), run.Attachments,
            run.Comments.Select(c => new WorkflowComment { At = c.At, By = c.By, Text = c.Text }).ToList(), Trail(run, assignees, names));
    }

    /// <summary>What happened, what is going on, and that it ends.</summary>
    private static List<WorkflowTrailEntry> Trail(WorkflowInstance run, IReadOnlyList<string> assignees, IReadOnlyDictionary<string, string> names)
    {
        var trail = run.History.Where(h => ActionOf(h) is not null || h.Action is WorkflowHistoryActions.Routed)
            .Select(h => new WorkflowTrailEntry(
                h.Action switch
                {
                    WorkflowHistoryActions.Started => "Request Submitted",
                    WorkflowHistoryActions.Cancelled => "Cancelled",
                    WorkflowHistoryActions.Routed => h.StepName ?? "",
                    _ => $"{h.StepName} – {ActionOf(h)}"
                }, Name(h.By, names), h.At, "done", CommentOf(h)))
            .ToList();
        if (run.Status == WorkflowInstanceStatus.Running)
        {
            trail.Add(new WorkflowTrailEntry(run.CurrentStepName ?? "In progress", assignees.Count == 0 ? null : string.Join(", ", assignees), null, "current", null));
            trail.Add(new WorkflowTrailEntry("Closed", null, null, "todo", null));
        }
        else if (run.Status != WorkflowInstanceStatus.Cancelled)
        {
            trail.Add(new WorkflowTrailEntry("Closed", null, run.CompletedAt, "done", null));
        }

        return trail;
    }

    private static string? ActionOf(WorkflowHistoryEntry h) => h.Action switch
    {
        WorkflowHistoryActions.Started => "Submitted",
        WorkflowHistoryActions.SentBack => WorkflowOutcomes.SentBack,
        WorkflowHistoryActions.Resubmitted => WorkflowOutcomes.Resubmitted,
        WorkflowHistoryActions.Cancelled => "Cancelled",
        // Before outcomes were kept on their own the remarks began with it.
        WorkflowHistoryActions.Decided => h.Outcome ?? h.Remarks?.Split(':')[0] ?? "Decided",
        _ => null
    };

    private static string? CommentOf(WorkflowHistoryEntry h)
    {
        if (h.Action is not (WorkflowHistoryActions.Decided or WorkflowHistoryActions.Resubmitted) || ActionOf(h) is not { } outcome) return h.Remarks;
        var rest = h.Remarks?.StartsWith(outcome, StringComparison.Ordinal) == true ? h.Remarks[outcome.Length..].TrimStart(':', ' ') : h.Remarks;
        return string.IsNullOrWhiteSpace(rest) ? null : rest;
    }

    private static string? Name(string? key, IReadOnlyDictionary<string, string> names) => key is null ? null : names.GetValueOrDefault(key, key);
}
