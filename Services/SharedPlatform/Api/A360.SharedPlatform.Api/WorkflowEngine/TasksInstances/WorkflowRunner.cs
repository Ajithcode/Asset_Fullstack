using A360.Repository.Repositories;
using A360.Repository.Transactions;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.WorkflowEngine.TasksInstances;

/// <summary>Start a workflow by its code, or by the module event its published version listens to.</summary>
/// <param name="RequestedBy">A service starting a run for a person names them here (user id or user name).</param>
/// <param name="EstimatedCost">Also put in the run's data as "estimatedCost" (unless the data has it), so conditions can route on it.</param>
public sealed record StartWorkflowCommand(
    string? DefinitionCode,
    string? Module,
    string? TriggerEvent,
    string? RecordType,
    string? SourceId,
    string? SourceNumber,
    string? Title,
    string? Link,
    string? Priority,
    IReadOnlyDictionary<string, string?>? Data,
    string? RequestedBy,
    string? ClientId,
    string? TenantId,
    string? Description = null,
    DateTime? RequiredBy = null,
    decimal? EstimatedCost = null);

public sealed record StartWorkflowResult(WorkflowInstance Instance, bool Created);

public sealed record DecideTaskResult(WorkflowTask Task, WorkflowInstance Instance);

/// <summary>
/// Runs workflows. A run moves from step to step along the arrows of the version it started on: Start and Condition
/// steps pass on at once, Approval and Task steps create tasks and wait, an End step finishes the run. Every change
/// (run, tasks, notifications) is saved in one transaction, and a run is saved only if its revision is unchanged, so
/// two people deciding at the same moment can't both move it.
/// </summary>
public sealed class WorkflowRunner(
    IMongoClient client,
    WorkflowDefinitionRepository definitions,
    WorkflowVersionRepository versions,
    WorkflowInstanceRepository instances,
    WorkflowTaskRepository tasks,
    WorkflowNumbers numbers,
    WorkflowNotifier notifier,
    WorkflowTaskSla taskSla,
    WorkflowEngineSettings settings,
    TimeProvider? clock = null)
{
    /// <summary>Guards against a run passing through more automatic steps than any sane design has.</summary>
    private const int MaxAutomaticHops = 100;

    public const int MaxDataEntries = 100;

    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    public async Task<StartWorkflowResult> StartAsync(StartWorkflowCommand command, PlatformActor actor, CancellationToken cancellationToken)
    {
        var definition = await FindDefinitionAsync(command, cancellationToken);
        if (definition.Status != WorkflowDefinitionStatus.Published || definition.PublishedVersion is not { } versionNumber)
        {
            throw PlatformException.Conflict($"Workflow {definition.Code} is {definition.Status?.ToLowerInvariant() ?? "not published"}; only published workflows can start.");
        }

        var version = await versions.GetAsync(definition.Id, versionNumber, cancellationToken)
                      ?? throw PlatformException.Conflict($"Version {versionNumber} of workflow {definition.Code} is missing.");
        var sourceModule = Clean(command.Module) ?? version.Module;
        var recordType = Clean(command.RecordType) ?? version.RecordType;
        var sourceId = Clean(command.SourceId);

        if (sourceId is not null && sourceModule is not null
            && await instances.FindRunningBySourceAsync(command.ClientId, sourceModule, recordType, sourceId, cancellationToken) is { } running)
        {
            return new StartWorkflowResult(running, false);
        }

        var requester = actor.IsService ? Clean(command.RequestedBy) : actor.Name;
        var requesterKeys = actor.IsService
            ? requester is null ? [] : [requester.ToLowerInvariant()]
            : actor.Keys.ToList();

        try
        {
            var instance = await MongoTransactions.RunAsync(client, async token =>
            {
                var now = Now();
                var instance = new WorkflowInstance
                {
                    Id = MongoObjectId.Create(),
                    Number = await numbers.InstanceAsync(command.ClientId, token),
                    DefinitionId = definition.Id,
                    DefinitionCode = version.Code,
                    WorkflowName = version.Name,
                    Version = version.Version,
                    VersionId = version.Id,
                    SourceModule = sourceModule,
                    RecordType = recordType,
                    SourceId = sourceId,
                    SourceNumber = Clean(command.SourceNumber),
                    Title = Clean(command.Title) ?? version.Name,
                    Link = Clean(command.Link),
                    Priority = Clean(command.Priority) ?? version.Priority ?? "Medium",
                    Data = DataOf(command),
                    WorkflowType = WorkflowTypes.Of(version.WorkflowType ?? definition.WorkflowType),
                    Description = Clean(command.Description),
                    RequiredBy = command.RequiredBy,
                    EstimatedCost = command.EstimatedCost,
                    StartedBy = requester,
                    StartedByKeys = requesterKeys,
                    StartedAt = now,
                    Status = WorkflowInstanceStatus.Running,
                    Revision = 1,
                    ClientId = command.ClientId,
                    TenantId = command.TenantId,
                    CreatedAt = now,
                    CreatedBy = actor.Name,
                    UpdatedAt = now,
                    UpdatedBy = actor.Name
                };
                var start = version.Graph.StartStep ?? throw PlatformException.Conflict($"Workflow {version.Code} v{version.Version} has no Start step.");
                instance.History.Add(new WorkflowHistoryEntry
                {
                    At = now, StepKey = start.Key, StepName = start.Name, Action = WorkflowHistoryActions.Started, By = requester ?? actor.Name,
                    Remarks = actor.IsService ? $"Started by {actor.Name}" : null
                });

                await MoveOnAsync(instance, version.Graph, start, null, now, token);
                await instances.CreateAsync(instance, token);
                if (instance.Status != WorkflowInstanceStatus.Running)
                {
                    await notifier.FinishedAsync(instance, token);
                }

                return instance;
            }, cancellationToken);
            return new StartWorkflowResult(instance, true);
        }
        catch (MongoException exception) when (sourceId is not null && sourceModule is not null && IsDuplicateKey(exception))
        {
            // Started for the same record at the same moment by someone else: theirs is the run.
            var existing = await instances.FindRunningBySourceAsync(command.ClientId, sourceModule, recordType, sourceId, cancellationToken);
            if (existing is null)
            {
                throw;
            }

            return new StartWorkflowResult(existing, false);
        }
    }

    public const string EstimatedCostField = "estimatedCost";

    private static Dictionary<string, string?> DataOf(StartWorkflowCommand command)
    {
        var data = (command.Data ?? new Dictionary<string, string?>()).ToDictionary(p => p.Key.Trim(), p => p.Value);
        if (command.EstimatedCost is { } cost && !data.Keys.Any(k => k.Equals(EstimatedCostField, StringComparison.OrdinalIgnoreCase)))
        {
            data[EstimatedCostField] = cost.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return data;
    }

    private async Task<WorkflowDefinition> FindDefinitionAsync(StartWorkflowCommand command, CancellationToken cancellationToken)
    {
        if (Clean(command.DefinitionCode) is { } code)
        {
            return await definitions.GetByCodeAsync(code, command.ClientId, cancellationToken)
                   ?? throw PlatformException.NotFound($"There is no workflow {code}.");
        }

        if (Clean(command.Module) is { } module && Clean(command.TriggerEvent) is { } trigger)
        {
            return await definitions.FindByTriggerAsync(module, trigger, Clean(command.RecordType), command.ClientId, cancellationToken)
                   ?? throw PlatformException.NotFound($"No published workflow starts on \"{trigger}\" in {module}.");
        }

        throw PlatformException.Invalid("Give DefinitionCode, or Module and TriggerEvent.");
    }

    /// <summary>
    /// Records a person's decision on a task. On an Any step (and every Task step) it settles the step; on an All step
    /// a rejection settles it at once and an approval does so when it was the last one open. A settled step closes the
    /// step's other tasks and moves the run on.
    /// </summary>
    public async Task<DecideTaskResult> DecideAsync(
        string taskId, string? outcome, string? remarks, IReadOnlyDictionary<string, string?>? data, PlatformActor actor, string? clientId,
        CancellationToken cancellationToken)
    {
        var task = await tasks.GetVisibleAsync(taskId, clientId, cancellationToken) ?? throw PlatformException.NotFound("Task not found.");
        if (task.Status != WorkflowTaskStatus.Open)
        {
            throw PlatformException.Conflict($"Task {task.Number} is already {task.Status?.ToLowerInvariant()}.");
        }

        if (!actor.CanAct(task))
        {
            throw PlatformException.Forbidden($"Task {task.Number} isn't assigned to you or your roles.");
        }

        var chosen = task.Outcomes.FirstOrDefault(o => o.Equals(outcome?.Trim(), StringComparison.OrdinalIgnoreCase))
                     ?? throw PlatformException.Invalid($"Outcome must be one of {string.Join(", ", task.Outcomes)}.");
        if (task.Kind == WorkflowStepTypes.Approval && !task.AllowRequesterDecision && actor.IsRequesterOf(task.RequestedByKeys))
        {
            throw PlatformException.Forbidden("You can't decide on a request you started.");
        }

        if (settings.RequireRejectionRemarks && chosen == WorkflowOutcomes.Rejected && string.IsNullOrWhiteSpace(remarks))
        {
            throw PlatformException.Invalid("Say why you reject (Remarks).");
        }

        return await MongoTransactions.RunAsync(client, async token =>
        {
            var now = Now();
            var instance = await instances.GetByIdAsync(task.InstanceId, token) ?? throw PlatformException.NotFound("The task's workflow run is missing.");
            if (instance.Status != WorkflowInstanceStatus.Running || instance.Activation != task.Activation)
            {
                throw PlatformException.Conflict($"Run {instance.Number} has moved on; task {task.Number} can no longer be decided.");
            }

            if (!await tasks.CompleteIfOpenAsync(task.Id, chosen, actor.Name, now, Clean(remarks), token))
            {
                throw PlatformException.Conflict($"Task {task.Number} was just decided by someone else.");
            }

            var graph = await GraphAsync(instance, token);
            var step = graph.Step(task.StepKey) ?? throw PlatformException.Conflict($"Step {task.StepKey} is missing from {instance.DefinitionCode} v{instance.Version}.");
            var expectedRevision = instance.Revision;
            Merge(instance, data);
            instance.History.Add(new WorkflowHistoryEntry
            {
                At = now, StepKey = step.Key, StepName = step.Name, Action = WorkflowHistoryActions.Decided, By = actor.Name,
                Remarks = string.IsNullOrWhiteSpace(remarks) ? chosen : $"{chosen}: {remarks.Trim()}"
            });

            string? stepOutcome = chosen;
            if (task.Kind == WorkflowStepTypes.Approval && task.ApprovalMode == WorkflowApprovalModes.All && chosen == WorkflowOutcomes.Approved
                && (await tasks.OpenForActivationAsync(instance.Id, task.Activation, token)).Count > 0)
            {
                stepOutcome = null;  // others still have to approve
            }

            if (stepOutcome is not null)
            {
                await tasks.CancelOpenAsync(instance.Id, task.Activation, $"Step settled: {stepOutcome} by {actor.Name}", actor.Name, now, token);
                await MoveOnAsync(instance, graph, step, stepOutcome, now, token);
            }

            await SaveAsync(instance, expectedRevision, actor.Name, now, token);
            if (instance.Status != WorkflowInstanceStatus.Running)
            {
                await notifier.FinishedAsync(instance, token);
            }

            task.Status = WorkflowTaskStatus.Completed;
            task.Outcome = chosen;
            task.CompletedBy = actor.Name;
            task.CompletedAt = now;
            task.Remarks = Clean(remarks);
            return new DecideTaskResult(task, instance);
        }, cancellationToken);
    }

    /// <summary>Stops a running run and closes its open tasks.</summary>
    public async Task<WorkflowInstance> CancelAsync(string instanceId, string reason, PlatformActor actor, string? clientId, CancellationToken cancellationToken)
    {
        return await MongoTransactions.RunAsync(client, async token =>
        {
            var now = Now();
            var instance = await instances.GetVisibleAsync(instanceId, clientId, token) ?? throw PlatformException.NotFound("Workflow run not found.");
            if (instance.Status != WorkflowInstanceStatus.Running)
            {
                throw PlatformException.Conflict($"Run {instance.Number} is already {instance.Status?.ToLowerInvariant()}.");
            }

            var expectedRevision = instance.Revision;
            await tasks.CancelOpenAsync(instance.Id, null, $"Run cancelled: {reason}", actor.Name, now, token);
            instance.Status = WorkflowInstanceStatus.Cancelled;
            instance.Outcome = WorkflowInstanceStatus.Cancelled;
            instance.CompletedAt = now;
            instance.History.Add(new WorkflowHistoryEntry
            {
                At = now, StepKey = instance.CurrentStepKey, StepName = instance.CurrentStepName, Action = WorkflowHistoryActions.Cancelled,
                By = actor.Name, Remarks = reason
            });
            await SaveAsync(instance, expectedRevision, actor.Name, now, token);
            await notifier.FinishedAsync(instance, token);
            return instance;
        }, cancellationToken);
    }

    /// <summary>Hands an open task to other people / roles (delegation by an assignee, or by a workflow manager).</summary>
    public async Task<WorkflowTask> ReassignAsync(
        string taskId, IReadOnlyCollection<string> users, IReadOnlyCollection<string> roles, string reason, PlatformActor actor, bool canManage,
        string? clientId, CancellationToken cancellationToken)
    {
        var task = await tasks.GetVisibleAsync(taskId, clientId, cancellationToken) ?? throw PlatformException.NotFound("Task not found.");
        if (task.Status != WorkflowTaskStatus.Open)
        {
            throw PlatformException.Conflict($"Task {task.Number} is already {task.Status?.ToLowerInvariant()}.");
        }

        if (!canManage && !actor.CanAct(task))
        {
            throw PlatformException.Forbidden($"Task {task.Number} isn't assigned to you or your roles.");
        }

        var before = Describe(task);
        return await MongoTransactions.RunAsync(client, async token =>
        {
            var now = Now();
            task.SetAssignees(users, roles);
            if (task.AssigneeKeys.Count == 0)
            {
                throw PlatformException.Invalid("Name at least one user or role.");
            }

            task.UpdatedAt = now;
            task.UpdatedBy = actor.Name;
            if (!await tasks.ReassignIfOpenAsync(task, actor.Name, now, token))
            {
                throw PlatformException.Conflict($"Task {task.Number} was just decided or changed.");
            }

            await AddHistoryAsync(task.InstanceId, new WorkflowHistoryEntry
            {
                At = now, StepKey = task.StepKey, StepName = task.StepName, Action = WorkflowHistoryActions.Reassigned, By = actor.Name,
                Remarks = $"{task.Number}: {before} → {Describe(task)}. {reason}"
            }, token);
            await notifier.TaskAssignedAsync(task, now, token);
            return task;
        }, cancellationToken);
    }

    /// <summary>Adds a history line to a run, retrying a few times if a decision changes it meanwhile.</summary>
    public async Task AddHistoryAsync(string instanceId, WorkflowHistoryEntry entry, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var instance = await instances.GetByIdAsync(instanceId, cancellationToken);
            if (instance is null)
            {
                return;
            }

            var expected = instance.Revision;
            instance.History.Add(entry);
            instance.Revision++;
            if (await instances.ReplaceIfRevisionAsync(instance, expected, cancellationToken))
            {
                return;
            }
        }

        throw PlatformException.Conflict("The workflow run is changing right now; try again.");
    }

    public async Task<WorkflowGraph> GraphAsync(WorkflowInstance instance, CancellationToken cancellationToken) =>
        (await versions.GetByIdAsync(instance.VersionId, cancellationToken))?.Graph
        ?? throw PlatformException.Conflict($"Version {instance.Version} of workflow {instance.DefinitionCode} is missing.");

    /// <summary>
    /// Follows the arrows out of <paramref name="from"/> (for <paramref name="outcome"/> when it is a people step) through
    /// Condition steps until the run reaches a step that waits for people (tasks are created) or an End step.
    /// </summary>
    private async Task MoveOnAsync(WorkflowInstance instance, WorkflowGraph graph, WorkflowStep from, string? outcome, DateTime now, CancellationToken cancellationToken)
    {
        var step = from;
        for (var hop = 0; hop < MaxAutomaticHops; hop++)
        {
            var arrow = PickTransition(graph, step, outcome, instance.Data)
                        ?? throw PlatformException.Conflict($"No arrow leads on from step \"{step.Name}\"" + (outcome is null ? "." : $" for outcome {outcome}."));
            var next = graph.Step(arrow.To) ?? throw PlatformException.Conflict($"Arrow from \"{step.Name}\" leads to missing step {arrow.To}.");
            instance.CurrentStepKey = next.Key;
            instance.CurrentStepName = next.Name;

            switch (next.Type)
            {
                case WorkflowStepTypes.Condition:
                    instance.History.Add(new WorkflowHistoryEntry { At = now, StepKey = next.Key, StepName = next.Name, Action = WorkflowHistoryActions.Routed, By = "system" });
                    step = next;
                    outcome = null;
                    continue;

                case WorkflowStepTypes.End:
                    instance.Status = next.EndResult ?? WorkflowInstanceStatus.Completed;
                    instance.Outcome = instance.Status;
                    instance.CompletedAt = now;
                    instance.History.Add(new WorkflowHistoryEntry
                    {
                        At = now, StepKey = next.Key, StepName = next.Name, Action = WorkflowHistoryActions.Finished, By = "system", Remarks = instance.Status
                    });
                    return;

                case WorkflowStepTypes.Approval:
                case WorkflowStepTypes.Task:
                    instance.Activation++;
                    instance.History.Add(new WorkflowHistoryEntry { At = now, StepKey = next.Key, StepName = next.Name, Action = WorkflowHistoryActions.Entered, By = "system" });
                    await CreateTasksAsync(instance, next, now, cancellationToken);
                    return;

                default:
                    throw PlatformException.Conflict($"A run can't enter a {next.Type} step.");
            }
        }

        throw PlatformException.Conflict($"Run {instance.Number} passed {MaxAutomaticHops} automatic steps without stopping; check the workflow for loops.");
    }

    /// <summary>
    /// The arrow to take: those for this outcome come before those for any outcome, and conditioned arrows before
    /// plain ones; among equals the designer's order counts. The first whose condition holds wins.
    /// </summary>
    public static WorkflowTransition? PickTransition(WorkflowGraph graph, WorkflowStep step, string? outcome, IReadOnlyDictionary<string, string?> data) =>
        graph.From(step.Key)
            .Where(t => string.IsNullOrWhiteSpace(t.Outcome) || (outcome is not null && t.Outcome.Trim().Equals(outcome, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(t => string.IsNullOrWhiteSpace(t.Outcome) ? 1 : 0)
            .ThenBy(t => t.Condition is null ? 1 : 0)
            .FirstOrDefault(t => WorkflowConditionEvaluator.Matches(t.Condition, data));

    private async Task CreateTasksAsync(WorkflowInstance instance, WorkflowStep step, DateTime now, CancellationToken cancellationToken)
    {
        var groups = step.Assignees.Select(a => Resolve(a, instance)).Where(g => g.Users.Count + g.Roles.Count > 0).ToList();
        if (groups.Count == 0)
        {
            groups = [(new List<string>(), settings.FallbackRoles.ToList())];
            instance.History.Add(new WorkflowHistoryEntry
            {
                At = now, StepKey = step.Key, StepName = step.Name, Action = WorkflowHistoryActions.Reassigned, By = "system",
                Remarks = $"No assignee could be found; given to {string.Join(", ", settings.FallbackRoles)}."
            });
        }

        var everyoneMustApprove = step.Type == WorkflowStepTypes.Approval && step.ApprovalMode == WorkflowApprovalModes.All;
        if (!everyoneMustApprove)
        {
            groups = [(groups.SelectMany(g => g.Users).ToList(), groups.SelectMany(g => g.Roles).ToList())];
        }

        var sla = await taskSla.PlanAsync(instance, step, now, cancellationToken);
        if (sla.Warning is not null)
        {
            instance.History.Add(new WorkflowHistoryEntry
            {
                At = now, StepKey = step.Key, StepName = step.Name, Action = WorkflowHistoryActions.Note, By = "system", Remarks = sla.Warning
            });
        }

        for (var slot = 0; slot < groups.Count; slot++)
        {
            var due = sla.DueAt;
            var task = new WorkflowTask
            {
                Id = MongoObjectId.Create(),
                Number = await numbers.TaskAsync(instance.ClientId, cancellationToken),
                InstanceId = instance.Id,
                InstanceNumber = instance.Number,
                DefinitionCode = instance.DefinitionCode,
                WorkflowName = instance.WorkflowName,
                StepKey = step.Key,
                StepName = step.Name,
                Kind = step.Type,
                Activation = instance.Activation,
                Slot = slot,
                ApprovalMode = step.Type == WorkflowStepTypes.Approval ? step.ApprovalMode ?? WorkflowApprovalModes.Any : null,
                Outcomes = step.AllowedOutcomes.ToList(),
                AllowRequesterDecision = step.AllowRequesterDecision,
                Title = instance.Title,
                SourceModule = instance.SourceModule,
                RecordType = instance.RecordType,
                SourceId = instance.SourceId,
                SourceNumber = instance.SourceNumber,
                Link = instance.Link,
                Priority = instance.Priority,
                RequestedBy = instance.StartedBy,
                RequestedByKeys = instance.StartedByKeys,
                AssignedAt = now,
                DueAt = due,
                CalendarCode = sla.CalendarCode,
                SlaRuleCode = sla.RuleCode,
                AtRiskAt = sla.AtRiskAt,
                SlaState = due is null ? WorkflowSlaStates.None : WorkflowSlaStates.OnTrack,
                Escalations = Escalations(sla, instance, groups[slot]),
                Status = WorkflowTaskStatus.Open,
                ClientId = instance.ClientId,
                TenantId = instance.TenantId,
                CreatedAt = now,
                CreatedBy = "system",
                UpdatedAt = now
            };
            task.SetAssignees(groups[slot].Users, groups[slot].Roles);
            await tasks.CreateAsync(task, cancellationToken);
            await notifier.TaskAssignedAsync(task, now, cancellationToken);
        }
    }

    /// <summary>The planned escalation levels with their targets resolved for one task (Assignee = the task's own assignees).</summary>
    private static List<WorkflowTaskEscalation> Escalations(TaskSlaPlan sla, WorkflowInstance instance, (List<string> Users, List<string> Roles) assignees) =>
        sla.Escalations.Select((level, index) =>
        {
            var targets = level.To.Select(a => a.Type == WorkflowAssigneeTypes.CurrentAssignee ? assignees : Resolve(a, instance)).ToList();
            return new WorkflowTaskEscalation
            {
                Level = index + 1, Name = level.Name, AfterHours = level.AfterHours, FromAssignment = level.FromAssignment, EscalateAt = level.EscalateAt,
                Action = level.Action,
                Users = targets.SelectMany(t => t.Users).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                Roles = targets.SelectMany(t => t.Roles).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            };
        }).ToList();

    private static (List<string> Users, List<string> Roles) Resolve(WorkflowAssignee assignee, WorkflowInstance instance)
    {
        var value = Clean(assignee.Value);
        return assignee.Type switch
        {
            WorkflowAssigneeTypes.Role when value is not null => ([], [value]),
            WorkflowAssigneeTypes.User when value is not null => ([value], []),
            WorkflowAssigneeTypes.Requester when Clean(instance.StartedBy) is { } requester => ([requester], []),
            WorkflowAssigneeTypes.DataField when value is not null && Clean(WorkflowConditionEvaluator.Read(instance.Data, value)) is { } user => ([user], []),
            _ => ([], [])
        };
    }

    private async Task SaveAsync(WorkflowInstance instance, long expectedRevision, string by, DateTime now, CancellationToken cancellationToken)
    {
        instance.Revision = expectedRevision + 1;
        instance.UpdatedAt = now;
        instance.UpdatedBy = by;
        if (!await instances.ReplaceIfRevisionAsync(instance, expectedRevision, cancellationToken))
        {
            throw PlatformException.Conflict($"Run {instance.Number} was changed by someone else at the same time; try again.");
        }
    }

    private static void Merge(WorkflowInstance instance, IReadOnlyDictionary<string, string?>? data)
    {
        foreach (var (key, value) in data ?? new Dictionary<string, string?>())
        {
            var existing = instance.Data.Keys.FirstOrDefault(k => k.Equals(key.Trim(), StringComparison.OrdinalIgnoreCase));
            instance.Data[existing ?? key.Trim()] = value;
        }

        if (instance.Data.Count > MaxDataEntries)
        {
            throw PlatformException.Invalid($"A run can hold at most {MaxDataEntries} data values.");
        }
    }

    private static string Describe(WorkflowTask task) =>
        string.Join(", ", task.AssignedUsers.Concat(task.AssignedRoles.Select(r => $"role {r}")).DefaultIfEmpty("nobody"));

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool IsDuplicateKey(MongoException exception) =>
        exception is MongoWriteException { WriteError.Category: ServerErrorCategory.DuplicateKey }
        || (exception is MongoCommandException command && command.Code == 11000);
}
