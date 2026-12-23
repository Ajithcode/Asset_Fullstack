using A360.Domain.Notifications;
using A360.SharedPlatform.Api.NotificationEngine.EmailSms;
using A360.SharedPlatform.Domain.NotificationEngine.EmailSms;
using A360.Repository.Outbox;
using A360.Repository.Sequences;
using A360.SharedPlatform.Domain.NotificationEngine.Templates;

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
        "Maintenance", "Assets", "Asset Lifecycle", "Movement & Custody", "WIP / Operations", "Audit & Compliance", "Contracts & Warranty", "Financial", "Procurement", "Inventory",
        "Inspection", "Calibration", "Incident", "Vendor / AMC", "People360", "Shared Platform Services"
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

    /// <param name="prefix">Workflow Builder › Settings once saved: runs then count together with the tasks made by hand, so no number is given twice.</param>
    public Task<string> InstanceAsync(string? clientId, CancellationToken cancellationToken, string? prefix = null) =>
        numbering.NextAsync(Module, "Workflow Instance", string.IsNullOrWhiteSpace(prefix) ? Instance : Prefixed(prefix), clientId, cancellationToken);

    private static NumberingDefault Prefixed(string prefix) => TaskInstance with { Format = n => $"{prefix.Trim()}{n:D6}" };

    public Task<string> TaskAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Workflow Task", Task, clientId, cancellationToken);

    /// <summary>SLA &amp; Escalation rules (SLR-0001).</summary>
    public Task<string> SlaRuleAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Workflow SLA Rule", SlaRule, clientId, cancellationToken);

    /// <summary>Escalation templates (ESC-0001).</summary>
    public Task<string> EscalationTemplateAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Workflow Escalation Template", EscalationTemplate, clientId, cancellationToken);

    /// <summary>Tasks created by hand under Tasks / Instances (WI-000001).</summary>
    /// <param name="prefix">Workflow Builder › Settings: used when no numbering rule is set up for these tasks.</param>
    public Task<string> TaskInstanceAsync(string? clientId, CancellationToken cancellationToken, string? prefix = null) =>
        numbering.NextAsync(Module, "Workflow Task Instance", string.IsNullOrWhiteSpace(prefix) ? TaskInstance : Prefixed(prefix),
            clientId, cancellationToken);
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

    /// <summary>In-app and / or by email and SMS, as the task's SLA rule says (no channels: in-app).</summary>
    private async Task AlertAsync(WorkflowTask task, NotificationEvent alert, CancellationToken cancellationToken)
    {
        if (task.AlertChannels.Count == 0 || task.AlertChannels.Contains(NotificationChannelNames.InApp))
        {
            await PublishAsync(alert, cancellationToken);
        }

        var others = task.AlertChannels.Where(c => c != NotificationChannelNames.InApp).ToList();
        if (others.Count > 0 && settings.NotificationsEnabled && (alert.RecipientUsers is { Count: > 0 } || alert.RecipientRoles is { Count: > 0 }))
        {
            await outbox.EnqueueAsync(WorkflowAlertHandler.MessageType, alert.EventId + ":channels", new WorkflowAlertMessage(alert.EventId + ":channels", alert, others, task.TenantId), cancellationToken);
        }
    }

    /// <summary>A reminder before the task is due.</summary>
    public Task ReminderAsync(WorkflowTask task, DateTime at, CancellationToken cancellationToken) =>
        PublishAsync(new NotificationEvent(
            $"wf-task:{task.Id}:reminder", NotificationEventTypes.WorkflowNotice, SourceModule,
            $"Reminder: {task.StepName} — {task.Title ?? task.WorkflowName}",
            $"{task.Number} is due {task.DueAt:dd MMM yyyy HH:mm} UTC ({task.InstanceNumber}).",
            Severity(task.Priority), null, task.Number, TaskLink(task.Id), task.AssignedUsers, task.AssignedRoles, task.ClientId, at), cancellationToken);

    /// <summary>Tells the requester their workflow has started.</summary>
    public Task StartedAsync(WorkflowInstance instance, CancellationToken cancellationToken) =>
        PublishAsync(new NotificationEvent(
            $"wf-instance:{instance.Id}:started", NotificationEventTypes.WorkflowNotice, SourceModule,
            $"{instance.Title ?? instance.WorkflowName}: started", $"{instance.WorkflowName} ({instance.Number}) has started.",
            NotificationSeverities.Info, null, instance.SourceNumber ?? instance.Number, instance.Link ?? settings.InstanceLink.Replace("{id}", instance.Id),
            string.IsNullOrWhiteSpace(instance.StartedBy) ? null : [instance.StartedBy], null, instance.ClientId, instance.StartedAt), cancellationToken);

    /// <summary>A Notification step of the workflow.</summary>
    public Task StepNoticeAsync(
        WorkflowInstance instance, WorkflowStep step, List<string> users, List<string> roles, DateTime at, CancellationToken cancellationToken) =>
        PublishAsync(new NotificationEvent(
            $"wf-instance:{instance.Id}:notice:{step.Key}:{instance.Activation}:{at.Ticks}", NotificationEventTypes.WorkflowNotice, SourceModule,
            $"{step.Name} — {instance.Title ?? instance.WorkflowName}",
            step.Description ?? $"{instance.WorkflowName} ({instance.Number}) reached \"{step.Name}\".",
            Severity(step.Priority ?? instance.Priority), null, instance.SourceNumber ?? instance.Number,
            instance.Link ?? settings.InstanceLink.Replace("{id}", instance.Id), users, roles, instance.ClientId, at), cancellationToken);

    public Task SlaBreachedAsync(WorkflowTask task, DateTime at, CancellationToken cancellationToken) =>
        !task.NotifyOnBreach ? System.Threading.Tasks.Task.CompletedTask : AlertAsync(task, new NotificationEvent(
            $"wf-task:{task.Id}:breached",
            NotificationEventTypes.WorkflowSlaBreached,
            SourceModule,
            $"Overdue: {task.StepName} — {task.Title ?? task.WorkflowName}",
            $"{task.Number} was due {task.DueAt:dd MMM yyyy HH:mm} UTC ({task.InstanceNumber}).",
            NotificationSeverities.High,
            null,
            task.Number,
            TaskLink(task.Id),
            task.AssignedUsers.Union(task.AlertUsers, StringComparer.OrdinalIgnoreCase).ToList(),
            task.AssignedRoles.Union(task.AlertRoles, StringComparer.OrdinalIgnoreCase).ToList(),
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
        AlertAsync(task, new NotificationEvent(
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

/// <summary>An overdue or escalation message for email / SMS (outbox payload).</summary>
public sealed record WorkflowAlertMessage(string Key, NotificationEvent Alert, List<string> Channels, string? TenantId);

/// <summary>Sends it through the Notification Engine, which knows the people's addresses and the configured providers.</summary>
public sealed class WorkflowAlertHandler(IServiceScopeFactory scopes) : IOutboxHandler
{
    public const string MessageType = "workflow-engine.alert";

    public string Type => MessageType;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var item = message.PayloadAs<WorkflowAlertMessage>();
        var alert = item.Alert;
        var values = new Dictionary<string, string>
        {
            ["title"] = alert.Title, ["message"] = alert.Message ?? alert.Title, ["severity"] = alert.Severity ?? NotificationSeverities.High,
            ["sourceModule"] = WorkflowNotifier.SourceModule, ["link"] = alert.Link ?? ""
        };
        if (alert.Reference is not null) values["reference"] = alert.Reference;
        using var scope = scopes.CreateScope();
        await scope.ServiceProvider.GetRequiredService<NotificationSender>().SendAsync(new NotificationSendRequest(
            item.Key, NotificationDeliveryOrigins.Escalation, item.Channels, null, values, alert.RecipientUsers?.ToList() ?? [], alert.RecipientRoles?.ToList() ?? [], [],
            alert.EventType, WorkflowNotifier.SourceModule, alert.Severity ?? NotificationSeverities.High, alert.Reference, null, alert.Link, null, alert.ClientId,
            item.TenantId), cancellationToken);
    }
}

/// <summary>Workflow rules about who may act on a task.</summary>
public static class WorkflowActorExtensions
{
    public static bool IsAssignee(this PlatformActor actor, WorkflowTask task) => task.AssigneeKeys.Intersect(actor.AssigneeKeys).Any();

    /// <summary>Full access (administrators, services) may act on any task.</summary>
    public static bool CanAct(this PlatformActor actor, WorkflowTask task) => actor.FullAccess || actor.IsAssignee(task);
}
