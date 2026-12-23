using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.SlaEngine.BreachAlerts;

/// <summary>
/// An alert about one target of one record: a warning when it became At Risk (if the SLA asks for one) or a breach once
/// it was due. Raised by the monitor (once per target and kind), told to the SLA's people, acknowledged by one of them,
/// and resolved when the target is met, the clock stops, or by hand. A breach may be excluded from compliance with a
/// reason. Status (BaseEntity): see <see cref="SlaBreachStatus"/>.
/// </summary>
public sealed class SlaBreach : BaseEntity
{
    [BsonElement("number")]
    public string Number { get; set; } = null!;

    /// <summary>AtRisk or Breached: see <see cref="SlaBreachKinds"/>.</summary>
    [BsonElement("kind")]
    public string Kind { get; set; } = SlaBreachKinds.Breached;

    [BsonElement("severity")]
    public string Severity { get; set; } = "High";

    [BsonElement("tracker_id")]
    public string TrackerId { get; set; } = null!;

    [BsonElement("tracker_number")]
    public string TrackerNumber { get; set; } = null!;

    [BsonElement("source_module")]
    public string SourceModule { get; set; } = null!;

    [BsonElement("record_type")]
    public string RecordType { get; set; } = null!;

    [BsonElement("record_id")]
    public string RecordId { get; set; } = null!;

    [BsonElement("reference")]
    public string? Reference { get; set; }

    [BsonElement("title")]
    public string? Title { get; set; }

    [BsonElement("asset_id")]
    public string? AssetId { get; set; }

    [BsonElement("link")]
    public string? Link { get; set; }

    [BsonElement("definition_code")]
    public string DefinitionCode { get; set; } = null!;

    [BsonElement("definition_name")]
    public string DefinitionName { get; set; } = null!;

    [BsonElement("target_key")]
    public string TargetKey { get; set; } = null!;

    [BsonElement("target_name")]
    public string TargetName { get; set; } = null!;

    [BsonElement("target_minutes")]
    public int TargetMinutes { get; set; }

    /// <summary>The working calendar the target counts in (none: every hour).</summary>
    [BsonElement("calendar_code")]
    public string? CalendarCode { get; set; }

    [BsonElement("due_at")]
    public DateTime DueAt { get; set; }

    [BsonElement("raised_at")]
    public DateTime RaisedAt { get; set; }

    /// <summary>The users / roles told.</summary>
    [BsonElement("notified_users")]
    public List<string> NotifiedUsers { get; set; } = [];

    [BsonElement("notified_roles")]
    public List<string> NotifiedRoles { get; set; } = [];

    /// <summary>"user:{name}" / "role:{name}" (lower case) of everyone told: they may acknowledge it.</summary>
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

    /// <summary>Excluded from compliance: reports count the target as met.</summary>
    [BsonElement("excluded")]
    public bool Excluded { get; set; }

    [BsonElement("excluded_by")]
    public string? ExcludedBy { get; set; }

    [BsonElement("exclusion_reason")]
    public string? ExclusionReason { get; set; }

    [BsonElement("history")]
    public List<SlaBreachEntry> History { get; set; } = [];

    [BsonElement("revision")]
    public long Revision { get; set; } = 1;

    [BsonElement("business_service")]
    public string? BusinessService { get; set; }

    [BsonElement("priority_level")]
    public string? PriorityLevel { get; set; }

    /// <summary>What happened, as people describe it on the alert (none: a description is made from the alert).</summary>
    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>User key of the person working on it (the record's first assignee until changed).</summary>
    [BsonElement("assigned_to")]
    public string? AssignedTo { get; set; }

    [BsonElement("assigned_to_name")]
    public string? AssignedToName { get; set; }

    /// <summary>The highest level of the escalation matrix told about it (0: none).</summary>
    [BsonElement("escalation_level")]
    public int EscalationLevel { get; set; }

    [BsonElement("escalated_at")]
    public DateTime? EscalatedAt { get; set; }

    /// <summary>When the monitor looks at the next level; none when there is no further one.</summary>
    [BsonElement("next_escalation_at")]
    public DateTime? NextEscalationAt { get; set; }
}

public sealed class SlaBreachEntry
{
    [BsonElement("at")]
    public DateTime At { get; set; }

    /// <summary>Raised, Acknowledged, In Progress, Escalated, Resolved, Excluded.</summary>
    [BsonElement("action")]
    public string Action { get; set; } = null!;

    [BsonElement("by")]
    public string By { get; set; } = null!;

    [BsonElement("remarks")]
    public string? Remarks { get; set; }
}

public static class SlaBreachKinds
{
    public const string AtRisk = "AtRisk";
    public const string Breached = "Breached";

    public static readonly string[] All = [AtRisk, Breached];
}

public static class SlaBreachStatus
{
    public const string Open = "Open";
    public const string Acknowledged = "Acknowledged";
    public const string InProgress = "In Progress";
    public const string Resolved = "Resolved";

    public static readonly string[] All = [Open, Acknowledged, InProgress, Resolved];
    public static readonly string[] Unresolved = [Open, Acknowledged, InProgress];
}

public static class SlaBreachActions
{
    public const string Raised = "Raised";
    public const string InProgress = "In Progress";
    public const string Escalated = "Escalated";
    public const string Acknowledged = "Acknowledged";
    public const string Resolved = "Resolved";
    public const string Excluded = "Excluded";
}
