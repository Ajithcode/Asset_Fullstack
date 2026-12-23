using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.NotificationEngine.EmailSms;

/// <summary>
/// One email, SMS or in-app notification to one address / person / role, and what became of it. Queued in the outbox and sent
/// with retries; Status (BaseEntity) is Held (waiting for a batch, the daily digest or the end of quiet hours), Queued, Sent,
/// Retrying, Failed or Skipped (the channel isn't set up, is switched off, or the day's SMS limit is reached).
/// </summary>
public sealed class NotificationDelivery : BaseEntity
{
    /// <summary>Unique: what it was sent for, channel and address. The same thing is never sent twice to an address.</summary>
    [BsonElement("dedup_key")]
    public string DedupKey { get; set; } = null!;

    /// <summary>Email, Sms or InApp.</summary>
    [BsonElement("channel")]
    public string Channel { get; set; } = null!;

    /// <summary>Email address or phone number; in-app: the user or role.</summary>
    [BsonElement("to")]
    public string To { get; set; } = null!;

    /// <summary>Who it is for: a user name, or the address itself.</summary>
    [BsonElement("recipient")]
    public string? Recipient { get; set; }

    [BsonElement("subject")]
    public string? Subject { get; set; }

    [BsonElement("body")]
    public string Body { get; set; } = null!;

    /// <summary>Event (EventBased), Escalation, or Direct (sent through the API).</summary>
    [BsonElement("origin")]
    public string Origin { get; set; } = NotificationDeliveryOrigins.Direct;

    [BsonElement("event_id")]
    public string? EventId { get; set; }

    [BsonElement("event_type")]
    public string? EventType { get; set; }

    [BsonElement("source_module")]
    public string? SourceModule { get; set; }

    [BsonElement("reference")]
    public string? Reference { get; set; }

    [BsonElement("rule_id")]
    public string? RuleId { get; set; }

    [BsonElement("rule_name")]
    public string? RuleName { get; set; }

    [BsonElement("alert_id")]
    public string? AlertId { get; set; }

    [BsonElement("escalation_level")]
    public int? EscalationLevel { get; set; }

    [BsonElement("template_code")]
    public string? TemplateCode { get; set; }

    [BsonElement("attempts")]
    public int Attempts { get; set; }

    [BsonElement("last_error")]
    public string? LastError { get; set; }

    [BsonElement("queued_at")]
    public DateTime QueuedAt { get; set; }

    [BsonElement("sent_at")]
    public DateTime? SentAt { get; set; }

    [BsonElement("provider")]
    public string? Provider { get; set; }

    /// <summary>How many times it was queued again by hand.</summary>
    [BsonElement("retries")]
    public int Retries { get; set; }

    /// <summary>The rule's retry policy: wait before each retry. None: retried by the outbox.</summary>
    [BsonElement("retry_delays_minutes")]
    public List<int>? RetryDelaysMinutes { get; set; }

    /// <summary>When the next retry under the rule's retry policy is due.</summary>
    [BsonElement("next_attempt_at")]
    public DateTime? NextAttemptAt { get; set; }

    /// <summary>In-app: User or Role.</summary>
    [BsonElement("recipient_type")]
    public string? RecipientType { get; set; }

    [BsonElement("severity")]
    public string? Severity { get; set; }

    [BsonElement("asset_id")]
    public string? AssetId { get; set; }

    [BsonElement("link")]
    public string? Link { get; set; }

    /// <summary>In-app: the outbox message that takes it to the inbox (its state is this delivery's state).</summary>
    [BsonElement("outbox_id")]
    public string? OutboxId { get; set; }

    /// <summary>In-app: when it leaves the inbox.</summary>
    [BsonElement("expires_at")]
    public DateTime? ExpiresAt { get; set; }

    /// <summary>Held until then (batch, daily digest, quiet hours).</summary>
    [BsonElement("hold_until")]
    public DateTime? HoldUntil { get; set; }

    /// <summary>It went out inside this delivery's message, together with others for the same person; its state follows that one.</summary>
    [BsonElement("combined_into")]
    public string? CombinedInto { get; set; }

    /// <summary>Sender name and address / SMS sender ID from the channel settings; none: the server's.</summary>
    [BsonElement("sender_name")]
    public string? SenderName { get; set; }

    [BsonElement("sender_address")]
    public string? SenderAddress { get; set; }

    /// <summary>"DL-3F9A21BC": the log's display number.</summary>
    [BsonIgnore]
    public string Number => Id is { Length: 24 } ? "DL-" + Id[16..].ToUpperInvariant() : "DL";
}

public static class NotificationDeliveryStatus
{
    public const string Held = "Held";
    public const string Queued = "Queued";
    public const string Sent = "Sent";
    public const string Retrying = "Retrying";
    public const string Failed = "Failed";
    public const string Skipped = "Skipped";

    public static readonly string[] All = [Held, Queued, Sent, Retrying, Failed, Skipped];
}

public static class NotificationDeliveryOrigins
{
    public const string Event = "Event";
    public const string Escalation = "Escalation";
    public const string Direct = "Direct";
    public const string Schedule = "Schedule";

    /// <summary>A test someone sent to themselves; left out of the figures.</summary>
    public const string Test = "Test";
}
