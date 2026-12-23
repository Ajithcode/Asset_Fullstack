using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.SlaEngine.Monitoring;

/// <summary>
/// The SLA clock of one module record (a work order, a request …): the SLA it fell under, copied when the clock started,
/// and one timer per target. The module pauses / resumes the clock, says when a target is met, and completes or cancels
/// it; the monitor moves each running timer On Track → At Risk → Breached. Status (BaseEntity): see <see cref="SlaTrackerStatus"/>.
/// </summary>
public sealed class SlaTracker : BaseEntity
{
    [BsonElement("number")]
    public string Number { get; set; } = null!;

    [BsonElement("source_module")]
    public string SourceModule { get; set; } = null!;

    [BsonElement("record_type")]
    public string RecordType { get; set; } = null!;

    /// <summary>The module's id of the record.</summary>
    [BsonElement("record_id")]
    public string RecordId { get; set; } = null!;

    /// <summary>The record's number as people know it, e.g. WO-0042.</summary>
    [BsonElement("reference")]
    public string? Reference { get; set; }

    [BsonElement("title")]
    public string? Title { get; set; }

    [BsonElement("asset_id")]
    public string? AssetId { get; set; }

    /// <summary>Front-end path of the record.</summary>
    [BsonElement("link")]
    public string? Link { get; set; }

    /// <summary>The record's data the SLA was chosen by (priority, site …).</summary>
    [BsonElement("data")]
    public Dictionary<string, string> Data { get; set; } = [];

    [BsonElement("assigned_users")]
    public List<string> AssignedUsers { get; set; } = [];

    [BsonElement("assigned_roles")]
    public List<string> AssignedRoles { get; set; } = [];

    /// <summary>"user:{name}" / "role:{name}" (lower case) of the assignees, for "mine".</summary>
    [BsonElement("assignee_keys")]
    public List<string> AssigneeKeys { get; set; } = [];

    [BsonElement("definition_id")]
    public string DefinitionId { get; set; } = null!;

    [BsonElement("definition_code")]
    public string DefinitionCode { get; set; } = null!;

    [BsonElement("definition_name")]
    public string DefinitionName { get; set; } = null!;

    /// <summary>The working calendar its minutes count in (none: every hour), as the SLA had it when the clock started.</summary>
    [BsonElement("calendar_code")]
    public string? CalendarCode { get; set; }

    /// <summary>The SLA's alert settings as they were when the clock started.</summary>
    [BsonElement("alerts")]
    public SlaAlertSettings Alerts { get; set; } = new();

    [BsonElement("started_at")]
    public DateTime StartedAt { get; set; }

    [BsonElement("timers")]
    public List<SlaTimer> Timers { get; set; } = [];

    /// <summary>When the clock was paused; none while it runs.</summary>
    [BsonElement("paused_at")]
    public DateTime? PausedAt { get; set; }

    [BsonElement("pause_reason")]
    public string? PauseReason { get; set; }

    /// <summary>The worst state of its running timers (or of all, once stopped): see <see cref="SlaStates"/>.</summary>
    [BsonElement("state")]
    public string State { get; set; } = SlaStates.OnTrack;

    /// <summary>The earliest time a running timer changes state; none while paused or when nothing runs.</summary>
    [BsonElement("next_check_at")]
    public DateTime? NextCheckAt { get; set; }

    /// <summary>Running or paused: a record has at most one open clock.</summary>
    [BsonElement("is_open")]
    public bool IsOpen { get; set; } = true;

    [BsonElement("completed_at")]
    public DateTime? CompletedAt { get; set; }

    [BsonElement("history")]
    public List<SlaTrackerEntry> History { get; set; } = [];

    [BsonElement("revision")]
    public long Revision { get; set; } = 1;

    /// <summary>The SLA's business service (else the module), for monitoring and reports.</summary>
    [BsonElement("business_service")]
    public string? BusinessService { get; set; }

    /// <summary>The record's priority (its data's "priority", else the SLA's).</summary>
    [BsonElement("priority_level")]
    public string? PriorityLevel { get; set; }

    /// <summary>Off (SLA Rules &amp; Targets, when the clock started): the clock keeps running while the record is on hold.</summary>
    [BsonElement("pause_on_hold")]
    public bool PauseOnHold { get; set; } = true;

    /// <summary>The highest level it was escalated to by hand while it had no alert (its alerts keep their own).</summary>
    [BsonElement("escalation_level")]
    public int EscalationLevel { get; set; }
}

