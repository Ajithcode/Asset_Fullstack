using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.MovementCustody.Domain.Entities;

/// <summary>
/// A custody compliance rule (Custody Compliance › Compliance Rules), one set per client. The built-in rules
/// CR-01…CR-08 are created on first use; their severity, parameters and Enabled can be changed. Disabled rules
/// are left out of the score and KPIs.
/// </summary>
[BsonIgnoreExtraElements]
public sealed class CustodyComplianceRule : BaseEntity
{
    // CR-01 … CR-08.
    [BsonElement("code")]
    public string Code { get; set; } = string.Empty;

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("description")]
    public string Description { get; set; } = string.Empty;

    [BsonElement("scope")]
    public string Scope { get; set; } = string.Empty;

    // Where the data comes from: FE (user entered), BE (backend), FD (field device), LM (linked module).
    [BsonElement("sources")]
    public List<string> Sources { get; set; } = [];

    [BsonElement("severity")]
    public string Severity { get; set; } = ComplianceSeverity.Medium;

    [BsonElement("enabled")]
    public bool Enabled { get; set; } = true;

    // CR-01: hours to acknowledge a handover.
    [BsonElement("hours_limit")]
    public int? HoursLimit { get; set; }

    // CR-06: days between re-confirmations. CR-01 / CR-04: how far back handovers are checked.
    [BsonElement("days_limit")]
    public int? DaysLimit { get; set; }

    // CR-05: asset value from which dual custody is required.
    [BsonElement("value_threshold")]
    public decimal? ValueThreshold { get; set; }

    // CR-08: exception types that count as a custody discrepancy; empty = every open exception.
    [BsonElement("exception_types")]
    public List<string> ExceptionTypes { get; set; } = [];
}

/// <summary>A failed rule for one custody record (or loan): open until it holds again, or resolved by a person.</summary>
[BsonIgnoreExtraElements]
public sealed class CustodyComplianceViolation : BaseEntity
{
    // e.g. "CC-1048".
    [BsonElement("violation_number")]
    public string ViolationNumber { get; set; } = string.Empty;

    [BsonElement("rule_code")]
    public string RuleCode { get; set; } = string.Empty;

    [BsonElement("rule_name")]
    public string RuleName { get; set; } = string.Empty;

    [BsonElement("severity")]
    public string Severity { get; set; } = ComplianceSeverity.Medium;

    [BsonElement("asset_id")]
    public string AssetId { get; set; } = string.Empty;

    [BsonElement("asset_code")]
    public string? AssetCode { get; set; }

    [BsonElement("asset_name")]
    public string? AssetName { get; set; }

    [BsonElement("custodian")]
    public Custodian? Custodian { get; set; }

    [BsonElement("department")]
    public string? Department { get; set; }

    [BsonElement("site_id")]
    public string? SiteId { get; set; }

    [BsonElement("site_name")]
    public string? SiteName { get; set; }

    // The custody record (or temporary transfer) the violation is about.
    [BsonElement("subject_type")]
    public string SubjectType { get; set; } = "Custody Record";

    [BsonElement("subject_id")]
    public string SubjectId { get; set; } = string.Empty;

    [BsonElement("subject_number")]
    public string? SubjectNumber { get; set; }

    [BsonElement("details")]
    public string Details { get; set; } = string.Empty;

    [BsonElement("detected_at")]
    public DateTime DetectedAt { get; set; }

    [BsonElement("last_seen_at")]
    public DateTime LastSeenAt { get; set; }

    // "{rule}:{subject}": one active violation per rule and subject.
    [BsonElement("dedupe_key")]
    public string DedupeKey { get; set; } = string.Empty;

    // Set while Open / Acknowledged (unique), removed when resolved.
    [BsonElement("active_key")]
    public string? ActiveKey { get; set; }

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

    // True when a compliance check found the rule holding again.
    [BsonElement("auto_resolved")]
    public bool AutoResolved { get; set; }
}

/// <summary>One compliance check: per-rule results and the overall score, kept for the trend.</summary>
[BsonIgnoreExtraElements]
public sealed class CustodyComplianceRun : BaseEntity
{
    [BsonElement("started_at")]
    public DateTime StartedAt { get; set; }

    [BsonElement("finished_at")]
    public DateTime FinishedAt { get; set; }

    // Manual or Schedule.
    [BsonElement("trigger")]
    public string Trigger { get; set; } = "Manual";

    [BsonElement("score")]
    public double Score { get; set; }

