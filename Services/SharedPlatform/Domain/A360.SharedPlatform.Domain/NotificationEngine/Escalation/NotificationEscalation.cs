using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.NotificationEngine.Escalation;

/// <summary>
/// Who is told next while an alert stays unacknowledged: level 1 after N minutes, level 2 after M minutes (counted from
/// when the alert was raised), and so on. Status (BaseEntity) Active, Paused or Inactive.
/// The Escalation screen calls it an escalation rule: with a <see cref="TriggeringEvent"/> it raises its own alert when
/// that event comes; without one, notification rules use it by code.
/// </summary>
public sealed class EscalationPolicy : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>The module it is filed under on the screen (e.g. "Maintenance").</summary>
    [BsonElement("module")]
    public string? Module { get; set; }

    /// <summary>Low, Medium, High or Critical.</summary>
    [BsonElement("priority")]
    public string? Priority { get; set; }

    /// <summary>What it is about, in words: "Approval not actioned within 4 hours".</summary>
    [BsonElement("trigger_condition")]
    public string? TriggerCondition { get; set; }

    /// <summary>The event type that raises an alert with this policy (e.g. "maintenance.work-order-approval-pending"); none: only rules use it.</summary>
    [BsonElement("triggering_event")]
    public string? TriggeringEvent { get; set; }

    /// <summary>Minutes, Hours or Days: the unit the screen shows level times in.</summary>
    [BsonElement("wait_time_unit")]
    public string WaitTimeUnit { get; set; } = EscalationWaitUnits.Minutes;

    [BsonElement("levels")]
    public List<EscalationLevel> Levels { get; set; } = [];

    /// <summary>After the last level, tell its people again every N minutes until acknowledged; none: stop.</summary>
    [BsonElement("repeat_every_minutes")]
    public int? RepeatEveryMinutes { get; set; }

    /// <summary>Most repeats of the last level.</summary>
    [BsonElement("max_repeats")]
    public int MaxRepeats { get; set; } = 3;

    /// <summary>The Escalation Settings card; none: by time, every hour counts, acknowledging stops it.</summary>
    [BsonElement("settings")]
    public EscalationSettings? Settings { get; set; }
}

/// <summary>How a policy's alerts escalate (the Escalation Settings card).</summary>
public sealed class EscalationSettings
{
    /// <summary>See <see cref="EscalationTypes"/>.</summary>
    [BsonElement("type")]
    public string Type { get; set; } = EscalationTypes.TimeBased;

    /// <summary>See <see cref="EscalationResets"/>.</summary>
    [BsonElement("reset_on")]
    public string ResetOn { get; set; } = EscalationResets.Acknowledgement;

    /// <summary>See <see cref="EscalationWorkHours"/>.</summary>
    [BsonElement("work_hours")]
    public string WorkHours { get; set; } = EscalationWorkHours.Always;

    /// <summary>Days off and holidays of the default working calendar don't count.</summary>
    [BsonElement("skip_weekends")]
    public bool SkipWeekends { get; set; }

    /// <summary>Each level also tells the people of the levels before it.</summary>
    [BsonElement("notify_previous")]
    public bool NotifyPrevious { get; set; }
}

public static class EscalationTypes
{
    /// <summary>The next level comes when its wait time is over.</summary>
    public const string TimeBased = "Time-Based";

    /// <summary>The next level comes when the event happens again for the same record.</summary>
    public const string EventBased = "Event-Based";

    /// <summary>Whichever comes first.</summary>
    public const string Hybrid = "Hybrid";

    public static readonly string[] All = [TimeBased, EventBased, Hybrid];
}

public static class EscalationResets
{
    /// <summary>Acknowledging the alert stops it.</summary>
    public const string Acknowledgement = "Acknowledgement";

    /// <summary>It goes on until the alert is resolved, by a person or by the module once the cause is fixed.</summary>
    public const string Resolution = "Resolution";

    /// <summary>Only a person resolving the alert stops it.</summary>
    public const string Manual = "Manual Reset";

    public static readonly string[] All = [Acknowledgement, Resolution, Manual];
}

public static class EscalationWorkHours
{
    /// <summary>The working hours of the client's default working calendar.</summary>
    public const string Business = "Business Hours";

    public const string Always = "24 x 7";

    /// <summary>Round the clock (three shifts of eight hours) on working days.</summary>
    public const string Shifts = "Shift-Based";

    public static readonly string[] All = [Business, Always, Shifts];
}

public sealed class EscalationLevel
{
    /// <summary>1, 2, 3 … in order.</summary>
    [BsonElement("level")]
    public int Level { get; set; }

    /// <summary>Minutes after the alert was raised (0: as soon as it is raised).</summary>
    [BsonElement("after_minutes")]
    public int AfterMinutes { get; set; }

    /// <summary>End of the level's window as the screen shows it ("0 – 4 hours"); none: open-ended ("&gt; 4 hours").</summary>
    [BsonElement("until_minutes")]
    public int? UntilMinutes { get; set; }

    /// <summary>As typed on the screen ("Escalate to…"): user names, roles, recipient groups, email addresses or phone numbers.</summary>
    [BsonElement("escalate_to")]
    public List<string> EscalateTo { get; set; } = [];

    /// <summary>Recipient groups (Requestor, Assignee, Supervisor …), resolved from the event when the level comes.</summary>
    [BsonElement("groups")]
    public List<string> Groups { get; set; } = [];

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

    /// <summary>The policy's settings as they were when the alert was raised.</summary>
    [BsonElement("settings")]
    public EscalationSettings? Settings { get; set; }

    /// <summary>Resolved by the module itself once the cause was fixed.</summary>
    [BsonElement("auto_resolved")]
    public bool AutoResolved { get; set; }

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

    /// <summary>Raised, Again, Escalated, Repeated, Acknowledged, Resolved.</summary>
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

    /// <summary>The event came again for the same record.</summary>
    public const string Again = "Again";
    public const string Escalated = "Escalated";
    public const string Repeated = "Repeated";
    public const string Acknowledged = "Acknowledged";
    public const string Resolved = "Resolved";
}

public static class EscalationPolicyStatus
{
    public const string Active = "Active";
    public const string Paused = "Paused";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Paused, Inactive];

    /// <summary>Raises new alerts (open alerts keep escalating whatever the policy's status).</summary>
    public static bool Usable(string? status) => status is null or Active;
}

public static class EscalationWaitUnits
{
    public const string Minutes = "Minutes";
    public const string Hours = "Hours";
    public const string Days = "Days";

    public static readonly string[] All = [Minutes, Hours, Days];

    public static string? Canonical(string? value) => All.FirstOrDefault(u => u.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static int MinutesPer(string unit) => unit switch { Hours => 60, Days => 1440, _ => 1 };
}
