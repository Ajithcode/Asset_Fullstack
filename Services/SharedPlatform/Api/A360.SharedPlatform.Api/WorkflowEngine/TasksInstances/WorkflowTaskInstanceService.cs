using A360.Repository.Repositories;
using A360.Repository.Transactions;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.WorkflowEngine.TasksInstances;

/// <summary>The Create Task / Edit Task form. Fields marked * on the screen are required.</summary>
/// <param name="WorkflowId">The workflow picked from Workflow Builder; leave out when <paramref name="Workflow"/> is typed.</param>
/// <param name="Workflow">* Workflow name (filled from <paramref name="WorkflowId"/> when given).</param>
/// <param name="Task">* e.g. "Manager Approval".</param>
/// <param name="Priority">Low, Medium (default), High, Critical.</param>
/// <param name="RelatedCode">Related To (code), e.g. AST-000245.</param>
/// <param name="RelatedName">e.g. "Chiller – 300 TR".</param>
/// <param name="Assignee">* User id, user name or email of an active user.</param>
/// <param name="SlaDue">* When the task must be done (UTC, or with an offset).</param>
/// <param name="Status">Pending (default), In Progress, Completed, Cancelled.</param>
/// <param name="WorkOrder">Number of the work order it belongs to; on update none = unchanged.</param>
/// <param name="Revision">On update: the revision the screen shows; a newer save by someone else gives 409.</param>
public sealed record SaveWorkflowTaskInstanceRequest(
    string? WorkflowId,
    string? Workflow,
    string? Task,
    string? Module,
    string? Priority,
    string? RelatedCode,
    string? RelatedName,
    string? Assignee,
    DateTime? SlaDue,
    string? Description,
    string? Status = null,
    long? Revision = null,
    string? WorkOrder = null);

/// <param name="Assignee">* User id, user name or email of an active user.</param>
public sealed record ReassignTaskInstanceRequest(string? Assignee);

/// <summary>Validation problems, by field, as the endpoints return them (400).</summary>
public sealed class WorkflowTaskInstanceValidationException(Dictionary<string, string[]> errors) : Exception("The task isn't valid.")
{
    public Dictionary<string, string[]> Errors { get; } = errors;
}

