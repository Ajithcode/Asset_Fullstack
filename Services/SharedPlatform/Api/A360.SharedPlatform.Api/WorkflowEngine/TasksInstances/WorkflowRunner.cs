using A360.Repository.Repositories;
using A360.Repository.Transactions;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.WorkflowEngine.TasksInstances;

/// <summary>Start a workflow by its code, or by the module event its published version listens to.</summary>
/// <param name="RequestedBy">A service starting a run for a person names them here (user id or user name).</param>
/// <param name="Version">An older published version, when the settings allow it; none = the live one.</param>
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
    decimal? EstimatedCost = null,
    int? Version = null,
    string? AssetCode = null,
    string? Location = null);

public sealed record StartWorkflowResult(WorkflowInstance Instance, bool Created);

public sealed record DecideTaskResult(WorkflowTask Task, WorkflowInstance Instance);

/// <summary>
/// Runs workflows. A run moves from step to step along the arrows of the version it started on: Start and Condition
/// steps pass on at once, Automatic steps too (a notification is sent, others are noted), Approval and Task steps create
/// tasks and wait, a Timer step waits for its hours, an End step finishes the run. Every change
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
    TimeProvider? clock = null,
    WorkflowPeople? people = null,
    WorkflowDelegations? delegations = null,
    WorkflowSetupRepository? setups = null)
{
    /// <summary>Guards against a run passing through more automatic steps than any sane design has.</summary>
    private const int MaxAutomaticHops = 100;

    public const int MaxDataEntries = 100;

    private async Task<WorkflowSetup> SetupAsync(string? clientId, CancellationToken cancellationToken) =>
        setups is null ? new WorkflowSetup() : await setups.InForceAsync(clientId, cancellationToken);

    private async Task FinishedAsync(WorkflowInstance instance, CancellationToken cancellationToken)
    {
        if ((await SetupAsync(instance.ClientId, cancellationToken)).NotifyOnComplete)
        {
            await notifier.FinishedAsync(instance, cancellationToken);
        }
    }

    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    public async Task<StartWorkflowResult> StartAsync(StartWorkflowCommand command, PlatformActor actor, CancellationToken cancellationToken)
    {
        var definition = await FindDefinitionAsync(command, cancellationToken);
        if (definition.Status != WorkflowDefinitionStatus.Published || definition.PublishedVersion is not { } versionNumber)
        {
            throw PlatformException.Conflict($"Workflow {definition.Code} is {definition.Status?.ToLowerInvariant() ?? "not published"}; only published workflows can start.");
        }

        var setup = await SetupAsync(command.ClientId, cancellationToken);
        if (command.Version is { } wanted && wanted != versionNumber)
        {
            versionNumber = setup.AllowParallelVersions
                ? wanted
                : throw PlatformException.Conflict($"Version {versionNumber} of {definition.Code} is the live one; the settings don't allow starting others.");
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
                    Number = await numbers.InstanceAsync(command.ClientId, token, setup.UpdatedAt is null ? null : setup.NumberPrefix),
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
                    AssetCode = Clean(command.AssetCode),
                    Location = Clean(command.Location),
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
                if (setup.NotifyOnStart)
                {
                    await notifier.StartedAsync(instance, token);
                }

                if (instance.Status != WorkflowInstanceStatus.Running)
                {
                    await FinishedAsync(instance, token);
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

        var actingFor = await RequireAccessAsync(task, actor, clientId, cancellationToken);
        var chosen = task.Outcomes.FirstOrDefault(o => o.Equals(outcome?.Trim(), StringComparison.OrdinalIgnoreCase))
                     ?? throw PlatformException.Invalid($"Outcome must be one of {string.Join(", ", task.Outcomes)}.");
        if (task.Kind == WorkflowStepTypes.Approval && !task.AllowRequesterDecision && actor.IsRequesterOf(task.RequestedByKeys))
        {
            throw PlatformException.Forbidden("You can't decide on a request you started.");
        }

        if (task.Kind == WorkflowStepTypes.Approval)
        {
            var action = chosen == WorkflowOutcomes.Rejected ? WorkflowStepActions.Reject : WorkflowStepActions.Approve;
            if (!WorkflowStepActions.Allows(task.Actions, action)) throw PlatformException.Invalid($"This step doesn't offer {action}.");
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
                At = now, StepKey = step.Key, StepName = step.Name, By = actor.Name, Outcome = chosen,
                Action = instance.SentBack ? WorkflowHistoryActions.Resubmitted : WorkflowHistoryActions.Decided,
                Remarks = (string.IsNullOrWhiteSpace(remarks) ? chosen : $"{chosen}: {remarks.Trim()}") + (actingFor is null ? "" : $" (for {actingFor})")
            });

            if (instance.SentBack)
            {
                // The requester made the changes asked for: the step starts again with new tasks.
                instance.SentBack = false;
                instance.CurrentStepName = step.Name;
                instance.Activation++;
                await CreateTasksAsync(instance, step, now, token);
                await SaveAsync(instance, expectedRevision, actor.Name, now, token);
                return Decided(task, instance, chosen, actor, now, remarks);
            }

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
                await FinishedAsync(instance, token);
            }

            return Decided(task, instance, chosen, actor, now, remarks);
        }, cancellationToken);
    }

    private static DecideTaskResult Decided(WorkflowTask task, WorkflowInstance instance, string outcome, PlatformActor actor, DateTime now, string? remarks)
    {
        task.Status = WorkflowTaskStatus.Completed;
        task.Outcome = outcome;
        task.CompletedBy = actor.Name;
        task.CompletedAt = now;
        task.Remarks = Clean(remarks);
        return new DecideTaskResult(task, instance);
    }

    /// <summary>Refuses people the task isn't for; gives the name of the person they act for when it was delegated to them.</summary>
    private async Task<string?> RequireAccessAsync(WorkflowTask task, PlatformActor actor, string? clientId, CancellationToken cancellationToken)
    {
        if (actor.CanAct(task))
        {
            return null;
        }

        var delegated = delegations is null ? [] : await delegations.ForAsync(actor, clientId, cancellationToken);
        return delegated.FirstOrDefault(d => d.Covers(task))?.From
               ?? throw PlatformException.Forbidden($"Task {task.Number} isn't assigned to you or your roles.");
    }

    /// <summary>
    /// An approver asks the requester to change the request: the step's tasks close and the requester gets one. When they
    /// resubmit (outcome Resubmitted), the same step starts again.
    /// </summary>
    public async Task<DecideTaskResult> SendBackAsync(string taskId, string remarks, PlatformActor actor, string? clientId, CancellationToken cancellationToken)
    {
        var task = await tasks.GetVisibleAsync(taskId, clientId, cancellationToken) ?? throw PlatformException.NotFound("Task not found.");
        if (task.Status != WorkflowTaskStatus.Open)
        {
            throw PlatformException.Conflict($"Task {task.Number} is already {task.Status?.ToLowerInvariant()}.");
        }

        var actingFor = await RequireAccessAsync(task, actor, clientId, cancellationToken);
        if (task.Kind != WorkflowStepTypes.Approval || !WorkflowStepActions.Allows(task.Actions, WorkflowStepActions.SendBack))
        {
            throw PlatformException.Invalid("This step doesn't offer Send Back.");
        }

        if (!task.AllowRequesterDecision && actor.IsRequesterOf(task.RequestedByKeys))
        {
            throw PlatformException.Forbidden("You can't decide on a request you started.");
        }

        return await MongoTransactions.RunAsync(client, async token =>
        {
            var now = Now();
            var instance = await instances.GetByIdAsync(task.InstanceId, token) ?? throw PlatformException.NotFound("The task's workflow run is missing.");
            if (instance.Status != WorkflowInstanceStatus.Running || instance.Activation != task.Activation)
            {
                throw PlatformException.Conflict($"Run {instance.Number} has moved on; task {task.Number} can no longer be decided.");
            }

            if (Clean(instance.StartedBy) is null)
            {
                throw PlatformException.Conflict($"Run {instance.Number} wasn't started by a person, so there is nobody to send it back to.");
            }

            if (!await tasks.CompleteIfOpenAsync(task.Id, WorkflowOutcomes.SentBack, actor.Name, now, remarks, token))
            {
                throw PlatformException.Conflict($"Task {task.Number} was just decided by someone else.");
            }

            var expectedRevision = instance.Revision;
            await tasks.CancelOpenAsync(instance.Id, task.Activation, $"Sent back by {actor.Name}", actor.Name, now, token);
            instance.History.Add(new WorkflowHistoryEntry
            {
                At = now, StepKey = task.StepKey, StepName = task.StepName, Action = WorkflowHistoryActions.SentBack, By = actor.Name, Outcome = WorkflowOutcomes.SentBack,
                Remarks = remarks + (actingFor is null ? "" : $" (for {actingFor})")
            });
            instance.SentBack = true;
            instance.CurrentStepName = "Requester Rework";
            instance.Activation++;
            await CreateTasksAsync(instance, new WorkflowStep
            {
                Key = task.StepKey, Name = "Requester Rework", Type = WorkflowStepTypes.Task, Outcomes = [WorkflowOutcomes.Resubmitted], AllowReassignment = false,
                Assignees = [new WorkflowAssignee { Type = WorkflowAssigneeTypes.Requester }]
            }, now, token, withSla: false);
            await SaveAsync(instance, expectedRevision, actor.Name, now, token);
            return Decided(task, instance, WorkflowOutcomes.SentBack, actor, now, remarks);
        }, cancellationToken);
    }

    /// <summary>Lets runs whose Timer step is over go on; one that can't is noted by the caller's log and tried again next time.</summary>
    public async Task<(int Resumed, IReadOnlyList<string> Failed)> ResumeDueAsync(CancellationToken cancellationToken)
    {
        var resumed = 0;
        var failed = new List<string>();
        foreach (var id in await instances.DueToResumeAsync(Now(), 500, cancellationToken))
        {
            try
            {
                resumed += await MongoTransactions.RunAsync(client, async token =>
                {
                    var now = Now();
                    var instance = await instances.GetByIdAsync(id, token);
                    if (instance?.Status != WorkflowInstanceStatus.Running || instance.ResumeAt is not { } at || at > now) return 0;
                    var graph = await GraphAsync(instance, token);
                    var step = graph.Step(instance.CurrentStepKey) ?? throw PlatformException.Conflict($"Step {instance.CurrentStepKey} is missing.");
                    var expectedRevision = instance.Revision;
                    await MoveOnAsync(instance, graph, step, null, now, token);
                    await SaveAsync(instance, expectedRevision, "system", now, token);
                    if (instance.Status != WorkflowInstanceStatus.Running) await FinishedAsync(instance, token);
                    return 1;
                }, cancellationToken);
            }
            catch (PlatformException exception)
            {
                failed.Add($"{id}: {exception.Message}");
            }
        }

        return (resumed, failed);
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
            await FinishedAsync(instance, token);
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

        if (!canManage && (!task.AllowReassignment || !WorkflowStepActions.Allows(task.Actions, WorkflowStepActions.Delegate)))
        {
            throw PlatformException.Forbidden($"This step doesn't let its assignees hand it on; ask someone who manages workflows.");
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
        var setup = await SetupAsync(instance.ClientId, cancellationToken);
        instance.ResumeAt = null;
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
                case WorkflowStepTypes.Automatic:
                    var note = next.Kind == WorkflowStepKinds.Notification ? await NoticeAsync(instance, next, now, cancellationToken) : null;
                    if (setup.AuditTrail && next.Kind != WorkflowStepKinds.Join)
                    {
                        instance.History.Add(new WorkflowHistoryEntry
                        {
                            At = now, StepKey = next.Key, StepName = next.Name, Action = WorkflowHistoryActions.Routed, By = "system", Remarks = note
                        });
                    }

                    step = next;
                    outcome = null;
                    continue;

                case WorkflowStepTypes.Timer:
                    instance.ResumeAt = (await taskSla.PlanAsync(instance, next, now, cancellationToken)).DueAt ?? now;
                    instance.History.Add(new WorkflowHistoryEntry
                    {
                        At = now, StepKey = next.Key, StepName = next.Name, Action = WorkflowHistoryActions.Waiting, By = "system",
                        Remarks = $"Until {instance.ResumeAt:dd MMM yyyy HH:mm} UTC"
                    });
                    return;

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

    /// <summary>Sends a Notification step's message: to its people, or the requester when it names none.</summary>
    private async Task<string> NoticeAsync(WorkflowInstance instance, WorkflowStep step, DateTime now, CancellationToken cancellationToken)
    {
        var (users, roles) = await ResolveAllAsync(
            step.Assignees.Count > 0 ? step.Assignees : [new WorkflowAssignee { Type = WorkflowAssigneeTypes.Requester }], instance, null, cancellationToken);
        if (users.Count + roles.Count == 0) return "Nobody to notify";
        await notifier.StepNoticeAsync(instance, step, users, roles, now, cancellationToken);
        return $"Notified {string.Join(", ", users.Concat(roles.Select(r => $"role {r}")))}";
    }

    private static readonly string[] PriorityOrder = ["low", "medium", "high", "critical"];

    /// <summary>The higher of the run's and the step's priority.</summary>
    private static string? Higher(string? run, string? step) =>
        Array.IndexOf(PriorityOrder, step?.Trim().ToLowerInvariant()) > Array.IndexOf(PriorityOrder, run?.Trim().ToLowerInvariant()) ? step!.Trim() : run;

    private async Task CreateTasksAsync(
        WorkflowInstance instance, WorkflowStep step, DateTime now, CancellationToken cancellationToken, bool withSla = true)
    {
        var groups = new List<(List<string> Users, List<string> Roles)>();
        foreach (var assignee in step.Assignees)
        {
            var found = await ResolveAsync(assignee, instance, cancellationToken);
            if (found.Users.Count + found.Roles.Count > 0) groups.Add(found);
        }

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

        var sla = withSla ? await taskSla.PlanAsync(instance, step, now, cancellationToken) : TaskSlaPlan.None;
        var told = await ResolveAllAsync(sla.Recipients.Select(WorkflowSlaRuleLevel.Target).Where(a => a.Type != WorkflowAssigneeTypes.CurrentAssignee), instance, null, cancellationToken);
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
                Priority = Higher(instance.Priority, step.Priority),
                Actions = step.Actions.ToList(),
                AllowReassignment = step.AllowReassignment != false,
                RemindAt = due is not null && step.ReminderHours is > 0 && due.Value.AddHours(-step.ReminderHours.Value) > now ? due.Value.AddHours(-step.ReminderHours.Value) : null,
                AutoEscalate = sla.AutoEscalate,
                NotifyOnBreach = sla.NotifyOnBreach,
                AlertChannels = sla.Channels.ToList(),
                AlertUsers = told.Users,
                AlertRoles = told.Roles,
                RequestedBy = instance.StartedBy,
                RequestedByKeys = instance.StartedByKeys,
                AssignedAt = now,
                DueAt = due,
                CalendarCode = sla.CalendarCode,
                SlaRuleCode = sla.RuleCode,
                AtRiskAt = sla.AtRiskAt,
                SlaState = due is null ? WorkflowSlaStates.None : WorkflowSlaStates.OnTrack,
                Escalations = await EscalationsAsync(sla, instance, groups[slot], cancellationToken),
                Status = WorkflowTaskStatus.Open,
                ClientId = instance.ClientId,
                TenantId = instance.TenantId,
                CreatedAt = now,
                CreatedBy = "system",
                UpdatedAt = now
            };
            task.SetAssignees(groups[slot].Users, groups[slot].Roles);
            await tasks.CreateAsync(task, cancellationToken);
            if (step.SendNotification != false)
            {
                await notifier.TaskAssignedAsync(task, now, cancellationToken);
            }
        }
    }

    /// <summary>The planned escalation levels with their targets resolved for one task (Assignee = the task's own assignees).</summary>
    private async Task<List<WorkflowTaskEscalation>> EscalationsAsync(
        TaskSlaPlan sla, WorkflowInstance instance, (List<string> Users, List<string> Roles) assignees, CancellationToken cancellationToken)
    {
        var levels = new List<WorkflowTaskEscalation>();
        foreach (var level in sla.Escalations)
        {
            var (users, roles) = await ResolveAllAsync(level.To, instance, assignees, cancellationToken);
            levels.Add(new WorkflowTaskEscalation
            {
                Level = levels.Count + 1, Name = level.Name, AfterHours = level.AfterHours, FromAssignment = level.FromAssignment, EscalateAt = level.EscalateAt,
                Action = level.Action, Users = users, Roles = roles
            });
        }

        return levels;
    }

    /// <param name="current">Whoever has the task, for the Assignee type.</param>
    private async Task<(List<string> Users, List<string> Roles)> ResolveAllAsync(
        IEnumerable<WorkflowAssignee> assignees, WorkflowInstance instance, (List<string> Users, List<string> Roles)? current, CancellationToken cancellationToken)
    {
        var (users, roles) = (new List<string>(), new List<string>());
        foreach (var assignee in assignees)
        {
            var found = assignee.Type == WorkflowAssigneeTypes.CurrentAssignee ? current ?? ([], []) : await ResolveAsync(assignee, instance, cancellationToken);
            users.AddRange(found.Users);
            roles.AddRange(found.Roles);
        }

        return (users.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), roles.Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    private async Task<(List<string> Users, List<string> Roles)> ResolveAsync(WorkflowAssignee assignee, WorkflowInstance instance, CancellationToken cancellationToken)
    {
        if (people is not null && assignee.Type == WorkflowAssigneeTypes.Group && Clean(assignee.Value) is { } group)
        {
            return await people.MembersAsync(group, instance.ClientId, cancellationToken);
        }

        if (people is not null && assignee.Type == WorkflowAssigneeTypes.Manager)
        {
            return await people.ManagerOfAsync(instance.StartedByKeys, cancellationToken) is { } manager ? ([manager], []) : ([], []);
        }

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
