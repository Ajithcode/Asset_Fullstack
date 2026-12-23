using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Security;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.WorkflowEngine.Approvals;

/// <summary>The New Approval Request form. Fields marked * on the screen are required.</summary>
/// <param name="Title">* e.g. "Chiller Compressor Overhaul Approval".</param>
/// <param name="Module">* The module the request is about.</param>
/// <param name="Workflow">Code or id of a published workflow; left out: the module's published approval workflow.</param>
/// <param name="Priority">Low, Medium (default), High or Critical.</param>
/// <param name="RequiredBy">* The date the decision is needed by (today or later).</param>
/// <param name="EstimatedCost">In the currency of <see cref="WorkflowEngineSettings.Currency"/>; conditions read it as "estimatedCost".</param>
/// <param name="Description">* What is asked for and why.</param>
public sealed record NewApprovalRequest(
    string? Title, string? Module, string? Workflow, string? Priority, DateTime? RequiredBy, decimal? EstimatedCost, string? Description,
    string? AssetCode = null, string? Location = null, string? RequestType = null);

/// <summary>The requester's answer to a request that was sent back.</summary>
/// <param name="Remarks">* What was changed.</param>
/// <param name="Description">New description; none = unchanged.</param>
/// <param name="EstimatedCost">New cost; none = unchanged.</param>
public sealed record ResubmitApprovalRequest(string? Remarks, string? Description, decimal? EstimatedCost);

/// <summary>Approve or reject several requests at once (the list's check boxes): ids of the caller's open approval tasks.</summary>
public sealed record BulkDecideRequest(List<string>? TaskIds, string? Outcome, string? Remarks);

public sealed record BulkDecideResult(string TaskId, bool Done, string? Number, string? Error);

/// <summary>One row of the Approvals list.</summary>
/// <param name="Status">Pending, Sent Back, Approved, Rejected or Cancelled.</param>
/// <param name="MyTaskId">The caller's open approval task on the request (approve / reject it); null when nothing awaits them.</param>
public sealed record ApprovalRow(
    string Id, string RequestId, string DefinitionCode, string Workflow, string? Title, string? Module, string? Requester, DateTime SubmittedOn,
    string? Priority, DateTime? RequiredBy, decimal? EstimatedCost, string? Description, string Status, string? CurrentStep, DateTime? CompletedAt,
    string? MyTaskId, bool CanDecide, DateTime? DueAt, string? SlaState);

/// <summary>
/// Workflow Engine › Approvals screen: raise an approval request (it starts the chosen, or the module's, approval
/// workflow), list requests on the My / Team / All tabs, the summary cards, and approve or reject several at once.
/// Deciding one request uses /api/workflow-engine/tasks/{id}/approve | reject.
/// </summary>
public static class ApprovalRequestEndpoints
{
    private const string EntityName = "WorkflowInstance";

    public static class Statuses
    {
        public const string Pending = "Pending";
        public const string Approved = "Approved";
        public const string Rejected = "Rejected";
        public const string Cancelled = "Cancelled";

        /// <summary>Waiting for the requester's changes.</summary>
        public const string SentBack = WorkflowOutcomes.SentBack;

        public static readonly string[] All = [Pending, SentBack, Approved, Rejected, Cancelled];

        public static string Of(string? runStatus) => runStatus switch
        {
            WorkflowInstanceStatus.Completed => Approved,
            WorkflowInstanceStatus.Rejected => Rejected,
            WorkflowInstanceStatus.Cancelled => Cancelled,
            _ => Pending
        };

        public static string? RunStatus(string? status) => status?.Trim().ToLowerInvariant() switch
        {
            "pending" or "sent back" => WorkflowInstanceStatus.Running,
            "approved" => WorkflowInstanceStatus.Completed,
            "rejected" => WorkflowInstanceStatus.Rejected,
            "cancelled" => WorkflowInstanceStatus.Cancelled,
            _ => null
        };
    }

    public static class Tabs
    {
        /// <summary>Waiting for me by name.</summary>
        public const string Mine = "mine";

        /// <summary>Waiting for one of my roles.</summary>
        public const string Team = "team";

        /// <summary>Every approval request (needs the view permission).</summary>
        public const string All = "all";
    }

    public static readonly string[] Priorities = ["Low", "Medium", "High", "Critical"];

