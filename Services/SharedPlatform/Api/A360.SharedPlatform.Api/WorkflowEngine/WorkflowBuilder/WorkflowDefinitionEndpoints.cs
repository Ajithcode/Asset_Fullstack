using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Security;

namespace A360.SharedPlatform.Api.WorkflowEngine.WorkflowBuilder;

/// <summary>The New Workflow form (Workflow Name *, Applicable Module *, Workflow Type, Description) plus the builder's fields.</summary>
/// <param name="Code">Optional; a WF- number is given when left out.</param>
/// <param name="WorkflowType">Approval Workflow (default) or Process Workflow.</param>
public sealed record SaveWorkflowDefinitionRequest(
    string? Code, string? Name, string? Description, string? Module, string? RecordType, string? TriggerEvent, string? Priority, WorkflowGraph? Draft,
    string? WorkflowType = null);

/// <param name="Data">Sample values for the conditions.</param>
public sealed record TestWorkflowRequest(WorkflowGraph? Graph, Dictionary<string, System.Text.Json.JsonElement>? Data);

public sealed record TestedStep(string Key, string Name, string Type, string? Outcome);

/// <param name="Path">The steps passed, from Start; every approval approved and every task done.</param>
/// <param name="Result">How the run ended; null when it didn't.</param>
public sealed record TestWorkflowResult(bool Passed, IReadOnlyList<WorkflowValidationIssue> Issues, IReadOnlyList<TestedStep> Path, string? Result);

public sealed record PublishWorkflowRequest(string? Notes);

public sealed record CloneWorkflowRequest(string? Code, string? Name);

public sealed record WorkflowDefinitionSummary(
    string Id, string Code, string Name, string? Description, string? Module, string? RecordType, string? TriggerEvent, string Status,
    int? PublishedVersion, int LatestVersion, bool HasUnpublishedChanges, int StepCount, DateTime? UpdatedAt, string? UpdatedBy, string WorkflowType,
    long Instances = 0)
{
    public static WorkflowDefinitionSummary From(WorkflowDefinition d) => new(
        d.Id, d.Code, d.Name, d.Description, d.Module, d.RecordType, d.TriggerEvent, d.Status ?? WorkflowDefinitionStatus.Draft,
        d.PublishedVersion, d.LatestVersion, d.HasUnpublishedChanges, d.Draft.Steps.Count, d.UpdatedAt, d.UpdatedBy, WorkflowTypes.Of(d.WorkflowType));
}

public sealed record WorkflowDefinitionResponse(
    string Id, string Code, string Name, string? Description, string? Module, string? RecordType, string? TriggerEvent, string? Priority,
    string Status, WorkflowGraph Draft, int? PublishedVersion, int LatestVersion, DateTime? PublishedAt, string? PublishedBy,
    bool HasUnpublishedChanges, IReadOnlyList<WorkflowValidationIssue> Issues, DateTime? CreatedAt, string? CreatedBy, DateTime? UpdatedAt, string? UpdatedBy,
    string WorkflowType)
{
    public static WorkflowDefinitionResponse From(WorkflowDefinition d) => new(
        d.Id, d.Code, d.Name, d.Description, d.Module, d.RecordType, d.TriggerEvent, d.Priority, d.Status ?? WorkflowDefinitionStatus.Draft,
        d.Draft, d.PublishedVersion, d.LatestVersion, d.PublishedAt, d.PublishedBy, d.HasUnpublishedChanges,
        WorkflowGraphValidator.Validate(d.Draft), d.CreatedAt, d.CreatedBy, d.UpdatedAt, d.UpdatedBy, WorkflowTypes.Of(d.WorkflowType));
}

public sealed record WorkflowVersionResponse(
    string Id, string DefinitionId, string Code, string Name, int Version, string? Module, string? RecordType, string? TriggerEvent,
    WorkflowGraph Graph, string? Notes, string? PublishedBy, DateTime PublishedAt, bool Live)
{
    public static WorkflowVersionResponse From(WorkflowVersion v, int? live) => new(
        v.Id, v.DefinitionId, v.Code, v.Name, v.Version, v.Module, v.RecordType, v.TriggerEvent, v.Graph, v.Notes, v.PublishedBy, v.PublishedAt,
        live == v.Version);
}