/// <summary>
/// Tasks / Instances › tasks created by hand: create, change, delete. The assignee is told through the Notifications module
/// when the task is created or handed to someone else (in the same transaction as the save).
/// </summary>
public sealed class WorkflowTaskInstanceService(
    IMongoClient client,
    WorkflowTaskInstanceRepository tasks,
    WorkflowDefinitionRepository definitions,
    PlatformUsers users,
    WorkflowNumbers numbers,
    WorkflowNotifier notifier,
    TimeProvider? clock = null,
    WorkflowSetupRepository? setups = null)
{
    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    public async Task<WorkflowTaskInstance> CreateAsync(SaveWorkflowTaskInstanceRequest request, PlatformActor actor, string? clientId, string? tenantId,
        CancellationToken cancellationToken)
    {
        var now = Now();
        var task = new WorkflowTaskInstance { ClientId = clientId, TenantId = tenantId, CreatedAt = now, CreatedBy = actor.Name };
        await ApplyAsync(task, request, isNew: true, now, actor.Name, clientId, cancellationToken);

        var prefix = setups is null ? null : (await setups.InForceAsync(clientId, cancellationToken)).NumberPrefix;
        return await MongoTransactions.RunAsync(client, async token =>
        {
            task.Id = MongoObjectId.Create();
            task.Number = await numbers.TaskInstanceAsync(clientId, token, prefix);
            task.UpdatedAt = now;
            task.UpdatedBy = actor.Name;
            await tasks.CreateAsync(task, token);
            await notifier.TaskInstanceAssignedAsync(task, now, token);
            return task;
        }, cancellationToken);
    }

    /// <param name="canEdit">The caller has the edit permission; otherwise, as the assignee, they may change only the status and description.</param>
    public async Task<WorkflowTaskInstance> UpdateAsync(string id, SaveWorkflowTaskInstanceRequest request, PlatformActor actor, bool canEdit, string? clientId,
        CancellationToken cancellationToken)
    {
        var task = await tasks.GetVisibleAsync(id, clientId, cancellationToken) ?? throw PlatformException.NotFound("Task not found.");
        if (!canEdit && !IsAssignee(task, actor))
        {
            throw PlatformException.Forbidden($"{task.Number} isn't assigned to you.");
        }

        if (request.Revision is { } expected && expected != task.Revision)
        {
            throw PlatformException.Conflict($"{task.Number} was changed by {task.UpdatedBy} meanwhile; reload it.");
        }

        var before = (task.WorkflowId, task.WorkflowName, task.TaskName, task.Module, task.Priority, task.RelatedCode, task.RelatedName, task.AssigneeKey, task.SlaDueAt);
        var assigneeBefore = task.AssigneeKey;
        var revision = task.Revision;
        var now = Now();
        await ApplyAsync(task, request, isNew: false, now, actor.Name, clientId, cancellationToken);
        if (!canEdit)
        {
            if (before != (task.WorkflowId, task.WorkflowName, task.TaskName, task.Module, task.Priority, task.RelatedCode, task.RelatedName, task.AssigneeKey, task.SlaDueAt))
            {
                throw PlatformException.Forbidden("As the assignee you may change the status and description only.");
            }

            if (task.Status == WorkflowTaskInstanceStatus.Cancelled)
            {
                throw PlatformException.Forbidden("Only someone who manages tasks can cancel one.");
            }
        }

        await SaveAsync(task, revision, assigneeBefore, now, actor.Name, cancellationToken);
        return task;
    }

    private Task SaveAsync(WorkflowTaskInstance task, long revision, string assigneeBefore, DateTime now, string by, CancellationToken cancellationToken)
    {
        task.Revision = revision + 1;
        task.UpdatedAt = now;
        task.UpdatedBy = by;
        return MongoTransactions.RunAsync(client, async token =>
        {
            if (!await tasks.ReplaceIfRevisionAsync(task, revision, token))
            {
                throw PlatformException.Conflict($"{task.Number} was changed by someone else at the same time; reload it.");
            }

            if (task.AssigneeKey != assigneeBefore && task.IsOpen)
            {
                await notifier.TaskInstanceAssignedAsync(task, now, token);
            }
        }, cancellationToken);
    }

    /// <summary>The current stage is done; after the last but one the task is completed.</summary>
    public Task<WorkflowTaskInstance> AdvanceAsync(string id, PlatformActor actor, bool canEdit, string? clientId, CancellationToken cancellationToken) =>
        ChangeAsync(id, actor, canEdit, clientId, (task, now) =>
        {
            var stages = StagesOf(task);
            var index = StageIndexOf(task);
            if (index + 1 >= stages.Count - 1)
            {
                SetStatus(task, WorkflowTaskInstanceStatus.Completed, now, actor.Name);
                return System.Threading.Tasks.Task.CompletedTask;
            }

            if (task.Status != WorkflowTaskInstanceStatus.InProgress) SetStatus(task, WorkflowTaskInstanceStatus.InProgress, now, actor.Name);
            MoveToStage(task, index + 1, now, actor.Name);
            return System.Threading.Tasks.Task.CompletedTask;
        }, cancellationToken);

    public Task<WorkflowTaskInstance> SetStatusAsync(
        string id, string status, PlatformActor actor, bool canEdit, string? clientId, CancellationToken cancellationToken) =>
        ChangeAsync(id, actor, canEdit, clientId, (task, now) =>
        {
            SetStatus(task, status, now, actor.Name);
            return System.Threading.Tasks.Task.CompletedTask;
        }, cancellationToken);

    public Task<WorkflowTaskInstance> ReassignAsync(string id, string? assignee, PlatformActor actor, string? clientId, CancellationToken cancellationToken) =>
        ChangeAsync(id, actor, true, clientId, async (task, _) =>
        {
            var user = string.IsNullOrWhiteSpace(assignee) ? null : await users.FindAsync(assignee.Trim(), cancellationToken);
            if (user is null)
            {
                throw new WorkflowTaskInstanceValidationException(new Dictionary<string, string[]>
                {
                    ["Assignee"] = [string.IsNullOrWhiteSpace(assignee) ? "Assignee is required" : $"There is no active user {assignee.Trim()}"]
                });
            }

            SetAssignee(task, user);
        }, cancellationToken);

    private async Task<WorkflowTaskInstance> ChangeAsync(
        string id, PlatformActor actor, bool canEdit, string? clientId, Func<WorkflowTaskInstance, DateTime, Task> change, CancellationToken cancellationToken)
    {
        var task = await tasks.GetVisibleAsync(id, clientId, cancellationToken) ?? throw PlatformException.NotFound("Task not found.");
        if (!canEdit && !IsAssignee(task, actor)) throw PlatformException.Forbidden($"{task.Number} isn't assigned to you.");
        if (!task.IsOpen) throw PlatformException.Conflict($"{task.Number} is already {task.Status?.ToLowerInvariant()}.");
        var (revision, before, now) = (task.Revision, task.AssigneeKey, Now());
        await change(task, now);
        await SaveAsync(task, revision, before, now, actor.Name, cancellationToken);
        return task;
    }

    // ----- Stages -----

    public static IReadOnlyList<string> StagesOf(WorkflowTaskInstance task) => task.Stages.Count > 0 ? task.Stages : WorkflowTaskStages.For(task.TaskName);

    public static int StageIndexOf(WorkflowTaskInstance task) =>
        task.Status == WorkflowTaskInstanceStatus.Completed ? StagesOf(task).Count - 1 : Math.Clamp(task.StageIndex, 1, StagesOf(task).Count - 1);

    /// <summary>Notes every stage before <paramref name="index"/> as done; going back forgets what was done after it.</summary>
    private static void MoveToStage(WorkflowTaskInstance task, int index, DateTime now, string by)
    {
        if (task.Stages.Count == 0) task.Stages = WorkflowTaskStages.For(task.TaskName);
        if (task.StageLog.Count == 0) task.StageLog.Add(new WorkflowStageDone { Stage = task.Stages[0], At = task.CreatedAt ?? now, By = task.CreatedBy });
        task.StageLog = task.StageLog.Take(index).ToList();
        while (task.StageLog.Count < index) task.StageLog.Add(new WorkflowStageDone { Stage = task.Stages[task.StageLog.Count], At = now, By = by });
        task.StageIndex = index;
    }

    private static void SetStatus(WorkflowTaskInstance task, string status, DateTime now, string by)
    {
        var was = task.Status;
        task.Status = status;
        task.StartedAt = status == WorkflowTaskInstanceStatus.InProgress ? task.StartedAt ?? now : status == WorkflowTaskInstanceStatus.Pending ? null : task.StartedAt;
        var finished = status is WorkflowTaskInstanceStatus.Completed or WorkflowTaskInstanceStatus.Cancelled;
        task.CompletedAt = finished ? now : null;
        task.CompletedBy = finished ? by : null;
        if (status == WorkflowTaskInstanceStatus.Completed)
        {
            MoveToStage(task, StagesOf(task).Count - 1, now, by);
            task.StageLog.Add(new WorkflowStageDone { Stage = task.Stages[^1], At = now, By = by });
        }
        else if (was is null or WorkflowTaskInstanceStatus.Completed || status == WorkflowTaskInstanceStatus.Pending)
        {
            MoveToStage(task, 1, now, by); // new, or opened again
        }
    }

    private static void SetAssignee(WorkflowTaskInstance task, PlatformUser user)
    {
        task.Assignee = user.Key;
        task.AssigneeName = user.Name ?? user.Key;
        task.AssigneeKey = user.Key.ToLowerInvariant();
        task.AssigneeRole = user.Role;
    }

    public async Task<WorkflowTaskInstance> DeleteAsync(string id, PlatformActor actor, string? clientId, CancellationToken cancellationToken)
    {
        var task = await tasks.GetVisibleAsync(id, clientId, cancellationToken) ?? throw PlatformException.NotFound("Task not found.");
        var revision = task.Revision;
        task.IsDeleted = true;
        task.Revision = revision + 1;
        task.UpdatedAt = Now();
        task.UpdatedBy = actor.Name;
        if (!await tasks.ReplaceIfRevisionAsync(task, revision, cancellationToken))
        {
            throw PlatformException.Conflict($"{task.Number} was changed at the same time; reload it.");
        }

        return task;
    }

    public static bool IsAssignee(WorkflowTaskInstance task, PlatformActor actor) => actor.Keys.Contains(task.AssigneeKey, StringComparer.OrdinalIgnoreCase);

    private async Task ApplyAsync(WorkflowTaskInstance task, SaveWorkflowTaskInstanceRequest request, bool isNew, DateTime now, string by, string? clientId,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        void Add(string field, string message) => errors[field] = errors.TryGetValue(field, out var list) ? [.. list, message] : [message];

        // Workflow: picked (id) or typed (name).
        WorkflowDefinition? definition = null;
        var workflowId = Clean(request.WorkflowId);
        if (workflowId is not null)
        {
            definition = await definitions.GetVisibleAsync(workflowId, clientId, cancellationToken);
            if (definition is null) Add("WorkflowId", "There is no such workflow");
            else if (definition.Status == WorkflowDefinitionStatus.Archived && workflowId != task.WorkflowId) Add("WorkflowId", $"Workflow {definition.Code} is archived");
        }

        var workflowName = definition?.Name ?? Clean(request.Workflow);
        if (workflowName is null || workflowName.Length > 150) Add("Workflow", "Workflow is required (pick one, or type a name of at most 150 characters)");
        var taskName = Clean(request.Task);
        if (taskName is null || taskName.Length > 150) Add("Task", "Task is required (at most 150 characters)");
        var module = Clean(request.Module) ?? definition?.Module;
        if (module?.Length > 100) Add("Module", "Module is at most 100 characters");
        var priority = request.Priority is null ? WorkflowTaskInstancePriorities.Medium
            : WorkflowTaskInstancePriorities.All.FirstOrDefault(p => p.Equals(request.Priority.Trim(), StringComparison.OrdinalIgnoreCase));
        if (priority is null) Add("Priority", $"Priority is one of {string.Join(", ", WorkflowTaskInstancePriorities.All)}");
        var relatedCode = Clean(request.RelatedCode);
        if (relatedCode?.Length > 50) Add("RelatedCode", "Related To (code) is at most 50 characters");
        var relatedName = Clean(request.RelatedName);
        if (relatedName?.Length > 200) Add("RelatedName", "Related Name is at most 200 characters");
        var description = Clean(request.Description);
        if (description?.Length > 4000) Add("Description", "Description is at most 4000 characters");

        var workOrder = Clean(request.WorkOrder);
        if (workOrder?.Length > 50) Add("WorkOrder", "Work order is at most 50 characters");

        PlatformUser? assignee = null;
        var assigneeKey = Clean(request.Assignee);
        if (assigneeKey is null) Add("Assignee", "Assignee is required");
        else if (assigneeKey.Equals(task.Assignee, StringComparison.OrdinalIgnoreCase) && !isNew) { /* unchanged: kept even if the user left since */ }
        else if ((assignee = await users.FindAsync(assigneeKey, cancellationToken)) is null) Add("Assignee", $"There is no active user {assigneeKey}");

        var slaDue = request.SlaDue is { } due ? (due.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(due, DateTimeKind.Utc) : due.ToUniversalTime()) : (DateTime?)null;
        if (slaDue is null) Add("SlaDue", "SLA Due is required");
        else if ((isNew || slaDue != task.SlaDueAt) && slaDue <= now) Add("SlaDue", "SLA Due must be in the future");

        var status = request.Status is null ? task.Status ?? WorkflowTaskInstanceStatus.Pending
            : WorkflowTaskInstanceStatus.All.FirstOrDefault(s => s.Equals(request.Status.Trim(), StringComparison.OrdinalIgnoreCase));
        if (status is null) Add("Status", $"Status is one of {string.Join(", ", WorkflowTaskInstanceStatus.All)} (Overdue is shown, not set)");
        else if (isNew && status is not (WorkflowTaskInstanceStatus.Pending or WorkflowTaskInstanceStatus.InProgress)) Add("Status", "A new task is Pending or In Progress");

        if (errors.Count > 0)
        {
            throw new WorkflowTaskInstanceValidationException(errors);
        }

        task.WorkflowId = definition?.Id;
        task.WorkflowCode = definition?.Code;
        task.WorkflowName = workflowName!;
        if (task.Stages.Count > 1 && task.TaskName != taskName) task.Stages[1] = taskName!;
        task.TaskName = taskName!;
        task.WorkOrder = workOrder ?? task.WorkOrder;
        task.Module = module;
        task.Priority = priority!;
        task.RelatedCode = relatedCode;
        task.RelatedName = relatedName;
        task.Description = description;
        task.SlaDueAt = slaDue!.Value;
        if (assignee is not null)
        {
            SetAssignee(task, assignee);
        }

        if (status != task.Status)
        {
            SetStatus(task, status!, now, by);
        }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
