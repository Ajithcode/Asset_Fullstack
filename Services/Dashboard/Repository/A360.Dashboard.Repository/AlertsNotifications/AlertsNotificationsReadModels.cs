namespace A360.Dashboard.Repository.AlertsNotifications;

// Read-only views of records the Tracking, Notifications and Shared Platform services own in the shared Asset360 database.

public sealed record RaisedIoTAlert(
    string Id, string? AlertId, DateTime RaisedAt, string? AssetId, string? AssetName, string? SiteId, string? SiteName,
    string? EventType, string? Severity, string? Status, string? Message);

/// <summary>One notification to one person, role or address.</summary>
/// <param name="Channel">Email, Sms or InApp.</param>
/// <param name="Outcome">See <see cref="NotificationOutcomes"/>.</param>
public sealed record SentNotification(DateTime At, string Channel, string Outcome, string? AssetId);

public static class NotificationOutcomes
{
    public const string Delivered = "Delivered";
    public const string Pending = "Pending";
    public const string Failed = "Failed";

    /// <summary>Never sent: the channel is off, not set up, or at its daily limit.</summary>
    public const string Skipped = "Skipped";
}
