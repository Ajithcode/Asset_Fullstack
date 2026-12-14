using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.NotificationEngine.Escalation;

/// <summary>
/// Who is told next while an alert stays unacknowledged: level 1 after N minutes, level 2 after M minutes (counted from
/// when the alert was raised), and so on. Status (BaseEntity) Active / Inactive.
/// </summary>
public sealed class EscalationPolicy : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("levels")]
    public List<EscalationLevel> Levels { get; set; } = [];

    /// <summary>After the last level, tell its people again every N minutes until acknowledged; none: stop.</summary>
    [BsonElement("repeat_every_minutes")]
    public int? RepeatEveryMinutes { get; set; }

    /// <summary>Most repeats of the last level.</summary>
    [BsonElement("max_repeats")]
    public int MaxRepeats { get; set; } = 3;
}

public sealed class EscalationLevel
{
    /// <summary>1, 2, 3 … in order.</summary>
    [BsonElement("level")]
    public int Level { get; set; }

    /// <summary>Minutes after the alert was raised.</summary>
    [BsonElement("after_minutes")]
    public int AfterMinutes { get; set; }

    [BsonElement("users")]
    public List<string> Users { get; set; } = [];

    [BsonElement("roles")]
    public List<string> Roles { get; set; } = [];

    [BsonElement("addresses")]
    public List<string> Addresses { get; set; } = [];

    [BsonElement("channels")]
    public List<string> Channels { get; set; } = ["InApp", "Email"];

    /// <summary>Wording; none: the rule's template with "Escalated (level N)" in front.</summary>
    [BsonElement("template_code")]
    public string? TemplateCode { get; set; }

    /// <summary>Also tell the people already told before.</summary>
    [BsonElement("notify_previous")]
    public bool NotifyPrevious { get; set; }
}

/// <summary>
/// An event that must be acknowledged: raised by a rule with an escalation policy, escalated level by level until
/// someone told about it acknowledges it, and resolved by them or by the module once the cause is fixed.
/// Status (BaseEntity) Open, Acknowledged or Resolved.
/// </summary>
public sealed class NotificationAlert : BaseEntity
{
    [BsonElement("number")]
    public string Number { get; set; } = null!;

    [BsonElement("event_record_id")]
    public string EventRecordId { get; set; } = null!;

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

    [BsonElement("rule_id")]
    public string RuleId { get; set; } = null!;

    [BsonElement("rule_name")]
    public string RuleName { get; set; } = null!;

    [BsonElement("template_code")]
    public string? TemplateCode { get; set; }

    [BsonElement("policy_code")]
    public string PolicyCode { get; set; } = null!;

    /// <summary>The policy's levels as they were when the alert was raised.</summary>
    [BsonElement("levels")]
    public List<EscalationLevel> Levels { get; set; } = [];

    [BsonElement("repeat_every_minutes")]
    public int? RepeatEveryMinutes { get; set; }

    [BsonElement("max_repeats")]
    public int MaxRepeats { get; set; }

    [BsonElement("repeats")]
    public int Repeats { get; set; }

    [BsonElement("raised_at")]
    public DateTime RaisedAt { get; set; }

    /// <summary>The last level applied (0: only the rule's people told so far).</summary>
    [BsonElement("level")]
    public int Level { get; set; }

    /// <summary>When the next level (or repeat) is due; none when nothing is left to do.</summary>
    [BsonElement("next_escalation_at")]
    public DateTime? NextEscalationAt { get; set; }

    /// <summary>"user:{name}" / "role:{name}" (lower case) of everyone told: they may acknowledge it.</summary>
    [BsonElement("recipient_keys")]
    public List<string> RecipientKeys { get; set; } = [];

    /// <summary>The users / roles / addresses told so far, as named.</summary>
    [BsonElement("notified_users")]
    public List<string> NotifiedUsers { get; set; } = [];

    [BsonElement("notified_roles")]
    public List<string> NotifiedRoles { get; set; } = [];

    [BsonElement("notified_addresses")]
    public List<string> NotifiedAddresses { get; set; } = [];

    [BsonElement("history")]
    public List<NotificationAlertEntry> History { get; set; } = [];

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

    [BsonElement("revision")]
    public long Revision { get; set; } = 1;
}

public sealed class NotificationAlertEntry
{
    [BsonElement("at")]
    public DateTime At { get; set; }

    /// <summary>Raised, Escalated, Repeated, Acknowledged, Resolved.</summary>
    [BsonElement("action")]
    public string Action { get; set; } = null!;

    [BsonElement("level")]
    public int? Level { get; set; }

    [BsonElement("by")]
    public string By { get; set; } = null!;

    [BsonElement("remarks")]
    public string? Remarks { get; set; }
}

public static class NotificationAlertStatus
{
    public const string Open = "Open";
    public const string Acknowledged = "Acknowledged";
    public const string Resolved = "Resolved";

    public static readonly string[] All = [Open, Acknowledged, Resolved];
}

public static class NotificationAlertActions
{
    public const string Raised = "Raised";
    public const string Escalated = "Escalated";
    public const string Repeated = "Repeated";
    public const string Acknowledged = "Acknowledged";
    public const string Resolved = "Resolved";
}

public static class EscalationPolicyStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];
}
