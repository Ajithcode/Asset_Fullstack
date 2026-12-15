using A360.Domain.Notifications;
using A360.Repository.Outbox;
using A360.Repository.Sequences;

namespace A360.SharedPlatform.Api.WorkflowEngine.Shared;

public sealed class WorkflowEngineSettings
{
    public const string SectionName = "WorkflowEngine";

    /// <summary>Who gets a task when none of a step's assignees can be resolved (e.g. an empty data field).</summary>
    public List<string> FallbackRoles { get; set; } = ["Administrator"];

    /// <summary>A rejection must say why.</summary>
    public bool RequireRejectionRemarks { get; set; } = true;

    public bool SlaWorkerEnabled { get; set; } = true;

    public int SlaScanSeconds { get; set; } = 60;

    /// <summary>A task is At Risk once this share of its SLA time has passed.</summary>
    public int AtRiskPercent { get; set; } = 80;

    public bool NotificationsEnabled { get; set; } = true;

    /// <summary>Front-end paths used in notifications; {id} is replaced.</summary>
    public string TaskLink { get; set; } = "/shared-platform/workflow-engine/tasks/{id}";

    public string InstanceLink { get; set; } = "/shared-platform/workflow-engine/instances/{id}";

    public string TaskInstanceLink { get; set; } = "/shared-platform/workflow-engine/task-instances/{id}";

    /// <summary>Currency of approval requests' estimated cost (shown on the New Approval Request form).</summary>
    public string Currency { get; set; } = "INR";

    /// <summary>Modules offered in the Create Task form (any other module name is accepted too).</summary>
    public List<string> TaskModules { get; set; } =
    [
        "Maintenance", "Movement & Custody", "WIP / Operations", "Audit & Compliance", "Contracts & Warranty", "Financial", "Procurement", "Inventory",
        "Calibration", "Shared Platform Services"
    ];
}

/// <summary>Record numbers from Administration › Numbering Sequences, falling back to WF- / WFI- / WFT- counters.</summary>
public sealed class WorkflowNumbers(INumberingService numbering)
{
    public const string Module = "Shared Platform Services";

    private static readonly NumberingDefault Definition = new("platform_workflow_definition", n => $"WF-{n:D4}");
    private static readonly NumberingDefault Instance = new("platform_workflow_instance", n => $"WFI-{n:D6}");
    private static readonly NumberingDefault Task = new("platform_workflow_task", n => $"WFT-{n:D6}");
    private static readonly NumberingDefault TaskInstance = new("platform_workflow_task_instance", n => $"WI-{n:D6}");
    private static readonly NumberingDefault SlaRule = new("platform_workflow_sla_rule", n => $"SLR-{n:D4}");
    private static readonly NumberingDefault EscalationTemplate = new("platform_workflow_escalation_template", n => $"ESC-{n:D4}");

    public Task<string> DefinitionAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Workflow Definition", Definition, clientId, cancellationToken);

    public Task<string> InstanceAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Workflow Instance", Instance, clientId, cancellationToken);

    public Task<string> TaskAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Workflow Task", Task, clientId, cancellationToken);

    /// <summary>SLA &amp; Escalation rules (SLR-0001).</summary>
    public Task<string> SlaRuleAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Workflow SLA Rule", SlaRule, clientId, cancellationToken);

    /// <summary>Escalation templates (ESC-0001).</summary>
    public Task<string> EscalationTemplateAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Workflow Escalation Template", EscalationTemplate, clientId, cancellationToken);

    /// <summary>Tasks created by hand under Tasks / Instances (WI-000001).</summary>
    public Task<string> TaskInstanceAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Workflow Task Instance", TaskInstance, clientId, cancellationToken);
}

/// <summary>
/// Tells people about workflow work through the Notifications module: queued in the outbox inside the same transaction
/// as the change (so it is sent only if the change is saved, and retried until delivered), keyed so it is sent once.
/// </summary>
public sealed class WorkflowNotifier(IOutbox outbox, WorkflowEngineSettings settings)
{
    public const string MessageType = PlatformNotifications.MessageType;
    public const string SourceModule = "Shared Platform Services";

    private string TaskLink(string id) => settings.TaskLink.Replace("{id}", id);

    private Task PublishAsync(NotificationEvent notificationEvent, CancellationToken cancellationToken) =>
        settings.NotificationsEnabled && (notificationEvent.RecipientUsers is { Count: > 0 } || notificationEvent.RecipientRoles is { Count: > 0 })
            ? outbox.EnqueueAsync(MessageType, notificationEvent.EventId, notificationEvent, cancellationToken)
            : System.Threading.Tasks.Task.CompletedTask;

    public Task TaskAssignedAsync(WorkflowTask task, DateTime at, CancellationToken cancellationToken) =>
        PublishAsync(new NotificationEvent(
            $"wf-task:{task.Id}:assigned:{at.Ticks}:{KeyOf(task.AssigneeKeys)}",
            NotificationEventTypes.WorkflowTaskAssigned,
            SourceModule,
            $"{(task.Kind == WorkflowStepTypes.Approval ? "Approval needed" : "Task")}: {task.StepName} — {task.Title ?? task.WorkflowName}",
            $"{task.WorkflowName} ({task.InstanceNumber})" + (task.DueAt is { } due ? $", due {due:dd MMM yyyy HH:mm} UTC" : ""),
            Severity(task.Priority),
            null,
            task.Number,
            TaskLink(task.Id),
            task.AssignedUsers,
            task.AssignedRoles,
            task.ClientId,
            at), cancellationToken);