    public static RouteGroupBuilder MapApprovalRequestEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/workflow-engine/approvals").WithTags("Workflow Engine · Approvals");
        group.MapGet("/options", OptionsAsync).WithName("GetApprovalRequestOptions");
        group.MapGet("/summary", SummaryAsync).WithName("GetApprovalRequestSummary");
        group.MapGet("", SearchAsync).WithName("GetApprovalRequests");
        group.MapPost("", CreateAsync).WithName("CreateApprovalRequest");
        group.MapPost("/{id}/resubmit", ResubmitAsync).WithName("ResubmitApprovalRequest");
        group.MapPost("/decide", BulkDecideAsync).WithName("DecideApprovalRequests");
        return group;
    }

    private static Task<IResult> OptionsAsync(
        HttpContext context, WorkflowDefinitionRepository definitions, WorkflowEngineSettings settings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var workflows = (await PublishedApprovalWorkflowsAsync(definitions, caller.ClientId, null, cancellationToken))
                .Select(d => new { d.Id, d.Code, d.Name, d.Module });
            return Results.Ok(new
            {
                Modules = settings.TaskModules,
                Workflows = workflows,
                Priorities,
                DefaultPriority = "Medium",
                Statuses = Statuses.All,
                Tabs = new[] { Tabs.Mine, Tabs.Team, Tabs.All },
                settings.Currency
            });
        });

    /// <summary>The cards: pending now, approved and rejected this month (in the caller's time zone), and how many wait for the caller.</summary>
    /// <param name="utcOffsetMinutes">The browser's offset from UTC (e.g. 330 for India), for where "this month" starts.</param>
    private static Task<IResult> SummaryAsync(
        int? utcOffsetMinutes, HttpContext context, WorkflowInstanceRepository instances, WorkflowTaskRepository tasks, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var offset = TimeSpan.FromMinutes(Math.Clamp(utcOffsetMinutes ?? 0, -14 * 60, 14 * 60));
            var local = DateTime.UtcNow + offset;
            var monthStart = new DateTime(local.Year, local.Month, 1, 0, 0, 0, DateTimeKind.Utc) - offset;
            var monthEnd = monthStart.AddMonths(1);

            var everything = caller.Allows(A360Actions.View);
            var query = new WorkflowInstanceQuery(caller.ClientId, WorkflowType: WorkflowTypes.Approval);
            if (!everything)
            {
                query = query with
                {
                    StartedByKeys = caller.Actor.Keys,
                    InstanceIds = await tasks.InstanceIdsForAsync(caller.Actor.AssigneeKeys, caller.ClientId, cancellationToken)
                };
            }

            var waitingForMe = await tasks.InstanceIdsForAsync(caller.Actor.AssigneeKeys, caller.ClientId, cancellationToken,
                WorkflowTaskStatus.Open, WorkflowStepTypes.Approval);
            // This month's finished requests (at most 1,000) for the average time, and the finished tasks with a due time for the SLA.
            var finished = (await instances.SearchAsync(query with { CompletedFrom = monthStart, CompletedTo = monthEnd, Limit = 1000 }, cancellationToken))
                .Where(i => i.Status is WorkflowInstanceStatus.Completed or WorkflowInstanceStatus.Rejected).ToList();
            var sla = everything ? await tasks.CountSlaAsync(caller.ClientId, null, monthStart, monthEnd, cancellationToken) : null;
            return Results.Ok(new
            {
                AverageApprovalHours = finished.Count == 0 ? (double?)null : Math.Round(finished.Average(i => (i.CompletedAt!.Value - i.StartedAt).TotalHours), 1),
                SlaCompliantPercent = sla is not { CompletedWithSla: > 0 } ? (double?)null : Math.Round(100.0 * sla.CompletedOnTime / sla.CompletedWithSla, 1),
                Scope = everything ? Tabs.All : Tabs.Mine,
                Pending = await instances.CountAsync(query with { Status = WorkflowInstanceStatus.Running, SentBack = false }, cancellationToken),
                ApprovedThisMonth = await instances.CountAsync(
                    query with { Status = WorkflowInstanceStatus.Completed, CompletedFrom = monthStart, CompletedTo = monthEnd }, cancellationToken),
                RejectedThisMonth = await instances.CountAsync(
                    query with { Status = WorkflowInstanceStatus.Rejected, CompletedFrom = monthStart, CompletedTo = monthEnd }, cancellationToken),
                WaitingForMe = waitingForMe.Count,
                MonthStart = monthStart
            });
        });

    /// <param name="tab">mine (default): waiting for me by name; team: waiting for one of my roles; all: every request (view permission).</param>
    /// <param name="status">Pending (default), Sent Back, Approved, Rejected, Cancelled or All.</param>
    /// <param name="workflow">Workflow code.</param>
    private static Task<IResult> SearchAsync(
        string? tab, string? module, string? workflow, string? status, string? priority, string? search, int? limit, HttpContext context,
        WorkflowInstanceRepository instances, WorkflowTaskRepository tasks, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var chosenTab = string.IsNullOrWhiteSpace(tab) ? Tabs.Mine : tab.Trim().ToLowerInvariant();
            if (chosenTab is not (Tabs.Mine or Tabs.Team or Tabs.All))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Tab"] = ["Tab is mine, team or all"] });
            }

            var chosenStatus = string.IsNullOrWhiteSpace(status) ? Statuses.Pending : status.Trim();
            var allStatuses = chosenStatus.Equals("all", StringComparison.OrdinalIgnoreCase) || chosenStatus.Equals("any", StringComparison.OrdinalIgnoreCase);
            var runStatus = allStatuses ? null : Statuses.RunStatus(chosenStatus);
            if (!allStatuses && runStatus is null)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Status"] = [$"Status is {string.Join(", ", Statuses.All)} or All"] });
            }

            var query = new WorkflowInstanceQuery(caller.ClientId, runStatus, Clean(workflow), Clean(module), Search: search, Limit: limit ?? 200,
                Priority: Clean(priority), SentBack: runStatus == WorkflowInstanceStatus.Running ? chosenStatus.Equals(Statuses.SentBack, StringComparison.OrdinalIgnoreCase) : null);
            if (chosenTab == Tabs.All)
            {
                if (!caller.Allows(A360Actions.View))
                {
                    return PlatformAccess.Forbidden($"Seeing every approval request needs the view permission in {PlatformAccess.PermissionModule}.");
                }

                query = query with { WorkflowType = WorkflowTypes.Approval };
            }
            else
            {
                var keys = chosenTab == Tabs.Mine
                    ? caller.Actor.Keys.Select(WorkflowTask.UserKey).Distinct().ToList()
                    : caller.Actor.Roles.Select(WorkflowTask.RoleKey).Distinct().ToList();
                // Pending: the request waits for me now; otherwise every request I (or my roles) had to decide.
                var ids = keys.Count == 0 ? [] : await tasks.InstanceIdsForAsync(keys, caller.ClientId, cancellationToken,
                    runStatus == WorkflowInstanceStatus.Running ? WorkflowTaskStatus.Open : null, WorkflowStepTypes.Approval);
                query = query with { OnlyInstanceIds = ids };
            }

            var found = await instances.SearchAsync(query, cancellationToken);
            var mine = (await tasks.SearchAsync(new WorkflowTaskQuery(caller.ClientId, WorkflowTaskStatus.Open, WorkflowStepTypes.Approval,
                    AssigneeKeys: caller.Actor.AssigneeKeys, Limit: 1000), cancellationToken))
                .GroupBy(t => t.InstanceId)
                .ToDictionary(g => g.Key, g => g.First());
            return Results.Ok(found.Select(i => Row(i, mine.GetValueOrDefault(i.Id), caller.Actor)));
        });

    private static Task<IResult> CreateAsync(
        NewApprovalRequest request, HttpContext context, WorkflowDefinitionRepository definitions, WorkflowRunner runner, WorkflowTaskRepository tasks,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var errors = new Dictionary<string, string[]>();
            if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Trim().Length > 300) errors["Title"] = ["Title is required (at most 300 characters)"];
            if (string.IsNullOrWhiteSpace(request.Module) || request.Module.Trim().Length > 100) errors["Module"] = ["Module is required"];
            if (string.IsNullOrWhiteSpace(request.Description) || request.Description.Trim().Length > 4000)
                errors["Description"] = ["Description is required (at most 4000 characters)"];
            if (request.RequiredBy is null) errors["RequiredBy"] = ["Required By is required"];
            else if (request.RequiredBy.Value.Date < DateTime.UtcNow.Date.AddDays(-1)) errors["RequiredBy"] = ["Required By can't be in the past"];
            if (request.EstimatedCost is < 0) errors["EstimatedCost"] = ["Estimated cost can't be negative"];
            if (request.AssetCode?.Length > 100) errors["AssetCode"] = ["Asset is at most 100 characters"];
            if (request.Location?.Length > 200) errors["Location"] = ["Location is at most 200 characters"];
            if (request.RequestType?.Length > 100) errors["RequestType"] = ["Request type is at most 100 characters"];
            var priority = request.Priority is null ? "Medium" : Priorities.FirstOrDefault(p => p.Equals(request.Priority.Trim(), StringComparison.OrdinalIgnoreCase));
            if (priority is null) errors["Priority"] = [$"Priority is {string.Join(", ", Priorities)}"];
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            var module = request.Module!.Trim();
            var (definition, problem) = await WorkflowForAsync(definitions, Clean(request.Workflow), module, caller.ClientId, cancellationToken);
            if (definition is null)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Workflow"] = [problem!] });
            }

            var result = await runner.StartAsync(new StartWorkflowCommand(
                definition.Code, module, null, Clean(request.RequestType), null, null, request.Title!.Trim(), null, priority, null, null, caller.ClientId, caller.TenantId,
                request.Description!.Trim(), WorkflowInstanceEndpoints.AsUtc(request.RequiredBy), request.EstimatedCost, AssetCode: request.AssetCode, Location: request.Location), caller.Actor, cancellationToken);
            await eventLogger.LogAsync(EntityName, result.Instance.Id, $"{result.Instance.Number} {result.Instance.Title}", EventAction.Submitted, cancellationToken);
            var response = await WorkflowInstanceEndpoints.ResponseAsync(
                result.Instance, await tasks.ForInstanceAsync(result.Instance.Id, cancellationToken), runner, caller, true, cancellationToken);
            return Results.Created($"/api/workflow-engine/instances/{result.Instance.Id}", response);
        });

    private static Task<IResult> ResubmitAsync(
        string id, ResubmitApprovalRequest request, HttpContext context, WorkflowInstanceRepository instances, WorkflowTaskRepository tasks, WorkflowRunner runner,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var errors = new Dictionary<string, string[]>();
            if (string.IsNullOrWhiteSpace(request.Remarks) || request.Remarks.Length > 2000) errors["Remarks"] = ["Say what was changed (at most 2000 characters)"];
            if (request.Description is { } text && (string.IsNullOrWhiteSpace(text) || text.Length > 4000)) errors["Description"] = ["Description is 1 to 4000 characters"];
            if (request.EstimatedCost is < 0) errors["EstimatedCost"] = ["Estimated cost can't be negative"];
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            if (await instances.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } run) return Results.NotFound();
            var task = run.SentBack ? (await tasks.OpenForInstancesAsync([run.Id], cancellationToken)).FirstOrDefault() : null;
            if (task is null) return Results.Conflict(new { message = $"{run.Number} isn't waiting for changes." });
            if (!caller.Actor.CanAct(task)) return PlatformAccess.Forbidden($"Only {run.StartedBy} can resubmit {run.Number}.");

            if (request.Description is not null || request.EstimatedCost is not null)
            {
                var update = MongoDB.Driver.Builders<WorkflowInstance>.Update;
                await instances.ChangeNotesAsync(run.Id, update.Set(x => x.Description, request.Description?.Trim() ?? run.Description)
                    .Set(x => x.EstimatedCost, request.EstimatedCost ?? run.EstimatedCost), cancellationToken);
            }

            var data = request.EstimatedCost is { } cost
                ? new Dictionary<string, string?> { [WorkflowRunner.EstimatedCostField] = cost.ToString(System.Globalization.CultureInfo.InvariantCulture) }
                : null;
            var result = await runner.DecideAsync(task.Id, WorkflowOutcomes.Resubmitted, request.Remarks!.Trim(), data, caller.Actor, caller.ClientId, cancellationToken);
            await eventLogger.LogAsync(EntityName, run.Id, $"{run.Number} {run.Title} resubmitted", EventAction.Submitted, cancellationToken);
            return Results.Ok(WorkflowInstanceSummary.From(result.Instance));
        });

    private static Task<IResult> BulkDecideAsync(
        BulkDecideRequest request, HttpContext context, WorkflowRunner runner, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var ids = request.TaskIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).Distinct().ToList() ?? [];
            var errors = new Dictionary<string, string[]>();
            if (ids.Count is 0 or > 100) errors["TaskIds"] = ["Pick 1 to 100 requests"];
            var outcome = new[] { WorkflowOutcomes.Approved, WorkflowOutcomes.Rejected }
                .FirstOrDefault(o => o.Equals(request.Outcome?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (outcome is null) errors["Outcome"] = ["Outcome is Approved or Rejected"];
            if (request.Remarks?.Length > 2000) errors["Remarks"] = ["Remarks are at most 2000 characters"];
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            var results = new List<BulkDecideResult>();
            foreach (var id in ids)
            {
                try
                {
                    var decided = await runner.DecideAsync(id, outcome, Clean(request.Remarks), null, caller.Actor, caller.ClientId, cancellationToken);
                    await eventLogger.LogWithReasonAsync("WorkflowTask", decided.Task.Id, $"{decided.Task.Number} {decided.Task.StepName} ({decided.Instance.Number})",
                        outcome == WorkflowOutcomes.Approved ? EventAction.Approved : EventAction.Rejected, Clean(request.Remarks), $"Outcome: {outcome}",
                        cancellationToken: cancellationToken);
                    results.Add(new BulkDecideResult(id, true, decided.Instance.Number, null));
                }
                catch (PlatformException exception)
                {
                    results.Add(new BulkDecideResult(id, false, null, exception.Message));
                }
            }

            return Results.Ok(new { Decided = results.Count(r => r.Done), Failed = results.Count(r => !r.Done), Results = results });
        });

    /// <summary>The named workflow (it must be published and, when it has a module, be for this module), or the module's approval workflow.</summary>
    private static async Task<(WorkflowDefinition? Definition, string? Problem)> WorkflowForAsync(
        WorkflowDefinitionRepository definitions, string? workflow, string module, string? clientId, CancellationToken cancellationToken)
    {
        if (workflow is null)
        {
            var candidates = await PublishedApprovalWorkflowsAsync(definitions, clientId, module, cancellationToken);
            return candidates.Count > 0
                ? (candidates[0], null)
                : (null, $"{module} has no published approval workflow; pick a workflow or publish one in Workflow Builder.");
        }

        var definition = (MongoObjectId.IsValid(workflow) ? await definitions.GetVisibleAsync(workflow, clientId, cancellationToken) : null)
                         ?? await definitions.GetByCodeAsync(workflow, clientId, cancellationToken);
        if (definition is null)
        {
            return (null, $"There is no workflow {workflow}.");
        }

        if (definition.Status != WorkflowDefinitionStatus.Published)
        {
            return (null, $"Workflow {definition.Name} is {definition.Status?.ToLowerInvariant() ?? "not published"}; only published workflows can be used.");
        }

        return !string.IsNullOrWhiteSpace(definition.Module) && !definition.Module.Equals(module, StringComparison.OrdinalIgnoreCase)
            ? (null, $"Workflow {definition.Name} is for {definition.Module}, not {module}.")
            : (definition, null);
    }

    /// <summary>Published approval workflows (of one module when given): the client's own first, then the latest published.</summary>
    private static async Task<List<WorkflowDefinition>> PublishedApprovalWorkflowsAsync(
        WorkflowDefinitionRepository definitions, string? clientId, string? module, CancellationToken cancellationToken) =>
        (await definitions.SearchAsync(clientId, module, WorkflowDefinitionStatus.Published, null, cancellationToken))
        .Where(d => WorkflowTypes.Of(d.WorkflowType) == WorkflowTypes.Approval)
        .OrderByDescending(d => d.ClientId is not null)
        .ThenByDescending(d => d.PublishedAt)
        .ToList();

    private static ApprovalRow Row(WorkflowInstance i, WorkflowTask? myTask, PlatformActor actor)
    {
        var canDecide = myTask is not null && WorkflowTaskResponse.From(myTask, actor).CanAct;
        return new ApprovalRow(
            i.Id, i.Number, i.DefinitionCode, i.WorkflowName, i.Title, i.SourceModule, i.StartedBy, i.StartedAt, i.Priority, i.RequiredBy, i.EstimatedCost,
            i.Description, i.Status == WorkflowInstanceStatus.Running && i.SentBack ? Statuses.SentBack : Statuses.Of(i.Status), i.CurrentStepName, i.CompletedAt, canDecide ? myTask!.Id : null, canDecide, myTask?.DueAt, myTask?.SlaState);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
