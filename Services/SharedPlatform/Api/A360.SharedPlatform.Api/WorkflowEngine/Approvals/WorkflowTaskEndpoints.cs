using System.Text.Json;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.WorkflowEngine.Approvals;

/// <param name="Data">Values the decision adds to the run (conditions further on can read them).</param>
public sealed record DecideWorkflowTaskRequest(string? Outcome, string? Remarks, Dictionary<string, JsonElement>? Data);

public sealed record ReassignWorkflowTaskRequest(List<string>? Users, List<string>? Roles, string? Reason);

public sealed record WorkflowTaskResponse(
    string Id, string Number, string InstanceId, string InstanceNumber, string DefinitionCode, string WorkflowName, string StepKey,
    string StepName, string Kind, string? ApprovalMode, IReadOnlyList<string> Outcomes, IReadOnlyList<string> AssignedUsers,
    IReadOnlyList<string> AssignedRoles, string? Title, string? SourceModule, string? RecordType, string? SourceId, string? SourceNumber,
    string? Link, string? Priority, string? RequestedBy, DateTime AssignedAt, DateTime? DueAt, string SlaState, int EscalationLevel,
    IReadOnlyList<WorkflowTaskEscalation> Escalations, string Status, string? Outcome, string? CompletedBy, DateTime? CompletedAt,
    string? Remarks, bool CanAct, string? CalendarCode, DateTime? AtRiskAt)
{
    public static WorkflowTaskResponse From(WorkflowTask t, PlatformActor actor) => new(
        t.Id, t.Number, t.InstanceId, t.InstanceNumber, t.DefinitionCode, t.WorkflowName, t.StepKey, t.StepName, t.Kind, t.ApprovalMode,
        t.Outcomes, t.AssignedUsers, t.AssignedRoles, t.Title, t.SourceModule, t.RecordType, t.SourceId, t.SourceNumber, t.Link, t.Priority,
        t.RequestedBy, t.AssignedAt, t.DueAt, t.SlaState, t.EscalationLevel, t.Escalations, t.Status ?? WorkflowTaskStatus.Open, t.Outcome,
        t.CompletedBy, t.CompletedAt, t.Remarks,
        t.Status == WorkflowTaskStatus.Open && actor.CanAct(t)
        && !(t.Kind == WorkflowStepTypes.Approval && !t.AllowRequesterDecision && actor.IsRequesterOf(t.RequestedByKeys)),
        t.CalendarCode, t.AtRiskAt);
}

/// <summary>
/// Approvals and tasks: each person's work list (assigned to them by name or through a role), deciding (approve /
/// reject, or a Task step's outcome) and handing a task on. Everyone's tasks need the Shared Platform Services view
/// permission; reassigning a task that isn't yours needs edit.
/// </summary>
public static class WorkflowTaskEndpoints
{
    private const string EntityName = "WorkflowTask";

    public static RouteGroupBuilder MapWorkflowTaskEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/workflow-engine/tasks").WithTags("Workflow Engine · Approvals & Tasks");
        group.MapGet("/mine", MineAsync).WithName("GetMyWorkflowTasks");
        group.MapGet("/mine/count", CountMineAsync).WithName("CountMyWorkflowTasks");
        group.MapGet("", SearchAsync).WithName("GetWorkflowTasks");
        group.MapGet("/{id}", GetAsync).WithName("GetWorkflowTask");
        group.MapPost("/{id}/decide", DecideAsync).WithName("DecideWorkflowTask");
        group.MapPost("/{id}/approve", (string id, DecideWorkflowTaskRequest? request, HttpContext context, WorkflowRunner runner,
                ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
            DecideAsync(id, new DecideWorkflowTaskRequest(WorkflowOutcomes.Approved, request?.Remarks, request?.Data), context, runner, currentUser, access, eventLogger, cancellationToken))
            .WithName("ApproveWorkflowTask");
        group.MapPost("/{id}/reject", (string id, DecideWorkflowTaskRequest? request, HttpContext context, WorkflowRunner runner,
                ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
            DecideAsync(id, new DecideWorkflowTaskRequest(WorkflowOutcomes.Rejected, request?.Remarks, request?.Data), context, runner, currentUser, access, eventLogger, cancellationToken))
            .WithName("RejectWorkflowTask");
        group.MapPost("/{id}/send-back", SendBackAsync).WithName("SendBackWorkflowTask");
        group.MapPost("/{id}/reassign", ReassignAsync).WithName("ReassignWorkflowTask");
        return group;
    }

    /// <param name="kind">Approval or Task; none = both.</param>
    /// <param name="status">Open by default; "any" for all.</param>
    private static Task<IResult> MineAsync(
        string? kind, string? status, string? slaState, string? search, int? limit, HttpContext context, WorkflowTaskRepository tasks,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var found = await tasks.SearchAsync(new WorkflowTaskQuery(
                caller.ClientId, StatusFilter(status), kind, slaState, Search: search, AssigneeKeys: caller.Actor.AssigneeKeys, Limit: limit ?? 200), cancellationToken);
            return Results.Ok(found.Select(t => WorkflowTaskResponse.From(t, caller.Actor)));
        });