    public Task SlaBreachedAsync(WorkflowTask task, DateTime at, CancellationToken cancellationToken) =>
        PublishAsync(new NotificationEvent(
            $"wf-task:{task.Id}:breached",
            NotificationEventTypes.WorkflowSlaBreached,
            SourceModule,
            $"Overdue: {task.StepName} — {task.Title ?? task.WorkflowName}",
            $"{task.Number} was due {task.DueAt:dd MMM yyyy HH:mm} UTC ({task.InstanceNumber}).",
            NotificationSeverities.High,
            null,
            task.Number,
            TaskLink(task.Id),
            task.AssignedUsers,
            task.AssignedRoles,
            task.ClientId,
            at), cancellationToken);

    private string EscalationMessage(WorkflowTask task, WorkflowTaskEscalation level, DateTime at)
    {
        var waiting = task.DueAt is { } due && at < due
            ? $"{task.Number} has waited since {task.AssignedAt:dd MMM yyyy HH:mm} UTC (due {due:dd MMM yyyy HH:mm} UTC)"
            : $"{task.Number} is overdue since {task.DueAt:dd MMM yyyy HH:mm} UTC";
        return level.Action == WorkflowEscalationActions.Reassign ? $"{waiting} and is now assigned to you." : $"{waiting} and still waits for {Describe(task)}.";
    }

    public Task EscalatedAsync(WorkflowTask task, WorkflowTaskEscalation level, DateTime at, CancellationToken cancellationToken) =>
        PublishAsync(new NotificationEvent(
            $"wf-task:{task.Id}:escalation:{level.Level}",
            NotificationEventTypes.WorkflowTaskEscalated,
            SourceModule,
            $"Escalated (level {level.Level}{(level.Name is null ? "" : $" {level.Name}")}): {task.StepName} — {task.Title ?? task.WorkflowName}",
            EscalationMessage(task, level, at),
            NotificationSeverities.High,
            null,
            task.Number,
            TaskLink(task.Id),
            level.Users,
            level.Roles,
            task.ClientId,
            at), cancellationToken);

    public Task FinishedAsync(WorkflowInstance instance, CancellationToken cancellationToken) =>
        PublishAsync(new NotificationEvent(
            $"wf-instance:{instance.Id}:{instance.Status}".ToLowerInvariant(),
            NotificationEventTypes.WorkflowFinished,
            SourceModule,
            $"{instance.Title ?? instance.WorkflowName}: {instance.Status?.ToLowerInvariant()}",
            $"{instance.WorkflowName} ({instance.Number})" + (instance.SourceNumber is { } number ? $" for {number}" : "") + $" ended at step {instance.CurrentStepName}.",
            instance.Status == WorkflowInstanceStatus.Completed ? NotificationSeverities.Info : NotificationSeverities.Medium,
            null,
            instance.SourceNumber ?? instance.Number,
            instance.Link ?? settings.InstanceLink.Replace("{id}", instance.Id),
            string.IsNullOrWhiteSpace(instance.StartedBy) ? null : [instance.StartedBy],
            null,
            instance.ClientId,
            instance.CompletedAt ?? DateTime.UtcNow), cancellationToken);

    /// <summary>A task created by hand was given to someone (on creation or reassignment).</summary>
    public Task TaskInstanceAssignedAsync(WorkflowTaskInstance task, DateTime at, CancellationToken cancellationToken) =>
        PublishAsync(new NotificationEvent(
            $"wf-task-instance:{task.Id}:assigned:{task.AssigneeKey}:{at.Ticks}",
            NotificationEventTypes.WorkflowTaskAssigned,
            SourceModule,
            $"Task: {task.TaskName} — {task.WorkflowName}",
            $"{task.Number}" + (task.RelatedCode is { } code ? $" for {code}" + (task.RelatedName is { } name ? $" ({name})" : "") : "")
            + $", due {task.SlaDueAt:dd MMM yyyy HH:mm} UTC." + (task.Description is { } description ? $" {description}" : ""),
            Severity(task.Priority),
            null,
            task.RelatedCode ?? task.Number,
            settings.TaskInstanceLink.Replace("{id}", task.Id),
            [task.Assignee],
            null,
            task.ClientId,
            at), cancellationToken);

    /// <summary>A short stable fingerprint of who a task is assigned to (a hand-over at the same instant is a new message).</summary>
    private static string KeyOf(IEnumerable<string> assigneeKeys) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("|", assigneeKeys.Order()))))[..12];

    private static string Describe(WorkflowTask task) =>
        string.Join(", ", task.AssignedUsers.Concat(task.AssignedRoles.Select(r => $"role {r}")).DefaultIfEmpty("its assignees"));

    private static string Severity(string? priority) => priority?.Trim().ToLowerInvariant() switch
    {
        "critical" => NotificationSeverities.Critical,
        "high" => NotificationSeverities.High,
        "low" => NotificationSeverities.Low,
        _ => NotificationSeverities.Medium
    };
}

/// <summary>Workflow rules about who may act on a task.</summary>
public static class WorkflowActorExtensions
{
    public static bool IsAssignee(this PlatformActor actor, WorkflowTask task) => task.AssigneeKeys.Intersect(actor.AssigneeKeys).Any();

    /// <summary>Full access (administrators, services) may act on any task.</summary>
    public static bool CanAct(this PlatformActor actor, WorkflowTask task) => actor.FullAccess || actor.IsAssignee(task);
}
