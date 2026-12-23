using System.Text.Json;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.WorkflowEngine.TasksInstances;

/// <summary>Start by <see cref="DefinitionCode"/>, or by <see cref="Module"/> + <see cref="TriggerEvent"/>.</summary>
/// <param name="RequiredBy">When the requester needs the decision.</param>
/// <param name="Version">An older published version, when the engine's settings allow it.</param>
/// <param name="EstimatedCost">Also given to conditions as data field "estimatedCost".</param>
public sealed record StartWorkflowRequest(
    string? DefinitionCode, string? Module, string? TriggerEvent, string? RecordType, string? SourceId, string? SourceNumber, string? Title,
    string? Link, string? Priority, Dictionary<string, JsonElement>? Data, string? RequestedBy,
    string? Description = null, DateTime? RequiredBy = null, decimal? EstimatedCost = null, int? Version = null, string? AssetCode = null, string? Location = null);

public sealed record CancelWorkflowRequest(string? Reason);

public sealed record WorkflowInstanceSummary(
    string Id, string Number, string DefinitionCode, string WorkflowName, int Version, string? SourceModule, string? RecordType,
    string? SourceId, string? SourceNumber, string? Title, string? Priority, string Status, string? CurrentStepKey, string? CurrentStepName,
    string? Outcome, string? StartedBy, DateTime StartedAt, DateTime? CompletedAt, string WorkflowType, string? Description, DateTime? RequiredBy,
    decimal? EstimatedCost)
{
    public static WorkflowInstanceSummary From(WorkflowInstance i) => new(
        i.Id, i.Number, i.DefinitionCode, i.WorkflowName, i.Version, i.SourceModule, i.RecordType, i.SourceId, i.SourceNumber, i.Title,
        i.Priority, i.Status ?? WorkflowInstanceStatus.Running, i.CurrentStepKey, i.CurrentStepName, i.Outcome, i.StartedBy, i.StartedAt, i.CompletedAt,
        WorkflowTypes.Of(i.WorkflowType), i.Description, i.RequiredBy, i.EstimatedCost);
}

public sealed record WorkflowInstanceResponse(
    WorkflowInstanceSummary Instance, string? Link, IReadOnlyDictionary<string, string?> Data, IReadOnlyList<WorkflowHistoryEntry> History,
    IReadOnlyList<WorkflowTaskResponse> Tasks, WorkflowGraph? Graph, bool Created);

/// <summary>
/// Tasks / Instances: start workflows (people, or other modules with a service token), follow runs with their history
/// and tasks, and cancel a run. Everyone sees runs they started or have a task in; seeing all runs needs the Shared
/// Platform Services view permission, and cancelling someone else's run the edit permission.
/// </summary>
public static class WorkflowInstanceEndpoints
{
    private const string EntityName = "WorkflowInstance";