    private static Task<IResult> CountMineAsync(
        HttpContext context, WorkflowTaskRepository tasks, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var open = await tasks.SearchAsync(new WorkflowTaskQuery(
                caller.ClientId, WorkflowTaskStatus.Open, AssigneeKeys: caller.Actor.AssigneeKeys, Limit: 1000), cancellationToken);
            return Results.Ok(new
            {
                Open = open.Count,
                Approvals = open.Count(t => t.Kind == WorkflowStepTypes.Approval),
                Tasks = open.Count(t => t.Kind == WorkflowStepTypes.Task),
                AtRisk = open.Count(t => t.SlaState == WorkflowSlaStates.AtRisk),
                Breached = open.Count(t => t.SlaState == WorkflowSlaStates.Breached)
            });
        });

    private static Task<IResult> SearchAsync(
        string? kind, string? status, string? slaState, string? definitionCode, string? instanceId, string? search, int? limit,
        HttpContext context, WorkflowTaskRepository tasks, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var found = await tasks.SearchAsync(new WorkflowTaskQuery(
                caller.ClientId, StatusFilter(status), kind, slaState, definitionCode, instanceId, search, Limit: limit ?? 200), cancellationToken);
            return Results.Ok(found.Select(t => WorkflowTaskResponse.From(t, caller.Actor)));
        }, A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, WorkflowTaskRepository tasks, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await tasks.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } task
            && (caller.Allows(A360Actions.View) || caller.Actor.IsAssignee(task) || caller.Actor.IsRequesterOf(task.RequestedByKeys))
                ? Results.Ok(WorkflowTaskResponse.From(task, caller.Actor))
                : Results.NotFound());

    private static Task<IResult> DecideAsync(
        string id, DecideWorkflowTaskRequest? request, HttpContext context, WorkflowRunner runner, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var data = WorkflowEngineAccess.ToData(request?.Data);
            var errors = WorkflowEngineAccess.CheckData(data);
            if (request?.Remarks?.Length > 2000) errors["Remarks"] = ["Remarks are at most 2000 characters"];
            if (string.IsNullOrWhiteSpace(request?.Outcome)) errors["Outcome"] = ["Outcome is required"];
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            var result = await runner.DecideAsync(id, request!.Outcome, request.Remarks, data, caller.Actor, caller.ClientId, cancellationToken);
            var action = result.Task.Outcome switch
            {
                WorkflowOutcomes.Approved => EventAction.Approved,
                WorkflowOutcomes.Rejected => EventAction.Rejected,
                _ => EventAction.Updated
            };
            await eventLogger.LogWithReasonAsync(EntityName, result.Task.Id, $"{result.Task.Number} {result.Task.StepName} ({result.Instance.Number})", action,
                request.Remarks, $"Outcome: {result.Task.Outcome}", cancellationToken: cancellationToken);
            return Results.Ok(new
            {
                Task = WorkflowTaskResponse.From(result.Task, caller.Actor),
                Instance = WorkflowInstanceSummary.From(result.Instance)
            });
        });

    /// <summary>Asks the requester to change the request (Remarks say what); it comes back to this step when they resubmit.</summary>
    private static Task<IResult> SendBackAsync(
        string id, DecideWorkflowTaskRequest? request, HttpContext context, WorkflowRunner runner, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (string.IsNullOrWhiteSpace(request?.Remarks) || request.Remarks.Length > 2000)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Remarks"] = ["Say what the requester should change (at most 2000 characters)"] });
            }

            var result = await runner.SendBackAsync(id, request.Remarks.Trim(), caller.Actor, caller.ClientId, cancellationToken);
            await eventLogger.LogWithReasonAsync(EntityName, result.Task.Id, $"{result.Task.Number} {result.Task.StepName} ({result.Instance.Number})", "Sent back",
                request.Remarks.Trim(), cancellationToken: cancellationToken);
            return Results.Ok(new { Task = WorkflowTaskResponse.From(result.Task, caller.Actor), Instance = WorkflowInstanceSummary.From(result.Instance) });
        });

    private static Task<IResult> ReassignAsync(
        string id, ReassignWorkflowTaskRequest? request, HttpContext context, WorkflowRunner runner, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (string.IsNullOrWhiteSpace(request?.Reason))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Reason"] = ["Say why the task is handed on"] });
            }

            var task = await runner.ReassignAsync(id, request.Users ?? [], request.Roles ?? [], request.Reason.Trim(), caller.Actor,
                caller.Allows(A360Actions.Edit), caller.ClientId, cancellationToken);
            await eventLogger.LogWithReasonAsync(EntityName, task.Id, $"{task.Number} {task.StepName}", "Reassigned", request.Reason.Trim(),
                $"Now: {string.Join(", ", task.AssignedUsers.Concat(task.AssignedRoles))}", cancellationToken: cancellationToken);
            return Results.Ok(WorkflowTaskResponse.From(task, caller.Actor));
        });

    private static string? StatusFilter(string? status) =>
        string.Equals(status, "any", StringComparison.OrdinalIgnoreCase) ? null : status ?? WorkflowTaskStatus.Open;
}