    [BsonElement("target")]
    public double Target { get; set; }

    [BsonElement("rules")]
    public List<ComplianceRuleResult> Rules { get; set; } = [];

    [BsonElement("opened")]
    public int Opened { get; set; }

    [BsonElement("resolved")]
    public int Resolved { get; set; }

    [BsonElement("open_total")]
    public int OpenTotal { get; set; }
}

public sealed class ComplianceRuleResult
{
    [BsonElement("code")]
    public string Code { get; set; } = string.Empty;

    [BsonElement("enabled")]
    public bool Enabled { get; set; }

    [BsonElement("checked")]
    public int Checked { get; set; }

    [BsonElement("violations")]
    public int Violations { get; set; }

    [BsonElement("compliance")]
    public double Compliance { get; set; }
}

public static class ComplianceSeverity
{
    public const string Low = "Low";
    public const string Medium = "Medium";
    public const string High = "High";
    public const string Critical = "Critical";

    public static readonly IReadOnlyList<string> All = [Low, Medium, High, Critical];
}

public static class ComplianceViolationStatus
{
    public const string Open = "Open";
    public const string Acknowledged = "Acknowledged";
    public const string Resolved = "Resolved";

    public static readonly IReadOnlyList<string> All = [Open, Acknowledged, Resolved];

    public static readonly IReadOnlyList<string> Active = [Open, Acknowledged];
}

public static class CustodyComplianceRules
{
    public const string HandoverAcknowledged = "CR-01";
    public const string ActiveCustodian = "CR-02";
    public const string ReturnedByDueDate = "CR-03";
    public const string HandoverEvidence = "CR-04";
    public const string DualCustody = "CR-05";
    public const string PeriodicConfirmation = "CR-06";
    public const string LocationMatch = "CR-07";
    public const string NoDiscrepancy = "CR-08";

    /// <summary>The built-in rules, created for a client on first use.</summary>
    public static IReadOnlyList<CustodyComplianceRule> Defaults() =>
    [
        new() { Code = HandoverAcknowledged, Name = "Handover acknowledged within 24h", Severity = ComplianceSeverity.Medium, HoursLimit = 24, DaysLimit = 90,
            Description = "Receiver has accepted the handover (signature / confirmation captured) within 24 hours of initiation.",
            Scope = "All custody handovers", Sources = ["BE"] },
        new() { Code = ActiveCustodian, Name = "Custodian must be active employee", Severity = ComplianceSeverity.High,
            Description = "Custodian is active and eligible (employee, department or approved vendor), checked against User Management and Master Data.",
            Scope = "All active custody records", Sources = ["BE", "LM"] },
        new() { Code = ReturnedByDueDate, Name = "Returnable assets returned by due date", Severity = ComplianceSeverity.Medium,
            Description = "Temporary / external custody returned by the expected return date.",
            Scope = "Temporary & external custody", Sources = ["BE", "LM"] },
        new() { Code = HandoverEvidence, Name = "Signature / photo captured at handover", Severity = ComplianceSeverity.Medium, DaysLimit = 90,
            Description = "Sender and receiver signatures plus at least one condition photo captured at handover.",
            Scope = "All custody handovers", Sources = ["FE"] },
        new() { Code = DualCustody, Name = "High-value assets require dual custody", Severity = ComplianceSeverity.High, ValueThreshold = 50000,
            Description = "Assets valued at INR 50,000 or more must have an active primary and secondary custodian.",
            Scope = "Assets ≥ INR 50,000", Sources = ["BE", "LM"] },
        new() { Code = PeriodicConfirmation, Name = "Periodic custody re-confirmation every 90 days", Severity = ComplianceSeverity.Low, DaysLimit = 90,
            Description = "Custodian re-confirms possession and condition of each asset at least every 90 days.",
            Scope = "Permanent custody", Sources = ["FE", "BE"] },
        new() { Code = LocationMatch, Name = "Custodian location matches asset location", Severity = ComplianceSeverity.High,
            Description = "The custodian's work location (User Management) matches where the asset is (Tracking / asset register).",
            Scope = "Employee custody with a known location", Sources = ["LM", "FD"] },
        new() { Code = NoDiscrepancy, Name = "No unresolved handover discrepancy", Severity = ComplianceSeverity.High,
            Description = "No open custody exception (missing asset, unauthorized exit, location lost…) on the asset in custody.",
            Scope = "All active custody records", Sources = ["FD", "LM"] }
    ];
}
