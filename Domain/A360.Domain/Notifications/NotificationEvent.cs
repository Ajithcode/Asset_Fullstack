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
    DateTime OccurredAt);

public static class NotificationEventTypes
{
    public const string ExceptionRaised = "movement-custody.exception-raised";
    public const string OwnershipChangeDecided = "movement-custody.ownership-change-decided";
    public const string CheckOutOverdue = "movement-custody.check-out-overdue";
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
