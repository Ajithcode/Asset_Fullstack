using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.NotificationEngine.EventBased;

/// <summary>
/// An event a module published, and what the rules made of it. (client, EventId) is unique: publishing the same event
/// again does nothing. Status (BaseEntity) Processed or NoMatch.
/// </summary>
public sealed class NotificationEventRecord : BaseEntity
{
    [BsonElement("event_id")]
    public string EventId { get; set; } = null!;

    [BsonElement("event_type")]
    public string EventType { get; set; } = null!;

    [BsonElement("source_module")]
    public string SourceModule { get; set; } = null!;

    [BsonElement("severity")]
    public string Severity { get; set; } = "Info";

    [BsonElement("title")]
    public string Title { get; set; } = null!;

    [BsonElement("message")]
    public string? Message { get; set; }

    [BsonElement("reference")]
    public string? Reference { get; set; }

    [BsonElement("asset_id")]
    public string? AssetId { get; set; }

    [BsonElement("link")]
    public string? Link { get; set; }

    [BsonElement("data")]
    public Dictionary<string, string> Data { get; set; } = [];

    [BsonElement("recipient_users")]
    public List<string> RecipientUsers { get; set; } = [];

    [BsonElement("recipient_roles")]
    public List<string> RecipientRoles { get; set; } = [];

    [BsonElement("occurred_at")]
    public DateTime OccurredAt { get; set; }

    [BsonElement("received_at")]
    public DateTime ReceivedAt { get; set; }

    [BsonElement("matches")]
    public List<NotificationRuleMatch> Matches { get; set; } = [];
}

/// <summary>A rule that fired for the event and what it sent.</summary>
public sealed class NotificationRuleMatch
{
    [BsonElement("rule_id")]
    public string RuleId { get; set; } = null!;

    [BsonElement("rule_name")]
    public string RuleName { get; set; } = null!;

    [BsonElement("channels")]
    public List<string> Channels { get; set; } = [];

    [BsonElement("in_app_recipients")]
    public int InAppRecipients { get; set; }

    [BsonElement("emails")]
    public int Emails { get; set; }

    [BsonElement("sms")]
    public int Sms { get; set; }

    [BsonElement("alert_id")]
    public string? AlertId { get; set; }

    /// <summary>The rule matched but told nobody: it had already fired for the same record within its "suppress repeats" time.</summary>
    [BsonElement("suppressed")]
    public bool Suppressed { get; set; }
}

public static class NotificationEventStatus
{
    public const string Processed = "Processed";
    public const string NoMatch = "NoMatch";
}
