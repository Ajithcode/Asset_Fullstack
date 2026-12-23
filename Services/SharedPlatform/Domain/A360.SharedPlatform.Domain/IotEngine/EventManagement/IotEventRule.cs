using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IotEngine.EventManagement;

/// <summary>
/// When device data becomes an event: a threshold on a metric (held for a number of readings in a row) or a device going
/// offline, for the devices in its scope, with a severity and the people told. With AutoResolve the event closes by itself
/// once readings are back to normal (or the device is back online). Status (BaseEntity): Active or Inactive.
/// </summary>
public sealed class IotEventRule : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>See <see cref="IotRuleKinds"/>.</summary>
    [BsonElement("kind")]
    public string Kind { get; set; } = IotRuleKinds.Threshold;

    /// <summary>Devices it watches; empty lists don't narrow (all empty: every device of the client).</summary>
    [BsonElement("device_ids")]
    public List<string> DeviceIds { get; set; } = [];

    [BsonElement("device_types")]
    public List<string> DeviceTypes { get; set; } = [];

    [BsonElement("connection_ids")]
    public List<string> ConnectionIds { get; set; } = [];

    /// <summary>Threshold rules: the metric key compared.</summary>
    [BsonElement("metric_key")]
    public string? MetricKey { get; set; }

    /// <summary>See <see cref="IotRuleOperators"/>.</summary>
    [BsonElement("operator")]
    public string? Operator { get; set; }

    /// <summary>The threshold (Between / Outside: the low end). Booleans compare as 1 / 0.</summary>
    [BsonElement("value")]
    public double? Value { get; set; }

    /// <summary>Between / Outside: the high end.</summary>
    [BsonElement("value2")]
    public double? Value2 { get; set; }

    /// <summary>Equals / NotEquals on text metrics.</summary>
    [BsonElement("text_value")]
    public string? TextValue { get; set; }

    /// <summary>How many readings in a row must break the threshold before the event is raised (1 = the first).</summary>
    [BsonElement("consecutive_readings")]
    public int ConsecutiveReadings { get; set; } = 1;

    [BsonElement("severity")]
    public string Severity { get; set; } = "High";

    /// <summary>One of the client's event types (Event Management › Event Types).</summary>
    [BsonElement("event_type")]
    [BsonIgnoreIfNull]
    public string? EventType { get; set; }

    /// <summary>See <see cref="IotRuleActions"/>.</summary>
    [BsonElement("action")]
    public string Action { get; set; } = IotRuleActions.CreateAlert;

    /// <summary>Raise Incident: the user it is assigned to.</summary>
    [BsonElement("assign_to")]
    [BsonIgnoreIfNull]
    public string? AssignTo { get; set; }

    /// <summary>See <see cref="IotCorrelations"/>; none: every rule and device has its own event.</summary>
    [BsonElement("correlate_by")]
    [BsonIgnoreIfNull]
    public string? CorrelateBy { get; set; }

    [BsonElement("correlate_minutes")]
    [BsonIgnoreIfNull]
    public int? CorrelateMinutes { get; set; }

    [BsonElement("auto_resolve")]
    public bool AutoResolve { get; set; } = true;

    [BsonElement("notify_users")]
    public List<string> NotifyUsers { get; set; } = [];

    [BsonElement("notify_roles")]
    public List<string> NotifyRoles { get; set; } = [];
}

/// <summary>How far a rule got with one device: readings in a row that broke its threshold.</summary>
public sealed class IotRuleState
{
    [BsonId]
    [BsonRepresentation(MongoDB.Bson.BsonType.ObjectId)]
    public string Id { get; set; } = null!;

    [BsonElement("rule_id")]
    public string RuleId { get; set; } = null!;

    [BsonElement("device_id")]
    public string DeviceId { get; set; } = null!;

    [BsonElement("hits")]
    public int Hits { get; set; }

    [BsonElement("updated_at")]
    public DateTime UpdatedAt { get; set; }
}

public static class IotRuleKinds
{
    public const string Threshold = "Threshold";
    public const string Offline = "Offline";

    public static readonly string[] All = [Threshold, Offline];
}

public static class IotRuleOperators
{
    public const string GreaterThan = "GreaterThan";
    public const string GreaterOrEqual = "GreaterOrEqual";
    public const string LessThan = "LessThan";
    public const string LessOrEqual = "LessOrEqual";
    public const string Equals = "Equals";
    public const string NotEquals = "NotEquals";
    public const string Between = "Between";
    public const string Outside = "Outside";

    public static readonly string[] All = [GreaterThan, GreaterOrEqual, LessThan, LessOrEqual, Equals, NotEquals, Between, Outside];

    /// <summary>Operators with a high end (<see cref="IotEventRule.Value2"/>).</summary>
    public static readonly string[] Ranged = [Between, Outside];
}

public static class IotEventRuleStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];
}
