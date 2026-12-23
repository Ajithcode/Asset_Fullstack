using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.NotificationEngine.EventBased;

/// <summary>
/// When an event of these types (from these modules, at or above this severity, meeting every condition) happens, tell
/// these people on these channels with this template, and, with an escalation policy, keep escalating until someone
/// acknowledges it. Status (BaseEntity) Active, Paused or Inactive; only Active rules fire.
/// Rules are made on two screens: Email / SMS / In-App (<see cref="NotificationRuleKinds.Notification"/>: one template,
/// recipient groups, retry policy) and Event-Based (<see cref="NotificationRuleKinds.Event"/>: conditions and recipients per channel).
/// </summary>
public sealed class NotificationRule : BaseEntity
{
    /// <summary>"NR-001" (Email / SMS / In-App screen) or "ER-001" (Event-Based screen); none on rules made before numbers.</summary>
    [BsonElement("number")]
    public string? Number { get; set; }

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    /// <summary>Which screen the rule belongs to (<see cref="NotificationRuleKinds"/>); none: made through the general rules API.</summary>
    [BsonElement("kind")]
    public string? Kind { get; set; }

    /// <summary>The module the rule is filed under on the screens (e.g. "Maintenance", "IoT &amp; Tracking"); a label, not a match on the event.</summary>
    [BsonElement("module")]
    public string? Module { get; set; }

    /// <summary>Low, Medium, High or Critical (<see cref="NotificationPriorities"/>).</summary>
    [BsonElement("priority")]
    public string? Priority { get; set; }

    [BsonElement("execution")]
    public NotificationRuleExecution Execution { get; set; } = new();

    /// <summary>How failed emails / SMS are retried; none: the outbox's own retries.</summary>
    [BsonElement("retry_policy")]
    public NotificationRetryPolicy? RetryPolicy { get; set; }

    /// <summary>Recipients per channel (Event-Based screen). When set, each channel goes to its own people instead of <see cref="Recipients"/>.</summary>
    [BsonElement("actions")]
    public List<NotificationRuleAction> Actions { get; set; } = [];

    /// <summary>Event-Based screen: Location, Due Date, Status Change, Threshold, Security or Time Exceeded.</summary>
    [BsonElement("event_category")]
    public string? EventCategory { get; set; }

    /// <summary>"Suppress repeats": for the same record the rule fires at most once in this many minutes; none: every time.</summary>
    [BsonElement("throttle_minutes")]
    public int? ThrottleMinutes { get; set; }

    /// <summary>Who created, changed, paused or tested it (newest last), for the History tab.</summary>
    [BsonElement("changes")]
    public List<NotificationRuleChange> Changes { get; set; } = [];

    [BsonElement("last_executed_at")]
    public DateTime? LastExecutedAt { get; set; }

    [BsonElement("execution_count")]
    public long ExecutionCount { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>Empty: every event type.</summary>
    [BsonElement("event_types")]
    public List<string> EventTypes { get; set; } = [];

    /// <summary>Empty: every module.</summary>
    [BsonElement("source_modules")]
    public List<string> SourceModules { get; set; } = [];

    [BsonElement("min_severity")]
    public string MinSeverity { get; set; } = "Info";

    /// <summary>All must hold.</summary>
    [BsonElement("conditions")]
    public List<NotificationRuleCondition> Conditions { get; set; } = [];

    /// <summary>InApp, Email, Sms.</summary>
    [BsonElement("channels")]
    public List<string> Channels { get; set; } = ["InApp"];

    /// <summary>Wording; none: the event's own title and message.</summary>
    [BsonElement("template_code")]
    public string? TemplateCode { get; set; }

    [BsonElement("recipients")]
    public NotificationRecipients Recipients { get; set; } = new();

    /// <summary>Escalate until acknowledged; none: no follow-up.</summary>
    [BsonElement("escalation_policy_code")]
    public string? EscalationPolicyCode { get; set; }
}

/// <summary>Something a person did to a rule.</summary>
public sealed class NotificationRuleChange
{
    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("by")]
    public string By { get; set; } = null!;

    [BsonElement("text")]
    public string Text { get; set; } = null!;
}

/// <summary>Who is told: named users / roles / addresses, the people the event names, and people held in the event's data.</summary>
public sealed class NotificationRecipients
{
    [BsonElement("users")]
    public List<string> Users { get; set; } = [];

    [BsonElement("roles")]
    public List<string> Roles { get; set; } = [];

    /// <summary>Email addresses or phone numbers of people outside Asset360 (e.g. a vendor's service desk).</summary>
    [BsonElement("addresses")]
    public List<string> Addresses { get; set; } = [];

    /// <summary>Also the users and roles the event itself names.</summary>
    [BsonElement("include_event_recipients")]
    public bool IncludeEventRecipients { get; set; } = true;

    /// <summary>Data fields holding user names, e.g. "assignedTo", "custodian".</summary>
    [BsonElement("data_fields")]
    public List<string> DataFields { get; set; } = [];

    /// <summary>Recipient groups from the screens (Requestor, Assignee, Supervisor, Head of Maintenance …), resolved when an event comes.</summary>
    [BsonElement("groups")]
    public List<string> Groups { get; set; } = [];
}

/// <summary>One channel of an event rule and who it goes to.</summary>
public sealed class NotificationRuleAction
{
    /// <summary>InApp, Email or Sms.</summary>
    [BsonElement("channel")]
    public string Channel { get; set; } = null!;