/// <summary>
/// Workflow Builder: design workflows as steps and arrows, check them, and publish numbered versions. Editing changes
/// only the draft; runs use the version that was live when they started. Reading needs sign-in; changes need the
/// Shared Platform Services permission.
/// </summary>
public static class WorkflowDefinitionEndpoints
{
    private const string EntityName = "WorkflowDefinition";

    public static RouteGroupBuilder MapWorkflowDefinitionEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/workflow-engine/definitions").WithTags("Workflow Engine · Builder");
        group.MapGet("", SearchAsync).WithName("GetWorkflowDefinitions");
        group.MapGet("/options", (WorkflowEngineSettings settings) => Results.Ok(new
        {
            Modules = settings.TaskModules,
            WorkflowTypes = WorkflowTypes.All,
            DefaultWorkflowType = WorkflowTypes.Approval,
            StepTypes = WorkflowStepTypes.All,
            StepKinds = WorkflowStepKinds.All,
            StepActions = WorkflowStepActions.All,
            AssigneeTypes = WorkflowAssigneeTypes.All,
            ApprovalModes = WorkflowApprovalModes.Values,
            ApprovalOutcomes = WorkflowOutcomes.ApprovalOutcomes,
            DefaultTaskOutcomes = new[] { WorkflowOutcomes.Done },
            EndResults = WorkflowInstanceStatus.EndResults,
            ConditionOperators = WorkflowConditionOperators.All,
            EscalationActions = WorkflowEscalationActions.All,
            Priorities = new[] { "Low", "Medium", "High", "Critical" },
            Statuses = new[] { WorkflowDefinitionStatus.Draft, WorkflowDefinitionStatus.Published, WorkflowDefinitionStatus.Archived }
        })).WithName("GetWorkflowDefinitionOptions");
        group.MapPost("/validate", (WorkflowGraph? graph) => Results.Ok(WorkflowGraphValidator.Validate(Normalize(graph ?? new WorkflowGraph()))))
            .WithName("ValidateWorkflowGraph");
        group.MapPost("/test-run", (TestWorkflowRequest request) => Results.Ok(TestRun(Normalize(request.Graph ?? new WorkflowGraph()), WorkflowEngineAccess.ToData(request.Data))))
            .WithName("TestWorkflowGraph");
        group.MapGet("/{id}", GetAsync).WithName("GetWorkflowDefinition");
        group.MapGet("/{id}/versions", VersionsAsync).WithName("GetWorkflowDefinitionVersions");
        group.MapGet("/{id}/versions/{version:int}", VersionAsync).WithName("GetWorkflowDefinitionVersion");
        group.MapPost("", CreateAsync).WithName("CreateWorkflowDefinition");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateWorkflowDefinition");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteWorkflowDefinition");
        group.MapPost("/{id}/validate", ValidateAsync).WithName("ValidateWorkflowDefinition");
        group.MapPost("/{id}/publish", PublishAsync).WithName("PublishWorkflowDefinition");
        group.MapPost("/{id}/archive", ArchiveAsync).WithName("ArchiveWorkflowDefinition");
        group.MapPost("/{id}/unarchive", UnarchiveAsync).WithName("UnarchiveWorkflowDefinition");
        group.MapPost("/{id}/clone", CloneAsync).WithName("CloneWorkflowDefinition");
        return group;
    }

    /// <param name="type">Approval Workflow or Process Workflow.</param>
    private static Task<IResult> SearchAsync(
        string? module, string? status, string? type, string? search, HttpContext context, WorkflowDefinitionRepository repository,
        WorkflowInstanceRepository instances, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var runs = await instances.CountByDefinitionAsync(caller.ClientId, cancellationToken);
            return Results.Ok((await repository.SearchAsync(caller.ClientId, module, status, search, cancellationToken))
                .Where(d => string.IsNullOrWhiteSpace(type) || WorkflowTypes.Of(d.WorkflowType).Equals(type.Trim(), StringComparison.OrdinalIgnoreCase))
                .Select(d => WorkflowDefinitionSummary.From(d) with { Instances = runs.GetValueOrDefault(d.Id) }));
        });

    /// <summary>Checks a design and walks it once with sample data, without starting anything.</summary>
    public static TestWorkflowResult TestRun(WorkflowGraph graph, IReadOnlyDictionary<string, string?>? data)
    {
        var issues = WorkflowGraphValidator.Validate(graph);
        var path = new List<TestedStep>();
        if (issues.Any(i => i.Severity == WorkflowValidationIssue.Error))
        {
            return new TestWorkflowResult(false, issues, path, null);
        }

        var step = graph.StartStep;
        while (step is not null && path.Count < WorkflowGraphValidator.MaxSteps)
        {
            var outcome = step.AllowedOutcomes.FirstOrDefault();
            path.Add(new TestedStep(step.Key, step.Name, step.Type, outcome));
            if (step.Type == WorkflowStepTypes.End)
            {
                return new TestWorkflowResult(true, issues, path, step.EndResult ?? WorkflowInstanceStatus.Completed);
            }

            step = graph.Step(WorkflowRunner.PickTransition(graph, step, outcome, data ?? new Dictionary<string, string?>())?.To);
        }

        return new TestWorkflowResult(false, issues, path, null);
    }

    private static Task<IResult> GetAsync(
        string id, HttpContext context, WorkflowDefinitionRepository repository, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await repository.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } definition
                ? Results.Ok(WorkflowDefinitionResponse.From(definition))
                : Results.NotFound());

    private static Task<IResult> VersionsAsync(
        string id, HttpContext context, WorkflowDefinitionRepository repository, WorkflowVersionRepository versions, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await repository.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } definition
                ? Results.Ok((await versions.ListAsync(definition.Id, cancellationToken)).Select(v => WorkflowVersionResponse.From(v, definition.PublishedVersion)))
                : Results.NotFound());

    private static Task<IResult> VersionAsync(
        string id, int version, HttpContext context, WorkflowDefinitionRepository repository, WorkflowVersionRepository versions,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await repository.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } definition
            && await versions.GetAsync(definition.Id, version, cancellationToken) is { } found
                ? Results.Ok(WorkflowVersionResponse.From(found, definition.PublishedVersion))
                : Results.NotFound());

    private static Task<IResult> CreateAsync(
        SaveWorkflowDefinitionRequest request, HttpContext context, WorkflowDefinitionRepository repository, WorkflowNumbers numbers,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var definition = new WorkflowDefinition
            {
                Status = WorkflowDefinitionStatus.Draft, ClientId = caller.ClientId, TenantId = caller.TenantId,
                CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name, DraftUpdatedAt = now,
                Draft = request.Draft is null ? Starter(request.WorkflowType) : new WorkflowGraph()
            };
            if (await ApplyAsync(definition, request, repository, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            definition.Code ??= await numbers.DefinitionAsync(caller.ClientId, cancellationToken);
            definition = await repository.CreateAsync(definition, cancellationToken);
            await eventLogger.LogAsync(EntityName, definition.Id, $"{definition.Code} {definition.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/workflow-engine/definitions/{definition.Id}", WorkflowDefinitionResponse.From(definition));
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveWorkflowDefinitionRequest request, HttpContext context, WorkflowDefinitionRepository repository,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await OwnAsync(id, repository, caller, cancellationToken) is not { } definition)
            {
                return Results.NotFound();
            }

            if (await ApplyAsync(definition, request, repository, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            definition.UpdatedAt = DateTime.UtcNow;
            definition.UpdatedBy = caller.Actor.Name;
            if (request.Draft is not null)
            {
                definition.DraftUpdatedAt = definition.UpdatedAt;
            }

            await repository.UpdateAsync(definition.Id, definition, cancellationToken);
            await eventLogger.LogAsync(EntityName, definition.Id, $"{definition.Code} {definition.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(WorkflowDefinitionResponse.From(definition));
        }, A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, WorkflowDefinitionRepository repository, WorkflowInstanceRepository instances, WorkflowSlaRuleRepository slaRules,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await OwnAsync(id, repository, caller, cancellationToken) is not { } definition)
            {
                return Results.NotFound();
            }

            if (await instances.CountRunningAsync(definition.Id, cancellationToken) is var running and > 0)
            {
                return Results.Conflict(new { message = $"{running} run(s) of {definition.Code} are still going. Archive it instead: no new runs start, these finish." });
            }

            if (await slaRules.CodesUsingWorkflowAsync(definition.Id, cancellationToken) is { Count: > 0 } rules)
            {
                return Results.Conflict(new { message = $"SLA rule(s) {string.Join(", ", rules)} are for {definition.Code}. Delete them first." });
            }

            definition.IsDeleted = true;
            definition.UpdatedAt = DateTime.UtcNow;
            definition.UpdatedBy = caller.Actor.Name;
            await repository.UpdateAsync(definition.Id, definition, cancellationToken);
            await eventLogger.LogAsync(EntityName, definition.Id, $"{definition.Code} {definition.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    private static Task<IResult> ValidateAsync(
        string id, HttpContext context, WorkflowDefinitionRepository repository, WorkflowSlaCalendar slaCalendar, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await repository.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } definition
                ? Results.Ok(await IssuesAsync(definition, slaCalendar, cancellationToken))
                : Results.NotFound());

    /// <summary>The design's problems, including working calendars (SLA) that don't exist, are inactive or have no working hours.</summary>
    private static async Task<IReadOnlyList<WorkflowValidationIssue>> IssuesAsync(
        WorkflowDefinition definition, WorkflowSlaCalendar slaCalendar, CancellationToken cancellationToken) =>
        [.. WorkflowGraphValidator.Validate(definition.Draft), .. await slaCalendar.IssuesAsync(definition.Draft, definition.ClientId, cancellationToken)];

    private static Task<IResult> PublishAsync(
        string id, PublishWorkflowRequest? request, HttpContext context, WorkflowDefinitionRepository repository, WorkflowVersionRepository versions,
        WorkflowSlaCalendar slaCalendar, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await OwnAsync(id, repository, caller, cancellationToken) is not { } definition)
            {
                return Results.NotFound();
            }

            var issues = await IssuesAsync(definition, slaCalendar, cancellationToken);
            if (issues.Any(i => i.Severity == WorkflowValidationIssue.Error))
            {
                return Results.UnprocessableEntity(new { message = "Fix the errors before publishing.", issues });
            }

            var now = DateTime.UtcNow;
            var version = new WorkflowVersion
            {
                DefinitionId = definition.Id, Code = definition.Code, Name = definition.Name, Module = definition.Module,
                RecordType = definition.RecordType, TriggerEvent = definition.TriggerEvent, Priority = definition.Priority,
                WorkflowType = WorkflowTypes.Of(definition.WorkflowType), Version = definition.LatestVersion + 1, Graph = definition.Draft, Notes = request?.Notes?.Trim(),
                PublishedBy = caller.Actor.Name, PublishedAt = now, ClientId = definition.ClientId, TenantId = definition.TenantId,
                CreatedAt = now, CreatedBy = caller.Actor.Name, Status = "Published"
            };
            try
            {
                await versions.CreateAsync(version, cancellationToken);
            }
            catch (MongoDB.Driver.MongoWriteException exception) when (exception.WriteError.Category == MongoDB.Driver.ServerErrorCategory.DuplicateKey)
            {
                return Results.Conflict(new { message = "Someone published this workflow at the same moment; reload and try again." });
            }

            definition.LatestVersion = version.Version;
            definition.PublishedVersion = version.Version;
            definition.PublishedAt = now;
            definition.PublishedBy = caller.Actor.Name;
            definition.Status = WorkflowDefinitionStatus.Published;
            definition.UpdatedAt = now;
            definition.UpdatedBy = caller.Actor.Name;
            await repository.UpdateAsync(definition.Id, definition, cancellationToken);
            await eventLogger.LogAsync(EntityName, definition.Id, $"{definition.Code} {definition.Name} v{version.Version}", "Published", cancellationToken);
            return Results.Ok(WorkflowDefinitionResponse.From(definition));
        }, A360Actions.Edit);

    private static Task<IResult> ArchiveAsync(
        string id, HttpContext context, WorkflowDefinitionRepository repository, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        SetStatusAsync(id, WorkflowDefinitionStatus.Archived, "Archived", context, repository, currentUser, access, eventLogger, cancellationToken);

    private static Task<IResult> UnarchiveAsync(
        string id, HttpContext context, WorkflowDefinitionRepository repository, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        SetStatusAsync(id, null, "Unarchived", context, repository, currentUser, access, eventLogger, cancellationToken);

    /// <param name="status">Null: back to Published when a version exists, else Draft.</param>
    private static Task<IResult> SetStatusAsync(
        string id, string? status, string action, HttpContext context, WorkflowDefinitionRepository repository, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await OwnAsync(id, repository, caller, cancellationToken) is not { } definition)
            {
                return Results.NotFound();
            }

            definition.Status = status ?? (definition.PublishedVersion is null ? WorkflowDefinitionStatus.Draft : WorkflowDefinitionStatus.Published);
            definition.UpdatedAt = DateTime.UtcNow;
            definition.UpdatedBy = caller.Actor.Name;
            await repository.UpdateAsync(definition.Id, definition, cancellationToken);
            await eventLogger.LogAsync(EntityName, definition.Id, $"{definition.Code} {definition.Name}", action, cancellationToken);
            return Results.Ok(WorkflowDefinitionResponse.From(definition));
        }, A360Actions.Edit);

    private static Task<IResult> CloneAsync(
        string id, CloneWorkflowRequest? request, HttpContext context, WorkflowDefinitionRepository repository, WorkflowNumbers numbers,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await repository.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } source)
            {
                return Results.NotFound();
            }

            var now = DateTime.UtcNow;
            var copy = new WorkflowDefinition
            {
                Name = string.IsNullOrWhiteSpace(request?.Name) ? $"{source.Name} (copy)" : request.Name.Trim(),
                Description = source.Description, Module = source.Module, RecordType = source.RecordType, Priority = source.Priority,
                WorkflowType = WorkflowTypes.Of(source.WorkflowType),
                // A copy starts no runs on the source's event until someone sets it.
                TriggerEvent = null,
                Draft = Normalize(MongoDB.Bson.Serialization.BsonSerializer.Deserialize<WorkflowGraph>(MongoDB.Bson.BsonExtensionMethods.ToBson(source.Draft))),
                Status = WorkflowDefinitionStatus.Draft, ClientId = caller.ClientId, TenantId = caller.TenantId,
                CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name, DraftUpdatedAt = now
            };
            if (!string.IsNullOrWhiteSpace(request?.Code))
            {
                if (await repository.CodeTakenAsync(request.Code, caller.ClientId, null, cancellationToken))
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["Code"] = [$"Code {request.Code.Trim()} is already used"] });
                }

                copy.Code = request.Code.Trim();
            }
            else
            {
                copy.Code = await numbers.DefinitionAsync(caller.ClientId, cancellationToken);
            }

            copy = await repository.CreateAsync(copy, cancellationToken);
            await eventLogger.LogAsync(EntityName, copy.Id, $"{copy.Code} {copy.Name} (from {source.Code})", EventAction.Created, cancellationToken);
            return Results.Created($"/api/workflow-engine/definitions/{copy.Id}", WorkflowDefinitionResponse.From(copy));
        }, A360Actions.Create);

    /// <summary>A definition the caller may change: their client's own (a shared one, without client, only for full access).</summary>
    private static async Task<WorkflowDefinition?> OwnAsync(string id, WorkflowDefinitionRepository repository, PlatformCaller caller, CancellationToken cancellationToken) =>
        await repository.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } definition
        && (definition.ClientId == caller.ClientId || caller.Actor.FullAccess)
            ? definition
            : null;

    private static async Task<Dictionary<string, string[]>> ApplyAsync(
        WorkflowDefinition definition, SaveWorkflowDefinitionRequest request, WorkflowDefinitionRepository repository, PlatformCaller caller,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 150) errors["Name"] = ["Name is required (at most 150 characters)"];
        if (request.Description?.Length > 2000) errors["Description"] = ["Description is at most 2000 characters"];
        if (string.IsNullOrWhiteSpace(request.Module) || request.Module.Trim().Length > 100) errors["Module"] = ["Applicable Module is required (at most 100 characters)"];
        var workflowType = request.WorkflowType is null ? null : WorkflowTypes.All.FirstOrDefault(t => t.Equals(request.WorkflowType.Trim(), StringComparison.OrdinalIgnoreCase));
        if (request.WorkflowType is not null && workflowType is null) errors["WorkflowType"] = [$"Workflow Type is {string.Join(" or ", WorkflowTypes.All)}"];
        if (request.Priority is { } priority && !new[] { "Low", "Medium", "High", "Critical" }.Contains(priority.Trim(), StringComparer.OrdinalIgnoreCase))
            errors["Priority"] = ["Priority is Low, Medium, High or Critical"];
        var code = string.IsNullOrWhiteSpace(request.Code) ? null : request.Code.Trim();
        if (code is not null && (code.Length > 30 || !System.Text.RegularExpressions.Regex.IsMatch(code, "^[A-Za-z0-9][A-Za-z0-9_-]*$")))
            errors["Code"] = ["Code is at most 30 letters, digits, '-' or '_'"];
        else if (code is not null && !code.Equals(definition.Code, StringComparison.OrdinalIgnoreCase)
                 && await repository.CodeTakenAsync(code, caller.ClientId, definition.Id, cancellationToken))
            errors["Code"] = [$"Code {code} is already used"];
        if (code is not null && definition.LatestVersion > 0 && !code.Equals(definition.Code, StringComparison.OrdinalIgnoreCase))
            errors["Code"] = ["The code can't change once the workflow has been published"];
        if (request.Draft is { } draft && draft.Steps.Count > WorkflowGraphValidator.MaxSteps)
            errors["Draft"] = [$"At most {WorkflowGraphValidator.MaxSteps} steps"];
        if (errors.Count > 0)
        {
            return errors;
        }

        definition.Code = code ?? definition.Code;
        definition.Name = request.Name!.Trim();
        definition.Description = Clean(request.Description);
        definition.Module = Clean(request.Module);
        definition.WorkflowType = workflowType ?? definition.WorkflowType ?? WorkflowTypes.Approval;
        definition.RecordType = Clean(request.RecordType);
        definition.TriggerEvent = Clean(request.TriggerEvent);
        definition.Priority = request.Priority is null ? definition.Priority
            : new[] { "Low", "Medium", "High", "Critical" }.First(p => p.Equals(request.Priority.Trim(), StringComparison.OrdinalIgnoreCase));
        if (request.Draft is not null)
        {
            definition.Draft = Normalize(request.Draft);
        }

        return errors;
    }

    /// <summary>
    /// A new workflow's canvas (x is a step's centre, y its top): Start → Approval (role Approver) → End (Completed),
    /// rejection → End (Rejected); notification and integration workflows start with a step of their kind instead.
    /// </summary>
    public static WorkflowGraph Starter(string? type = null)
    {
        if (WorkflowTypes.Notification.Equals(type?.Trim(), StringComparison.OrdinalIgnoreCase)) return Line("notification", "Notify Requester");
        return WorkflowTypes.Integration.Equals(type?.Trim(), StringComparison.OrdinalIgnoreCase) ? Line("integration", "Integration") : Approval();
    }

    private static WorkflowGraph Line(string kind, string name) => new()
    {
        Steps =
        [
            new WorkflowStep { Key = "start", Name = "Start", Type = WorkflowStepTypes.Start, X = 360, Y = 10 },
            new WorkflowStep { Key = "step", Name = name, Type = WorkflowStepTypes.Automatic, Kind = kind, X = 360, Y = 100 },
            new WorkflowStep { Key = "end", Name = "End", Type = WorkflowStepTypes.End, EndResult = WorkflowInstanceStatus.Completed, X = 360, Y = 190 }
        ],
        Transitions = [new WorkflowTransition { From = "start", To = "step" }, new WorkflowTransition { From = "step", To = "end" }]
    };

    private static WorkflowGraph Approval() => new()
    {
        Steps =
        [
            new WorkflowStep { Key = "start", Name = "Start", Type = WorkflowStepTypes.Start, X = 360, Y = 10 },
            new WorkflowStep
            {
                Key = "approval", Name = "Approval", Type = WorkflowStepTypes.Approval, ApprovalMode = WorkflowApprovalModes.Any, SlaHours = 24,
                Assignees = [new WorkflowAssignee { Type = WorkflowAssigneeTypes.Role, Value = "Approver" }], X = 360, Y = 100
            },
            new WorkflowStep { Key = "approved", Name = "Approved", Type = WorkflowStepTypes.End, EndResult = WorkflowInstanceStatus.Completed, X = 360, Y = 190 },
            new WorkflowStep { Key = "rejected", Name = "Rejected", Type = WorkflowStepTypes.End, EndResult = WorkflowInstanceStatus.Rejected, X = 640, Y = 190 }
        ],
        Transitions =
        [
            new WorkflowTransition { From = "start", To = "approval" },
            new WorkflowTransition { From = "approval", To = "approved", Outcome = WorkflowOutcomes.Approved },
            new WorkflowTransition { From = "approval", To = "rejected", Outcome = WorkflowOutcomes.Rejected }
        ]
    };

    /// <summary>Trims text and spells types, modes, outcomes and operators the canonical way, so "approval" works like "Approval".</summary>
    public static WorkflowGraph Normalize(WorkflowGraph graph)
    {
        static string? Canonical(string? value, IEnumerable<string> known) =>
            value is null ? null : known.FirstOrDefault(k => k.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase)) ?? value.Trim();

        graph.Steps ??= [];
        graph.Transitions ??= [];
        foreach (var step in graph.Steps)
        {
            step.Key = step.Key?.Trim()!;
            step.Name = step.Name?.Trim()!;
            step.Type = Canonical(step.Type, WorkflowStepTypes.All)!;
            step.Description = Clean(step.Description);
            step.ApprovalMode = step.Type == WorkflowStepTypes.Approval ? Canonical(step.ApprovalMode, WorkflowApprovalModes.Values) ?? WorkflowApprovalModes.Any : null;
            step.EndResult = step.Type == WorkflowStepTypes.End ? Canonical(step.EndResult, WorkflowInstanceStatus.EndResults) ?? WorkflowInstanceStatus.Completed : null;
            step.Outcomes = step.Type == WorkflowStepTypes.Task ? (step.Outcomes ?? []).Select(o => o?.Trim() ?? "").ToList() : [];
            step.Assignees = WorkflowStepTypes.IsHuman(step.Type) || step.Type == WorkflowStepTypes.Automatic ? Assignees(step.Assignees) : [];
            step.Kind = Clean(step.Kind)?.ToLowerInvariant();
            step.Sub = Clean(step.Sub);
            step.DueIn = Clean(step.DueIn);
            step.Priority = Clean(step.Priority) is { } priority ? Canonical(priority, WorkflowTaskInstancePriorities.All) : null;
            step.Actions = WorkflowStepTypes.IsHuman(step.Type) ? (step.Actions ?? []).Select(a => Canonical(a, WorkflowStepActions.All) ?? "").Distinct().ToList() : [];
            step.ReminderHours = WorkflowStepTypes.IsHuman(step.Type) ? step.ReminderHours : null;
            step.Escalations = WorkflowStepTypes.IsHuman(step.Type)
                ? (step.Escalations ?? []).Select(e => new WorkflowEscalationLevel
                {
                    AfterHours = e.AfterHours, Action = Canonical(e.Action, WorkflowEscalationActions.All) ?? WorkflowEscalationActions.Notify, To = Assignees(e.To)
                }).ToList()
                : [];
            step.SlaCalendarCode = Clean(step.SlaCalendarCode);
            if (!WorkflowStepTypes.IsHuman(step.Type) && step.Type != WorkflowStepTypes.Timer)
            {
                step.SlaHours = null;
                step.SlaCalendarCode = null;
            }
        }

        foreach (var transition in graph.Transitions)
        {
            transition.From = transition.From?.Trim()!;
            transition.To = transition.To?.Trim()!;
            transition.Label = Clean(transition.Label);
            transition.FromSide = Clean(transition.FromSide);
            transition.ToSide = Clean(transition.ToSide);
            var from = graph.Step(transition.From);
            transition.Outcome = Clean(transition.Outcome) is { } outcome
                ? from?.AllowedOutcomes.FirstOrDefault(o => o.Equals(outcome, StringComparison.OrdinalIgnoreCase)) ?? outcome
                : null;
            if (transition.Condition is { } condition)
            {
                condition.Field = condition.Field?.Trim()!;
                condition.Operator = Canonical(condition.Operator, WorkflowConditionOperators.All) ?? WorkflowConditionOperators.Equal;
                if (string.IsNullOrWhiteSpace(condition.Field) && condition.Value is null)
                {
                    transition.Condition = null;
                }
            }
        }

        return graph;

        static List<WorkflowAssignee> Assignees(List<WorkflowAssignee>? assignees) =>
            (assignees ?? []).Select(a => new WorkflowAssignee
            {
                Type = Canonical(a.Type, WorkflowAssigneeTypes.All) ?? "",
                Value = Clean(a.Value)
            }).ToList();
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
