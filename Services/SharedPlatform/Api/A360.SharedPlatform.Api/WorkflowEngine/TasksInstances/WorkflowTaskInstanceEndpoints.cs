using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.WorkflowEngine.TasksInstances;

/// <param name="Status">Stored status, or Overdue when open past the SLA due time (as the list shows it).</param>
public sealed record WorkflowTaskInstanceResponse(
    string Id, string Number, string? WorkflowId, string? WorkflowCode, string Workflow, string Task, string? Module, string Priority, string? RelatedCode,
    string? RelatedName, string Assignee, string? AssigneeName, DateTime SlaDue, string? Description, string Status, string StoredStatus, bool IsOverdue,
    DateTime? StartedAt, DateTime? CompletedAt, string? CompletedBy, DateTime? CreatedAt, string? CreatedBy, DateTime? UpdatedAt, string? UpdatedBy,
    long Revision, bool CanEdit, string? AssigneeRole, string? WorkOrder, IReadOnlyList<string> Stages, int StageIndex, IReadOnlyList<WorkflowStageDone> StageLog,
    IReadOnlyList<WorkflowAttachment> Attachments, IReadOnlyList<WorkflowComment> Comments, bool Mine)
{
    public static WorkflowTaskInstanceResponse From(WorkflowTaskInstance t, DateTime now, bool canEdit, bool mine = false)
    {
        var overdue = t.IsOverdue(now);
        var stored = t.Status ?? WorkflowTaskInstanceStatus.Pending;
        return new(
            t.Id, t.Number, t.WorkflowId, t.WorkflowCode, t.WorkflowName, t.TaskName, t.Module, t.Priority, t.RelatedCode, t.RelatedName, t.Assignee,
            t.AssigneeName, t.SlaDueAt, t.Description, overdue ? WorkflowTaskInstanceStatus.Overdue : stored, stored, overdue, t.StartedAt, t.CompletedAt,
            t.CompletedBy, t.CreatedAt, t.CreatedBy, t.UpdatedAt, t.UpdatedBy, t.Revision, canEdit, t.AssigneeRole, t.WorkOrder,
            WorkflowTaskInstanceService.StagesOf(t), WorkflowTaskInstanceService.StageIndexOf(t), t.StageLog, t.Attachments, t.Comments, mine);
    }
}

public sealed record WorkflowTaskInstancePage(long Total, int Skip, int Limit, IReadOnlyList<WorkflowTaskInstanceResponse> Items);

/// <summary>
/// Tasks / Instances › Workflow Instances (Tasks): tasks created by hand under a workflow, with an assignee and SLA due time.
/// GET (list, summary cards, one task, form options, assignee picker), POST (Create Task), PUT (edit / change status),
/// DELETE. Seeing everyone's tasks needs the Shared Platform Services view permission, creating create, editing edit,
/// deleting delete; an assignee sees their own tasks and may change their status.
/// </summary>
public static class WorkflowTaskInstanceEndpoints
{
    private const string EntityName = "WorkflowTaskInstance";

    public static void MapWorkflowTaskInstanceEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/workflow-engine/task-instances").WithTags("Workflow Engine · Tasks / Instances");
        group.MapGet("", SearchAsync).WithName("GetWorkflowTaskInstances");
        group.MapGet("/summary", SummaryAsync).WithName("GetWorkflowTaskInstanceSummary");
        group.MapGet("/options", OptionsAsync).WithName("GetWorkflowTaskInstanceOptions");
        group.MapGet("/assignees", AssigneesAsync).WithName("GetWorkflowTaskInstanceAssignees");
        group.MapGet("/{id}", GetAsync).WithName("GetWorkflowTaskInstance");
        group.MapPost("", CreateAsync).WithName("CreateWorkflowTaskInstance");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateWorkflowTaskInstance");
        group.MapPost("/{id}/advance", (string id, HttpContext c, WorkflowTaskInstanceService s, ICurrentUserAccessor u, ICallerAccessProvider a, IEventLogger l, CancellationToken t) =>
            ActAsync(c, u, a, l, t, "next stage", caller => s.AdvanceAsync(id, caller.Actor, caller.Allows(A360Actions.Edit), caller.ClientId, t))).WithName("AdvanceWorkflowTaskInstance");
        group.MapPost("/{id}/complete", (string id, HttpContext c, WorkflowTaskInstanceService s, ICurrentUserAccessor u, ICallerAccessProvider a, IEventLogger l, CancellationToken t) =>
            ActAsync(c, u, a, l, t, "completed", caller => s.SetStatusAsync(id, WorkflowTaskInstanceStatus.Completed, caller.Actor, caller.Allows(A360Actions.Edit), caller.ClientId, t)))
            .WithName("CompleteWorkflowTaskInstance");
        group.MapPost("/{id}/cancel", (string id, HttpContext c, WorkflowTaskInstanceService s, ICurrentUserAccessor u, ICallerAccessProvider a, IEventLogger l, CancellationToken t) =>
            ActAsync(c, u, a, l, t, "cancelled", caller => s.SetStatusAsync(id, WorkflowTaskInstanceStatus.Cancelled, caller.Actor, true, caller.ClientId, t), A360Actions.Edit))
            .WithName("CancelWorkflowTaskInstance");
        group.MapPost("/{id}/reassign", (string id, ReassignTaskInstanceRequest r, HttpContext c, WorkflowTaskInstanceService s, ICurrentUserAccessor u, ICallerAccessProvider a, IEventLogger l, CancellationToken t) =>
            ActAsync(c, u, a, l, t, "reassigned", caller => s.ReassignAsync(id, r.Assignee, caller.Actor, caller.ClientId, t), A360Actions.Edit)).WithName("ReassignWorkflowTaskInstance");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteWorkflowTaskInstance");
    }

    /// <summary>
    /// The list, newest first. Filters as on the screen: module, workflow (id, code or name), status (incl. Overdue), priority,
    /// assignee; search over number, workflow, task, related code / name and assignee; mine=true for my tasks only.
    /// </summary>
    private static Task<IResult> SearchAsync(
        string? module, string? workflow, string? status, string? priority, string? assignee, bool? mine, string? search, int? skip, int? limit,
        HttpContext context, WorkflowTaskInstanceRepository tasks, WorkflowSetupRepository setups, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var setup = await setups.InForceAsync(caller.ClientId, cancellationToken);
            var query = Query(caller, now, mine, module, workflow, status, priority, assignee, search) with
            {
                Skip = Math.Max(0, skip ?? 0), Limit = Math.Clamp(limit ?? 50, 1, 1000), ArchivedBefore = setup.ArchivedBefore(now)
            };
            var (items, total) = await tasks.SearchAsync(query, cancellationToken);
            var canEdit = caller.Allows(A360Actions.Edit);
            return Results.Ok(new WorkflowTaskInstancePage(total, query.Skip, query.Limit,
                items.Select(t => WorkflowTaskInstanceResponse.From(t, now, canEdit || WorkflowTaskInstanceService.IsAssignee(t, caller.Actor),
                    WorkflowTaskInstanceService.IsAssignee(t, caller.Actor))).ToList()));
        });

    /// <summary>The cards: Total Instances, Pending, In Progress, Completed, Cancelled, Overdue (same filters as the list, except status).</summary>
    private static Task<IResult> SummaryAsync(
        string? module, string? workflow, string? priority, string? assignee, bool? mine, string? search, HttpContext context, WorkflowTaskInstanceRepository tasks,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await tasks.CountsAsync(Query(caller, DateTime.UtcNow, mine, module, workflow, null, priority, assignee, search), cancellationToken)));

    private static Task<IResult> OptionsAsync(
        HttpContext context, WorkflowDefinitionRepository definitions, WorkflowEngineSettings settings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var workflows = (await definitions.SearchAsync(caller.ClientId, null, null, null, cancellationToken))
                .Where(d => d.Status != WorkflowDefinitionStatus.Archived)
                .Select(d => new { d.Id, d.Code, d.Name, d.Module, d.Status });
            return Results.Ok(new
            {
                Workflows = workflows,
                Modules = settings.TaskModules,
                Priorities = WorkflowTaskInstancePriorities.All,
                DefaultPriority = WorkflowTaskInstancePriorities.Medium,
                Statuses = WorkflowTaskInstanceStatus.All,
                FilterStatuses = WorkflowTaskInstanceStatus.All.Append(WorkflowTaskInstanceStatus.Overdue)
            });
        });

    /// <summary>"Select assignee": active users matching the search.</summary>
    private static Task<IResult> AssigneesAsync(
        string? search, int? limit, HttpContext context, PlatformUsers users, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async _ =>
            Results.Ok(await users.SearchAsync(search, limit ?? 50, cancellationToken)));

    private static Task<IResult> GetAsync(
        string id, HttpContext context, WorkflowTaskInstanceRepository tasks, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await tasks.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } task)
            {
                return Results.NotFound();
            }

            var isAssignee = WorkflowTaskInstanceService.IsAssignee(task, caller.Actor);
            return isAssignee || caller.Allows(A360Actions.View)
                ? Results.Ok(WorkflowTaskInstanceResponse.From(task, DateTime.UtcNow, isAssignee || caller.Allows(A360Actions.Edit)))
                : Results.NotFound();
        });

    private static Task<IResult> CreateAsync(
        SaveWorkflowTaskInstanceRequest request, HttpContext context, WorkflowTaskInstanceService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, caller => Validated(async () =>
        {
            var task = await service.CreateAsync(request, caller.Actor, caller.ClientId, caller.TenantId, cancellationToken);
            await eventLogger.LogAsync(EntityName, task.Id, $"{task.Number} {task.WorkflowName} / {task.TaskName}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/workflow-engine/task-instances/{task.Id}", WorkflowTaskInstanceResponse.From(task, DateTime.UtcNow, true));
        }), A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveWorkflowTaskInstanceRequest request, HttpContext context, WorkflowTaskInstanceService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, caller => Validated(async () =>
        {
            var task = await service.UpdateAsync(id, request, caller.Actor, caller.Allows(A360Actions.Edit), caller.ClientId, cancellationToken);
            await eventLogger.LogAsync(EntityName, task.Id, $"{task.Number} {task.WorkflowName} / {task.TaskName} ({task.Status})", EventAction.Updated, cancellationToken);
            return Results.Ok(WorkflowTaskInstanceResponse.From(task, DateTime.UtcNow, true));
        }));

    private static Task<IResult> ActAsync(
        HttpContext context, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken, string what,
        Func<PlatformCaller, Task<WorkflowTaskInstance>> act, string? action = null) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, caller => Validated(async () =>
        {
            var task = await act(caller);
            await eventLogger.LogAsync(EntityName, task.Id, $"{task.Number} {task.WorkflowName} / {task.TaskName}: {what}", EventAction.Updated, cancellationToken);
            var mine = WorkflowTaskInstanceService.IsAssignee(task, caller.Actor);
            return Results.Ok(WorkflowTaskInstanceResponse.From(task, DateTime.UtcNow, mine || caller.Allows(A360Actions.Edit), mine));
        }), action);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, WorkflowTaskInstanceService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var task = await service.DeleteAsync(id, caller.Actor, caller.ClientId, cancellationToken);
            await eventLogger.LogAsync(EntityName, task.Id, $"{task.Number} {task.WorkflowName} / {task.TaskName}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    /// <summary>Everyone's tasks with the view permission; otherwise (or with mine=true) only the caller's own.</summary>
    private static WorkflowTaskInstanceQuery Query(
        PlatformCaller caller, DateTime now, bool? mine, string? module, string? workflow, string? status, string? priority, string? assignee, string? search) =>
        new(caller.ClientId, now, module, workflow, status, priority, assignee,
            mine == true || !caller.Allows(A360Actions.View) ? caller.Actor.Keys : null, search);

    private static async Task<IResult> Validated(Func<Task<IResult>> body)
    {
        try
        {
            return await body();
        }
        catch (WorkflowTaskInstanceValidationException invalid)
        {
            return Results.ValidationProblem(invalid.Errors);
        }
    }
}
