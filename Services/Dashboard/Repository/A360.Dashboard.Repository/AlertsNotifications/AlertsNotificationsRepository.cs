using MongoDB.Bson;
using MongoDB.Driver;
using static A360.Dashboard.Repository.Repositories.SharedRecords;

namespace A360.Dashboard.Repository.AlertsNotifications;

public sealed class AlertsNotificationsRepository(IMongoDatabase database) : IAlertsNotificationsRepository
{
    public const string IoTAlertCollection = "IoTAlert";
    public const string DeliveryCollection = "platform_notification_deliveries";
    public const string InboxCollection = "notifications";
    public const string OutboxCollection = "integration_outbox";

    private const string InApp = "InApp";
    private const string EmailMessageType = "notifications.email";
    private const string EmailKey = ":email:";

    /// <summary>How the engine ends the event id of what it hands to the Notifications service.</summary>
    private const string EngineEvent = ":inapp";

    private static readonly string[] ClosedStatuses = ["Resolved", "Closed", "Dismissed"];
    private static readonly FilterDefinitionBuilder<BsonDocument> F = Builders<BsonDocument>.Filter;

    public async Task<IReadOnlyList<RaisedIoTAlert>> GetIoTAlertsAsync(string? clientId, DateTime sinceUtc, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, IoTAlertCollection,
            Visible(clientId) & F.Type("raised_at", BsonType.DateTime) & (F.Gte("raised_at", sinceUtc) | F.Nin("status", ClosedStatuses)),
            ["alert_id", "raised_at", "asset_registration_id", "asset_name", "site_id", "site_name", "event_type", "severity", "rule_severity", "status", "message"], cancellationToken);
        return rows.Select(d => new RaisedIoTAlert(
            IdOf(d), Text(d, "alert_id"), Date(d, "raised_at")!.Value, Text(d, "asset_registration_id"), Text(d, "asset_name"), Text(d, "site_id"), Text(d, "site_name"),
            // The rule's own severity tells High from Medium; the alert's has three levels only.
            Text(d, "event_type"), Text(d, "rule_severity") ?? Text(d, "severity"), Text(d, "status"), Text(d, "message"))).ToList();
    }

    public async Task<IReadOnlyList<SentNotification>> GetNotificationsAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        var deliveriesTask = FindAsync(database, DeliveryCollection, Visible(clientId) & Between("queued_at", fromUtc, toUtc) & F.Ne("origin", "Test"),
            ["queued_at", "channel", "status", "asset_id"], cancellationToken);
        var inboxTask = FindAsync(database, InboxCollection, Visible(clientId) & Between("created_at", fromUtc, toUtc), ["created_at", "event_id", "asset_id"], cancellationToken);
        var emailsTask = FindAsync(database, OutboxCollection, F.Eq("type", EmailMessageType) & Between("created_at", fromUtc, toUtc), ["created_at", "status"], cancellationToken);
        await Task.WhenAll(deliveriesTask, inboxTask, emailsTask);

        var sent = deliveriesTask.Result.Select(d => new SentNotification(Date(d, "queued_at")!.Value, Text(d, "channel") ?? InApp, Text(d, "status") switch
        {
            "Sent" => NotificationOutcomes.Delivered,
            "Failed" => NotificationOutcomes.Failed,
            "Skipped" => NotificationOutcomes.Skipped,
            _ => NotificationOutcomes.Pending
        }, Text(d, "asset_id"))).ToList();

        var inbox = inboxTask.Result.Where(d => Text(d, "event_id")?.EndsWith(EngineEvent, StringComparison.Ordinal) != true).ToList();
        sent.AddRange(inbox.Select(d => new SentNotification(Date(d, "created_at")!.Value, InApp, NotificationOutcomes.Delivered, Text(d, "asset_id"))));

        // Outbox messages carry no client: an email belongs to the client whose inbox holds the same event.
        var events = inbox.Where(d => Text(d, "event_id") is not null).GroupBy(d => Text(d, "event_id")!).ToDictionary(g => g.Key, g => Text(g.First(), "asset_id"));
        foreach (var email in emailsTask.Result)
        {
            var id = IdOf(email);
            var end = id.LastIndexOf(EmailKey, StringComparison.Ordinal);
            string? asset = null;
            var known = end > 0 && events.TryGetValue(id[..end], out asset);
            if (!known && !string.IsNullOrWhiteSpace(clientId)) continue;

            sent.Add(new SentNotification(Date(email, "created_at")!.Value, "Email", Text(email, "status") switch
            {
                "Done" => NotificationOutcomes.Delivered,
                "Failed" => NotificationOutcomes.Failed,
                _ => NotificationOutcomes.Pending
            }, asset));
        }

        return sent;
    }
}
