
using A360.Workflows.Api.Contracts;
using A360.Workflows.Api.Validation;
using A360.Workflows.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Domain.Workflows;
using A360.Security;

namespace A360.Workflows.Api.Endpoints;

public static class WorkflowApprovalTaskEndpoints
{
    public static RouteGroupBuilder MapWorkflowApprovalTaskEndpoints(
        this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/workflow-approval-tasks")
            .WithTags("WorkflowApprovalTasks");

        group.MapGet("", GetWorkflowApprovalTasksAsync)
            .WithName("GetWorkflowApprovalTasks");

        group.MapGet("/mine", GetMyPendingTasksAsync)
            .WithName("GetMyPendingApprovalTasks");

        group.MapPut("/by-source", SyncFromSourceAsync)
            .WithName("SyncApprovalTasksFromSource");

        group.MapGet("/{id}", GetWorkflowApprovalTaskByIdAsync)
            .WithName("GetWorkflowApprovalTaskById");

        group.MapGet("/my-tasks/{assignedTo}", GetMyWorkflowApprovalTasksAsync)
            .WithName("GetMyWorkflowApprovalTasks");

        group.MapPost("", CreateWorkflowApprovalTaskAsync)
            .WithName("CreateWorkflowApprovalTask");

        group.MapPut("/{id}", UpdateWorkflowApprovalTaskAsync)
            .WithName("UpdateWorkflowApprovalTask");

        group.MapDelete("/{id}", DeleteWorkflowApprovalTaskAsync)
            .WithName("DeleteWorkflowApprovalTask");

        return group;
    }

    private static async Task<IResult> GetWorkflowApprovalTasksAsync(
        IWorkflowApprovalTaskRepository repository,
        CancellationToken cancellationToken)
    {
        var workflowApprovalTasks = await repository.GetAllAsync(
            cancellationToken);

        return Results.Ok(
            workflowApprovalTasks.Select(WorkflowApprovalTaskResponse.FromEntity));
    }

    private static async Task<IResult> GetWorkflowApprovalTaskByIdAsync(
        string id,
        IWorkflowApprovalTaskRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid workflow approval task id." });
        }

        var workflowApprovalTask = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (workflowApprovalTask is null)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "WorkflowApprovalTask",
            workflowApprovalTask.Id,
            workflowApprovalTask.WorkflowName,
            EventAction.Viewed,
            cancellationToken);

        return Results.Ok(WorkflowApprovalTaskResponse.FromEntity(workflowApprovalTask));
    }

    /// <summary>
    /// The signed-in user's pending approvals from every module: tasks named for them or for one of their roles.
    /// Administrators see every pending task.
    /// </summary>
    private static async Task<IResult> GetMyPendingTasksAsync(
        IWorkflowApprovalTaskRepository repository,
        ICallerAccessProvider accessProvider,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var user = currentUser.GetCurrentUser();
        var access = await accessProvider.GetAsync(cancellationToken);
        if (user is null || access is null)
        {
            return Results.Json(new { message = "Your permissions could not be checked. Try again in a moment." },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var tasks = await repository.GetPendingForAsync(user.UserName, access.Roles ?? [], access.FullAccess, user.ClientId, cancellationToken);
        return Results.Ok(tasks.Select(WorkflowApprovalTaskResponse.FromEntity));
    }

    /// <summary>
    /// Another module's approval request, as it stands now (one task per level). Only services may call this: the
    /// tasks mirror the module's own records. Repeats and late retries are harmless.
    /// </summary>
    private static async Task<IResult> SyncFromSourceAsync(
        ApprovalSyncRequest request,
        IWorkflowApprovalTaskRepository repository,
        ICallerAccessProvider accessProvider,
        CancellationToken cancellationToken)
    {
        var access = await accessProvider.GetAsync(cancellationToken);
        if (access?.IsService != true)
        {
            return Results.Json(new { message = "Only A360 services may sync approval tasks." }, statusCode: StatusCodes.Status403Forbidden);
        }

        if (string.IsNullOrWhiteSpace(request.SourceModule) || string.IsNullOrWhiteSpace(request.SourceId)
            || string.IsNullOrWhiteSpace(request.SourceType) || request.Steps is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Source"] = ["SourceModule, SourceType, SourceId and Steps are required"]
            });
        }

        var changed = await repository.SyncFromSourceAsync(request, cancellationToken);
        return Results.Ok(new { changed });
    }

    private static async Task<IResult> GetMyWorkflowApprovalTasksAsync(
        string assignedTo,
        IWorkflowApprovalTaskRepository repository,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(assignedTo))
        {
            return Results.BadRequest(
                new { message = "AssignedTo is required." });
        }

        var workflowApprovalTasks = await repository.GetByAssignedToAsync(
            assignedTo,
            cancellationToken);

        return Results.Ok(
            workflowApprovalTasks.Select(WorkflowApprovalTaskResponse.FromEntity));
    }

    private static async Task<IResult> CreateWorkflowApprovalTaskAsync(
        CreateWorkflowApprovalTaskRequest request,
        IWorkflowApprovalTaskRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var workflowApprovalTask = await repository.CreateAsync(
            request.ToEntity(),
            cancellationToken);

        await eventLogger.LogAsync(
            "WorkflowApprovalTask",
            workflowApprovalTask.Id,
            workflowApprovalTask.WorkflowName,
            EventAction.Created,
            cancellationToken);

        return Results.Created(
            $"/api/workflow-approval-tasks/{workflowApprovalTask.Id}",
            WorkflowApprovalTaskResponse.FromEntity(workflowApprovalTask));
    }

    private static async Task<IResult> UpdateWorkflowApprovalTaskAsync(
        string id,
        UpdateWorkflowApprovalTaskRequest request,
        IWorkflowApprovalTaskRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid workflow approval task id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var workflowApprovalTask = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (workflowApprovalTask is null)
        {
            return Results.NotFound();
        }

        request.ApplyTo(workflowApprovalTask);

        var updated = await repository.UpdateAsync(
            id,
            workflowApprovalTask,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "WorkflowApprovalTask",
            workflowApprovalTask.Id,
            workflowApprovalTask.WorkflowName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(WorkflowApprovalTaskResponse.FromEntity(workflowApprovalTask));
    }

    private static async Task<IResult> DeleteWorkflowApprovalTaskAsync(
        string id,
        IWorkflowApprovalTaskRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid workflow approval task id." });
        }

        var workflowApprovalTask = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (workflowApprovalTask is null)
        {
            return Results.NotFound();
        }

        var deleted = await repository.DeleteAsync(
            id,
            cancellationToken);

        if (!deleted)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "WorkflowApprovalTask",
            workflowApprovalTask.Id,
            workflowApprovalTask.WorkflowName,
            EventAction.Deleted,
            cancellationToken);

        return Results.NoContent();
    }
}
