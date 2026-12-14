using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.SlaEngine.SlaDefinition;

/// <summary>
/// An SLA: which records of which module it covers (record type + conditions on the record's data), the targets their
/// clock must meet (e.g. Response in 60 minutes, Resolution in 8 hours) and who is told when a target is at risk or
/// breached. When several SLAs match a record, the highest <see cref="Priority"/> wins. Status (BaseEntity) Active / Inactive.
/// </summary>
public sealed class SlaPolicy : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>The module whose records it covers, e.g. "Maintenance".</summary>
    [BsonElement("source_module")]
    public string SourceModule { get; set; } = null!;

    /// <summary>The kind of record, e.g. "WorkOrder", "ServiceRequest".</summary>
    [BsonElement("record_type")]
    public string RecordType { get; set; } = null!;

    /// <summary>Every condition must hold on the record's data (none: every record of the type).</summary>
    [BsonElement("conditions")]
    public List<SlaCondition> Conditions { get; set; } = [];

    /// <summary>Higher wins when several SLAs match a record.</summary>
    [BsonElement("priority")]
    public int Priority { get; set; }

    [BsonElement("targets")]
    public List<SlaTargetDefinition> Targets { get; set; } = [];

    /// <summary>
    /// Working calendar (Calendar Engine) the targets count in: only its working hours count, so nights, days off and
    /// holidays don't. None: every hour counts (24×7).
    /// </summary>
    [BsonElement("calendar_code")]
    public string? CalendarCode { get; set; }

    [BsonElement("alerts")]
    public SlaAlertSettings Alerts { get; set; } = new();
}

public sealed class SlaCondition
{
    /// <summary>A field of the record's data, e.g. "priority" or "site".</summary>
    [BsonElement("field")]
    public string Field { get; set; } = null!;

    /// <summary>See <see cref="SlaConditionOperators"/>.</summary>
    [BsonElement("operator")]
    public string Operator { get; set; } = SlaConditionOperators.Equals;

    /// <summary>The value to compare with; for In, a comma-separated list.</summary>
    [BsonElement("value")]
    public string? Value { get; set; }
}

/// <summary>One thing the record must get done in time.</summary>
public sealed class SlaTargetDefinition
{
    /// <summary>Short key the module uses to say the target was met, e.g. "response", "resolution".</summary>
    [BsonElement("key")]
    public string Key { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    /// <summary>Minutes allowed from the start of the clock (paused time not counted; working minutes when the SLA has a calendar).</summary>
    [BsonElement("target_minutes")]
    public int TargetMinutes { get; set; }

    /// <summary>The share of the time after which the target is At Risk (none: the engine's default).</summary>
    [BsonElement("at_risk_percent")]
    public int? AtRiskPercent { get; set; }
}

/// <summary>Who is told when a target of the SLA is at risk or breached.</summary>
public sealed class SlaAlertSettings
{
    /// <summary>Tell the people / roles the record is assigned to.</summary>
    [BsonElement("notify_assignees")]
    public bool NotifyAssignees { get; set; } = true;

    [BsonElement("users")]
    public List<string> Users { get; set; } = [];

    [BsonElement("roles")]
    public List<string> Roles { get; set; } = [];

    /// <summary>Also raise a warning when a target becomes At Risk.</summary>
    [BsonElement("warn_at_risk")]
    public bool WarnAtRisk { get; set; }

    /// <summary>Severity of a breach alert (Info, Low, Medium, High, Critical).</summary>
    [BsonElement("breach_severity")]
    public string BreachSeverity { get; set; } = "High";
}

public static class SlaConditionOperators
{
    public new const string Equals = "Equals";
    public const string NotEquals = "NotEquals";
    public const string In = "In";
    public const string Contains = "Contains";
    public const string GreaterThan = "GreaterThan";
    public const string LessThan = "LessThan";
    public const string Exists = "Exists";
    public const string NotExists = "NotExists";

    public static readonly string[] All = [Equals, NotEquals, In, Contains, GreaterThan, LessThan, Exists, NotExists];
}

public static class SlaPolicyStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];
}
