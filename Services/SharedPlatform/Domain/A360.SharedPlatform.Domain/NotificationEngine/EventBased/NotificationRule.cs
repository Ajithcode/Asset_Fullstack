using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.NotificationEngine.EventBased;

/// <summary>
/// When an event of these types (from these modules, at or above this severity, meeting every condition) happens, tell
/// these people on these channels with this template, and, with an escalation policy, keep escalating until someone
/// acknowledges it. Status (BaseEntity) Active / Inactive.
/// </summary>
public sealed class NotificationRule : BaseEntity
{
    [BsonElement("name")]
    public string Name { get; set; } = null!;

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
}

/// <summary>A test on an event field (eventType, sourceModule, severity, reference, assetId) or a data field.</summary>
public sealed class NotificationRuleCondition
{
    [BsonElement("field")]
    public string Field { get; set; } = null!;

    /// <summary>See <see cref="NotificationConditionOperators"/>.</summary>
    [BsonElement("operator")]
    public string Operator { get; set; } = NotificationConditionOperators.Equals;

    [BsonElement("value")]
    public string? Value { get; set; }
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
    public const string LessThan = "LessThan";

    public static readonly string[] All = [Equals, NotEquals, Contains, In, Exists, NotExists, GreaterThan, LessThan];
}

public static class NotificationRuleStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];
}