/// <summary>The clock of one target of a record.</summary>
public sealed class SlaTimer
{
    [BsonElement("key")]
    public string Key { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("target_minutes")]
    public int TargetMinutes { get; set; }

    [BsonElement("at_risk_percent")]
    public int AtRiskPercent { get; set; }

    [BsonElement("started_at")]
    public DateTime StartedAt { get; set; }

    /// <summary>When it becomes At Risk; moves later by every pause.</summary>
    [BsonElement("at_risk_at")]
    public DateTime AtRiskAt { get; set; }

    /// <summary>When it is breached; moves later by every pause.</summary>
    [BsonElement("due_at")]
    public DateTime DueAt { get; set; }

    /// <summary>Paused time (working minutes when the clock has a calendar).</summary>
    [BsonElement("paused_minutes")]
    public double PausedMinutes { get; set; }

    /// <summary>Running, Met or Cancelled: see <see cref="SlaTimerStatus"/>.</summary>
    [BsonElement("status")]
    public string Status { get; set; } = SlaTimerStatus.Running;

    /// <summary>On Track, At Risk or Breached: see <see cref="SlaStates"/>.</summary>
    [BsonElement("state")]
    public string State { get; set; } = SlaStates.OnTrack;

    [BsonElement("at_risk_since")]
    public DateTime? AtRiskSince { get; set; }

    [BsonElement("breached_at")]
    public DateTime? BreachedAt { get; set; }

    [BsonElement("met_at")]
    public DateTime? MetAt { get; set; }

    /// <summary>Minutes the target took, paused time not counted (working minutes with a calendar; once met).</summary>
    [BsonElement("elapsed_minutes")]
    public double? ElapsedMinutes { get; set; }

    /// <summary>For reports: Pending, Met, Breached or Cancelled: see <see cref="SlaOutcomes"/>.</summary>
    [BsonElement("outcome")]
    public string Outcome { get; set; } = SlaOutcomes.Pending;

    /// <summary>Its breach was excluded from compliance (e.g. caused by the customer): reports count it as met.</summary>
    [BsonElement("excluded")]
    public bool Excluded { get; set; }

    [BsonElement("exclusion_reason")]
    public string? ExclusionReason { get; set; }
}

public sealed class SlaTrackerEntry
{
    [BsonElement("at")]
    public DateTime At { get; set; }

    /// <summary>See <see cref="SlaTrackerActions"/>.</summary>
    [BsonElement("action")]
    public string Action { get; set; } = null!;

    [BsonElement("target_key")]
    public string? TargetKey { get; set; }

    [BsonElement("by")]
    public string By { get; set; } = null!;

    [BsonElement("remarks")]
    public string? Remarks { get; set; }
}

public static class SlaTrackerStatus
{
    public const string Running = "Running";
    public const string Paused = "Paused";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";

    public static readonly string[] All = [Running, Paused, Completed, Cancelled];
    public static readonly string[] Open = [Running, Paused];
}

public static class SlaTimerStatus
{
    public const string Running = "Running";
    public const string Met = "Met";
    public const string Cancelled = "Cancelled";
}

public static class SlaStates
{
    public const string OnTrack = "OnTrack";
    public const string AtRisk = "AtRisk";
    public const string Breached = "Breached";

    public static readonly string[] All = [OnTrack, AtRisk, Breached];

    public static int Rank(string? state) => state switch { Breached => 2, AtRisk => 1, _ => 0 };
}

public static class SlaOutcomes
{
    public const string Pending = "Pending";
    public const string Met = "Met";
    public const string Breached = "Breached";
    public const string Cancelled = "Cancelled";
}

public static class SlaTrackerActions
{
    public const string Started = "Started";
    public const string Paused = "Paused";
    public const string Resumed = "Resumed";
    public const string AtRisk = "AtRisk";
    public const string Breached = "Breached";
    public const string Met = "Met";
    public const string Reassigned = "Reassigned";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
    public const string Excluded = "Excluded";
    public const string Escalated = "Escalated";

    /// <summary>On hold with the clock still running, and off hold again.</summary>
    public const string OnHold = "OnHold";
    public const string OffHold = "OffHold";

    /// <summary>What a module (or a person with edit rights) may do to a running clock.</summary>
    public static readonly string[] ModuleActions = [Paused, Resumed, Met, Reassigned, Completed, Cancelled];
}