    /// <summary>As typed on the screen: user names, roles, recipient groups, email addresses or phone numbers.</summary>
    [BsonElement("recipients")]
    public List<string> Recipients { get; set; } = [];

    [BsonElement("users")]
    public List<string> Users { get; set; } = [];

    [BsonElement("roles")]
    public List<string> Roles { get; set; } = [];

    [BsonElement("addresses")]
    public List<string> Addresses { get; set; } = [];

    [BsonElement("groups")]
    public List<string> Groups { get; set; } = [];
}

/// <summary>When a rule's notifications go out.</summary>
public sealed class NotificationRuleExecution
{
    /// <summary>See <see cref="NotificationExecutionModes"/>.</summary>
    [BsonElement("mode")]
    public string Mode { get; set; } = NotificationExecutionModes.Realtime;
}

public static class NotificationExecutionModes
{
    /// <summary>Sent as soon as the event comes.</summary>
    public const string Realtime = "Realtime";

    /// <summary>Held to the next quarter of an hour; what a rule has for one person then goes as one message.</summary>
    public const string Batched = "Batched";

    /// <summary>Held to the next 08:00 (the client's time), as one message per person.</summary>
    public const string Daily = "Daily";

    public static readonly string[] All = [Realtime, Batched, Daily];
}

/// <summary>Retries of a failed email / SMS: attempt N+1 waits <see cref="DelaysMinutes"/>[N-1] after attempt N failed.</summary>
public sealed class NotificationRetryPolicy
{
    /// <summary>E.g. [5, 15, 30]: three retries, 5, 15 and 30 minutes after each failure. Empty: no retry.</summary>
    [BsonElement("delays_minutes")]
    public List<int> DelaysMinutes { get; set; } = [];
}

/// <summary>
/// A test on an event field (eventType, sourceModule, severity, reference, assetId) or a data field. The value may be
/// another field as {{field}}, or "Today" / "Now"; numbers may carry a unit ("30 °C", "80%").
/// </summary>
public sealed class NotificationRuleCondition
{
    [BsonElement("field")]
    public string Field { get; set; } = null!;

    /// <summary>See <see cref="NotificationConditionOperators"/>.</summary>
    [BsonElement("operator")]
    public string Operator { get; set; } = NotificationConditionOperators.Equals;

    [BsonElement("value")]
    public string? Value { get; set; }

    /// <summary>
    /// The time window the screen shows with the condition, as typed ("5 min", "1 hr"): how long the value must have held,
    /// or the period a count is taken over. The publishing module measures it; the engine tests the value it sends.
    /// </summary>
    [BsonElement("window")]
    public string? Window { get; set; }

    [BsonElement("window_minutes")]
    public int? WindowMinutes { get; set; }
}

public static class NotificationConditionOperators
{
    public new const string Equals = "Equals";
    public const string NotEquals = "NotEquals";
    public const string Contains = "Contains";
    /// <summary>Value is a comma-separated list.</summary>
    public const string In = "In";
    public const string Exists = "Exists";
    public const string NotExists = "NotExists";
    public const string GreaterThan = "GreaterThan";
    public const string GreaterOrEqual = "GreaterOrEqual";
    public const string LessThan = "LessThan";
    public const string LessOrEqual = "LessOrEqual";

    public static readonly string[] All = [Equals, NotEquals, Contains, In, Exists, NotExists, GreaterThan, GreaterOrEqual, LessThan, LessOrEqual];

    /// <summary>The symbols the screens use, and each operator's symbol.</summary>
    public static readonly IReadOnlyDictionary<string, string> Symbols = new Dictionary<string, string>
    {
        [Equals] = "=", [NotEquals] = "!=", [GreaterThan] = ">", [GreaterOrEqual] = ">=", [LessThan] = "<", [LessOrEqual] = "<=",
        [Contains] = "contains", [In] = "in", [Exists] = "exists", [NotExists] = "not exists"
    };

    /// <summary>An operator by name or symbol ("=", "==", "!=", "&lt;&gt;", "&gt;=" …); null when unknown.</summary>
    public static string? Canonical(string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (text.Equals("is", StringComparison.OrdinalIgnoreCase)) return Equals;
        if (All.FirstOrDefault(o => o.Equals(text, StringComparison.OrdinalIgnoreCase)) is { } named) return named;
        return text switch
        {
            "==" => Equals,
            "<>" or "≠" => NotEquals,
            "≥" => GreaterOrEqual,
            "≤" => LessOrEqual,
            _ => Symbols.FirstOrDefault(s => s.Value.Equals(text, StringComparison.OrdinalIgnoreCase)).Key
        };
    }
}

public static class NotificationRuleKinds
{
    /// <summary>Email / SMS / In-App screen.</summary>
    public const string Notification = "Notification";

    /// <summary>Event-Based screen.</summary>
    public const string Event = "Event";
}

public static class NotificationPriorities
{
    public const string Low = "Low";
    public const string Medium = "Medium";
    public const string High = "High";
    public const string Critical = "Critical";

    public static readonly string[] All = [Low, Medium, High, Critical];

    public static string? Canonical(string? value) => All.FirstOrDefault(p => p.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase));
}

public static class NotificationRuleStatus
{
    public const string Active = "Active";
    public const string Paused = "Paused";
    public const string Inactive = "Inactive";

    /// <summary>Being written: never fires.</summary>
    public const string Draft = "Draft";

    public static readonly string[] All = [Active, Draft, Paused, Inactive];
}