    public static RouteGroupBuilder MapWorkflowInstanceEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/workflow-engine/instances").WithTags("Workflow Engine · Instances");
        group.MapGet("", SearchAsync).WithName("GetWorkflowInstances");
        group.MapGet("/by-source", BySourceAsync).WithName("GetWorkflowInstancesBySource");
        group.MapGet("/{id}", GetAsync).WithName("GetWorkflowInstance");
        group.MapPost("", StartAsync).WithName("StartWorkflowInstance");
        group.MapPost("/{id}/cancel", CancelAsync).WithName("CancelWorkflowInstance");
        return group;
    }

    /// <param name="scope">mine (default for people without the view permission): runs I started or have a task in; all: every run.</param>
    private static Task<IResult> SearchAsync(
        string? scope, string? status, string? definitionCode, string? sourceModule, string? recordType, string? search, int? limit,
        HttpContext context, WorkflowInstanceRepository instances, WorkflowTaskRepository tasks, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var everything = string.Equals(scope, "all", StringComparison.OrdinalIgnoreCase)
                             || (scope is null && caller.Allows(A360Actions.View));
            if (everything && !caller.Allows(A360Actions.View))
            {
                return PlatformAccess.Forbidden($"Seeing every workflow run needs the view permission in {PlatformAccess.PermissionModule}.");
            }

            var query = new WorkflowInstanceQuery(caller.ClientId, status, definitionCode, sourceModule, recordType, null, search, Limit: limit ?? 200);
            if (!everything)
            {
                query = query with
                {
                    StartedByKeys = caller.Actor.Keys,
                    InstanceIds = await tasks.InstanceIdsForAsync(caller.Actor.AssigneeKeys, caller.ClientId, cancellationToken)
                };
            }

            return Results.Ok((await instances.SearchAsync(query, cancellationToken)).Select(WorkflowInstanceSummary.From));
        });

    /// <summary>A module's record → its runs, newest first (how a module reads its approval result).</summary>
    private static Task<IResult> BySourceAsync(
        string? module, string? recordType, string? sourceId, HttpContext context, WorkflowInstanceRepository instances,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (string.IsNullOrWhiteSpace(module) || string.IsNullOrWhiteSpace(sourceId))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["SourceId"] = ["module and sourceId are required"] });
            }

            var found = await instances.SearchAsync(
                new WorkflowInstanceQuery(caller.ClientId, SourceModule: module, RecordType: recordType, SourceId: sourceId, Limit: 50), cancellationToken);
            return Results.Ok(found.Select(WorkflowInstanceSummary.From));
        }, A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, WorkflowInstanceRepository instances, WorkflowTaskRepository tasks, WorkflowRunner runner,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await instances.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } instance)
            {
                return Results.NotFound();
            }

            var instanceTasks = await tasks.ForInstanceAsync(instance.Id, cancellationToken);
            if (!caller.Allows(A360Actions.View) && !caller.Actor.IsRequesterOf(instance.StartedByKeys)
                && !instanceTasks.Any(caller.Actor.IsAssignee))
            {
                return Results.NotFound();
            }

            return Results.Ok(await ResponseAsync(instance, instanceTasks, runner, caller, false, cancellationToken));
        });

    private static Task<IResult> StartAsync(
        StartWorkflowRequest request, HttpContext context, WorkflowRunner runner, WorkflowTaskRepository tasks, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var data = WorkflowEngineAccess.ToData(request.Data);
            var errors = WorkflowEngineAccess.CheckData(data);
            if (request.Title?.Length > 300) errors["Title"] = ["Title is at most 300 characters"];
            if (request.Description?.Length > 4000) errors["Description"] = ["Description is at most 4000 characters"];
            if (request.AssetCode?.Length > 100) errors["AssetCode"] = ["Asset is at most 100 characters"];
            if (request.Location?.Length > 200) errors["Location"] = ["Location is at most 200 characters"];
            if (request.EstimatedCost is < 0) errors["EstimatedCost"] = ["Estimated cost can't be negative"];
            if (!caller.Actor.IsService && !string.IsNullOrWhiteSpace(request.RequestedBy)) errors["RequestedBy"] = ["Only another module may start a run for someone else"];
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            var result = await runner.StartAsync(new StartWorkflowCommand(
                request.DefinitionCode, request.Module, request.TriggerEvent, request.RecordType, request.SourceId, request.SourceNumber,
                request.Title, request.Link, request.Priority, data, request.RequestedBy, caller.ClientId, caller.TenantId,
                request.Description, AsUtc(request.RequiredBy), request.EstimatedCost, request.Version, request.AssetCode, request.Location), caller.Actor, cancellationToken);
            if (result.Created)
            {
                await eventLogger.LogAsync(EntityName, result.Instance.Id, $"{result.Instance.Number} {result.Instance.WorkflowName}", EventAction.Submitted, cancellationToken);
            }

            var response = await ResponseAsync(result.Instance, await tasks.ForInstanceAsync(result.Instance.Id, cancellationToken), runner, caller, result.Created, cancellationToken);
            return result.Created
                ? Results.Created($"/api/workflow-engine/instances/{result.Instance.Id}", response)
                : Results.Ok(response);
        });

    private static Task<IResult> CancelAsync(
        string id, CancelWorkflowRequest? request, HttpContext context, WorkflowInstanceRepository instances, WorkflowRunner runner,
        WorkflowTaskRepository tasks, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (string.IsNullOrWhiteSpace(request?.Reason))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Reason"] = ["Say why the run is cancelled"] });
            }

            if (await instances.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } instance)
            {
                return Results.NotFound();
            }

            if (!caller.Allows(A360Actions.Edit) && !caller.Actor.IsRequesterOf(instance.StartedByKeys))
            {
                return PlatformAccess.Forbidden("Only the person who started the run, or someone allowed to edit workflows, can cancel it.");
            }

            instance = await runner.CancelAsync(instance.Id, request.Reason.Trim(), caller.Actor, caller.ClientId, cancellationToken);
            await eventLogger.LogWithReasonAsync(EntityName, instance.Id, $"{instance.Number} {instance.WorkflowName}", EventAction.Cancelled,
                request.Reason.Trim(), cancellationToken: cancellationToken);
            return Results.Ok(await ResponseAsync(instance, await tasks.ForInstanceAsync(instance.Id, cancellationToken), runner, caller, false, cancellationToken));
        });

    public static DateTime? AsUtc(DateTime? value) =>
        value is not { } at ? null : at.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : at.ToUniversalTime();

    public static async Task<WorkflowInstanceResponse> ResponseAsync(
        WorkflowInstance instance, IReadOnlyList<WorkflowTask> tasks, WorkflowRunner runner, PlatformCaller caller, bool created,
        CancellationToken cancellationToken)
    {
        WorkflowGraph? graph = null;
        try
        {
            graph = await runner.GraphAsync(instance, cancellationToken);
        }
        catch (PlatformException)
        {
            // The version is gone (should not happen); the run is still shown.
        }

        return new WorkflowInstanceResponse(
            WorkflowInstanceSummary.From(instance), instance.Link, instance.Data, instance.History,
            tasks.Select(t => WorkflowTaskResponse.From(t, caller.Actor)).ToList(), graph, created);
    }
}
