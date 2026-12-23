using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IotEngine.EventManagement;

/// <summary>
/// Something a device's data says needs attention: raised by a rule (threshold broken, device offline) or reported by a
/// module. While open, a rule keeps one event per device and counts further occurrences on it instead of raising more.
/// Told to the rule's people, acknowledged by one of them and resolved by hand or — AutoResolve rules — when readings are
/// back to normal. Status (BaseEntity): see <see cref="IotEventStatus"/>.
/// </summary>
public sealed class IotEvent : BaseEntity
{
    [BsonElement("number")]
    public string Number { get; set; } = null!;

    /// <summary>See <see cref="IotEventKinds"/>.</summary>
    [BsonElement("kind")]
    public string Kind { get; set; } = IotEventKinds.Threshold;

    [BsonElement("severity")]
    public string Severity { get; set; } = "High";

    [BsonElement("title")]
    public string Title { get; set; } = null!;

    [BsonElement("message")]
    public string? Message { get; set; }

    [BsonElement("rule_id")]
    public string? RuleId { get; set; }

    [BsonElement("rule_code")]
    public string? RuleCode { get; set; }

    [BsonElement("rule_name")]
    public string? RuleName { get; set; }

    [BsonElement("auto_resolve")]
    public bool AutoResolve { get; set; }

    /// <summary>"{ruleId}:{deviceId}" while a rule's event is unresolved (unique), so a rule has one open event per device.</summary>
    [BsonElement("open_key")]
    [BsonIgnoreIfNull]
    public string? OpenKey { get; set; }

    [BsonElement("device_id")]
    public string? DeviceId { get; set; }

    [BsonElement("device_number")]
    public string? DeviceNumber { get; set; }

    [BsonElement("device_key")]
    public string? DeviceKey { get; set; }

    [BsonElement("device_name")]
    public string? DeviceName { get; set; }

    [BsonElement("device_type")]
    public string? DeviceType { get; set; }

    [BsonElement("asset_id")]
    public string? AssetId { get; set; }

    [BsonElement("asset_code")]
    public string? AssetCode { get; set; }

    [BsonElement("site_id")]
    public string? SiteId { get; set; }

    [BsonElement("source_module")]
    public string? SourceModule { get; set; }

    [BsonElement("record_type")]
    public string? RecordType { get; set; }

    [BsonElement("record_id")]
    public string? RecordId { get; set; }

    [BsonElement("link")]
    public string? Link { get; set; }

    [BsonElement("metric_key")]
    public string? MetricKey { get; set; }

    [BsonElement("unit")]
    public string? Unit { get; set; }

    /// <summary>The condition in words, e.g. "temperature > 80 °C".</summary>
    [BsonElement("condition")]
    public string? Condition { get; set; }

    /// <summary>The value that raised it, and the latest one that broke the threshold.</summary>
    [BsonElement("trigger_value")]
    public string? TriggerValue { get; set; }

    [BsonElement("last_value")]
    public string? LastValue { get; set; }

    [BsonElement("occurrences")]
    public int Occurrences { get; set; } = 1;

    [BsonElement("first_occurred_at")]
    public DateTime FirstOccurredAt { get; set; }

    [BsonElement("last_occurred_at")]
    public DateTime LastOccurredAt { get; set; }

    [BsonElement("raised_at")]
    public DateTime RaisedAt { get; set; }

    [BsonElement("notified_users")]
    public List<string> NotifiedUsers { get; set; } = [];

    [BsonElement("notified_roles")]
    public List<string> NotifiedRoles { get; set; } = [];

    /// <summary>"user:{name}" / "role:{name}" (lower case) of everyone told: they may acknowledge and resolve it.</summary>
    [BsonElement("recipient_keys")]
    public List<string> RecipientKeys { get; set; } = [];

    [BsonElement("acknowledged_by")]
    public string? AcknowledgedBy { get; set; }

    [BsonElement("acknowledged_at")]
    public DateTime? AcknowledgedAt { get; set; }

    [BsonElement("resolved_by")]
    public string? ResolvedBy { get; set; }

    [BsonElement("resolved_at")]
    public DateTime? ResolvedAt { get; set; }

    [BsonElement("resolution")]
    public string? Resolution { get; set; }

    [BsonElement("history")]
    public List<IotEventEntry> History { get; set; } = [];

    /// <summary>The event type (name) it was raised as.</summary>
    [BsonElement("event_type")]
    [BsonIgnoreIfNull]
    public string? EventType { get; set; }

    [BsonElement("site_name")]
    [BsonIgnoreIfNull]
    public string? SiteName { get; set; }

    [BsonElement("location")]
    [BsonIgnoreIfNull]
    public string? Location { get; set; }

    /// <summary>What its rule does with it: see <see cref="IotRuleActions"/>.</summary>
    [BsonElement("action")]
    [BsonIgnoreIfNull]
    public string? Action { get; set; }

    [BsonElement("follow_up")]
    [BsonIgnoreIfNull]
    public IotFollowUp? FollowUp { get; set; }

    /// <summary>Other devices whose breaks were counted on this event (correlation).</summary>
    [BsonElement("related_devices")]
    [BsonIgnoreIfNull]
    public List<string>? RelatedDevices { get; set; }

    [BsonElement("started_by")]
    [BsonIgnoreIfNull]
    public string? StartedBy { get; set; }

    [BsonElement("started_at")]
    [BsonIgnoreIfNull]
    public DateTime? StartedAt { get; set; }

    /// <summary>Escalation levels told so far.</summary>
    [BsonElement("escalation_level")]
    public int EscalationLevel { get; set; }

    [BsonElement("escalated_at")]
    [BsonIgnoreIfNull]
    public DateTime? EscalatedAt { get; set; }

    /// <summary>Moved out of the live list; deleted when the archive's time is up.</summary>
    [BsonElement("archived_at")]
    [BsonIgnoreIfNull]
    public DateTime? ArchivedAt { get; set; }

    [BsonElement("revision")]
    public long Revision { get; set; } = 1;
}

public sealed class IotEventEntry
{
    [BsonElement("at")]
    public DateTime At { get; set; }

    /// <summary>See <see cref="IotEventActions"/>.</summary>
    [BsonElement("action")]
    public string Action { get; set; } = null!;

    [BsonElement("by")]
    public string By { get; set; } = null!;

    [BsonElement("remarks")]
    public string? Remarks { get; set; }
}

public static class IotEventKinds
{
    public const string Threshold = "Threshold";
    public const string Offline = "Offline";

    /// <summary>Reported by a module or a person (POST /api/iot-engine/events).</summary>
    public const string Reported = "Reported";

    public static readonly string[] All = [Threshold, Offline, Reported];
}

public static class IotEventStatus
{
    public const string Open = "Open";
    public const string Acknowledged = "Acknowledged";
    public const string InProgress = "In Progress";
    public const string Escalated = "Escalated";
    public const string Resolved = "Resolved";

    public static readonly string[] All = [Open, Acknowledged, InProgress, Escalated, Resolved];
    public static readonly string[] Unresolved = [Open, Acknowledged, InProgress, Escalated];

    /// <summary>Nobody has taken it on yet.</summary>
    public static readonly string[] Waiting = [Open, Escalated];
}

public static class IotEventActions
{
    public const string Raised = "Raised";
    public const string Acknowledged = "Acknowledged";
    public const string Resolved = "Resolved";
    public const string AutoResolved = "AutoResolved";
    public const string Started = "Started";
    public const string Escalated = "Escalated";
    public const string Reopened = "Reopened";
    public const string FollowUp = "FollowUp";
}
