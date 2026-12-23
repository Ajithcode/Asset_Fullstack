namespace A360.Domain.Notifications;

/// <summary>
/// Something a module wants people told about, posted to the Notifications service (POST /api/notifications/events,
/// service token). <see cref="EventId"/> is the idempotency key: the same event sent again notifies once. Recipients are
/// the people / roles named here plus whoever the notification rules add for this event type.
/// </summary>
/// <param name="EventType">e.g. movement-custody.exception-raised; see <see cref="NotificationEventTypes"/>.</param>
/// <param name="Severity">Info, Low, Medium, High or Critical.</param>
/// <param name="Link">Front-end path to open, e.g. /movement-custody/exceptions/{id}.</param>
/// <param name="RecipientUsers">User ids or user names.</param>
public sealed record NotificationEvent(
    string EventId,
    string EventType,
    string SourceModule,
    string Title,
    string? Message,
    string Severity,
    string? AssetId,
    string? Reference,
    string? Link,
    IReadOnlyList<string>? RecipientUsers,
    IReadOnlyList<string>? RecipientRoles,
    string? ClientId,
    DateTime OccurredAt)
{
    /// <summary>When the in-app notification is removed from the inbox; none: kept.</summary>
    public DateTime? ExpiresAt { get; init; }
}

public static class NotificationEventTypes
{
    public const string ExceptionRaised = "movement-custody.exception-raised";
    public const string OwnershipChangeDecided = "movement-custody.ownership-change-decided";
    public const string CheckOutOverdue = "movement-custody.check-out-overdue";

    // Shared Platform Services › Workflow Engine
    public const string WorkflowTaskAssigned = "workflow-engine.task-assigned";
    public const string WorkflowTaskEscalated = "workflow-engine.task-escalated";
    public const string WorkflowSlaBreached = "workflow-engine.sla-breached";
    public const string WorkflowFinished = "workflow-engine.instance-finished";

    /// <summary>Something to know, not to decide: a reminder, a started request, or a workflow's own notification step.</summary>
    public const string WorkflowNotice = "workflow-engine.notice";

    // Shared Platform Services › Checklist Engine
    public const string ChecklistFailed = "checklist-engine.checklist-failed";

    // Shared Platform Services › Notification Engine
    public const string NotificationAlertEscalated = "notification-engine.alert-escalated";

    // Shared Platform Services › SLA Engine
    public const string SlaAtRisk = "sla-engine.sla-at-risk";
    public const string SlaBreached = "sla-engine.sla-breached";

    // Shared Platform Services › Issue & Exception Engine
    public const string IssueAssigned = "issue-exception-engine.record-assigned";
    public const string IssueSlaAtRisk = "issue-exception-engine.sla-at-risk";
    public const string IssueSlaBreached = "issue-exception-engine.sla-breached";

    // Shared Platform Services › Signature Engine
    public const string SignatureRequested = "signature-engine.signature-requested";
    public const string SignatureRequestCompleted = "signature-engine.request-completed";
    public const string SignatureRequestDeclined = "signature-engine.request-declined";

    // Shared Platform Services › Reporting Engine
    public const string ReportDelivered = "reporting-engine.report-delivered";
    public const string ReportDeliveryFailed = "reporting-engine.report-delivery-failed";

    // Shared Platform Services › IoT Engine
    public const string IotEventRaised = "iot-engine.event-raised";
    public const string IotDeviceOffline = "iot-engine.device-offline";

    // Shared Platform Services › Integration Engine
    public const string IntegrationErpPostingFailed = "integration-engine.erp-posting-failed";
    public const string IntegrationSyncFailed = "integration-engine.sync-failed";
    public const string IntegrationSystemDown = "integration-engine.system-down";

    public static readonly string[] All =
    [
        ExceptionRaised, OwnershipChangeDecided, CheckOutOverdue,
        WorkflowTaskAssigned, WorkflowTaskEscalated, WorkflowSlaBreached, WorkflowFinished, WorkflowNotice,
        ChecklistFailed,
        NotificationAlertEscalated,
        SlaAtRisk, SlaBreached,
        IssueAssigned, IssueSlaAtRisk, IssueSlaBreached,
        SignatureRequested, SignatureRequestCompleted, SignatureRequestDeclined,
        IotEventRaised, IotDeviceOffline,
        IntegrationErpPostingFailed, IntegrationSyncFailed, IntegrationSystemDown
    ];
}

public static class NotificationSeverities
{
    public const string Info = "Info";
    public const string Low = "Low";
    public const string Medium = "Medium";
    public const string High = "High";
    public const string Critical = "Critical";

    public static readonly string[] All = [Info, Low, Medium, High, Critical];

    /// <summary>0 (Info) to 4 (Critical); unknown counts as Info.</summary>
    public static int Rank(string? severity) => Math.Max(0, Array.FindIndex(All, s => s.Equals(severity, StringComparison.OrdinalIgnoreCase)));
}
