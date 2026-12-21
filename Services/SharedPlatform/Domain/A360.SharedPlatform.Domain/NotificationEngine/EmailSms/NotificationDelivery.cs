using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.NotificationEngine.EmailSms;

/// <summary>
/// One email or SMS to one address, and what became of it. Queued in the outbox and sent with retries; Status (BaseEntity)
/// is Queued, Sent, Retrying, Failed or Skipped (the channel isn't set up, or the person has no address for it).
/// </summary>
public sealed class NotificationDelivery : BaseEntity
{
    /// <summary>Unique: what it was sent for, channel and address. The same thing is never sent twice to an address.</summary>
    [BsonElement("dedup_key")]
    public string DedupKey { get; set; } = null!;

    /// <summary>Email or Sms.</summary>
    [BsonElement("channel")]
    public string Channel { get; set; } = null!;

    /// <summary>Email address or phone number.</summary>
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
}

public static class NotificationDeliveryStatus
{
    public const string Queued = "Queued";
    public const string Sent = "Sent";
    public const string Retrying = "Retrying";
    public const string Failed = "Failed";
    public const string Skipped = "Skipped";

    public static readonly string[] All = [Queued, Sent, Retrying, Failed, Skipped];
}

public static class NotificationDeliveryOrigins
{
    public const string Event = "Event";
    public const string Escalation = "Escalation";
    public const string Direct = "Direct";
}
