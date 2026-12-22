using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Wip.Domain.Entities;

/// <summary>
/// An alert on the Alerts &amp; Notifications screen (e.g. ALT-00125: "Temperature above threshold", IoT / Tracking,
/// Critical, related to Asset PMP-102). Raised by hand, by an alert rule, or by a KPI falling into red.
/// Status (BaseEntity.Status): Open → Acknowledged → In Progress → Resolved; a resolved alert can be reopened.
/// The legacy fields (asset, alert_type, trigger_condition, …) are kept so older rows still load.
/// </summary>
[BsonIgnoreExtraElements]
public class AlertMaster : BaseEntity
{
    /// <summary>ALT-NNNNN.</summary>
    [BsonElement("alert_id")]
    public string AlertId { get; set; } = null!;

    [BsonElement("title")]
    public string? Title { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>Maintenance, Operations, IoT / Tracking, Compliance, SLA / Delay, Others.</summary>
    [BsonElement("category")]
    public string? Category { get; set; }

    /// <summary>Critical, High, Medium, Low.</summary>
    [BsonElement("severity")]
    public string? Severity { get; set; }

    /// <summary>What the alert is about: Job Order, Asset, Permit, SLA, KPI, Location, Other.</summary>
    [BsonElement("related_type")]
    public string? RelatedType { get; set; }

    [BsonElement("related_id")]
    public string? RelatedId { get; set; }

    /// <summary>The label shown in Related To, e.g. "JO-000784" or "PMP-102".</summary>
    [BsonElement("related_to")]
    public string? RelatedTo { get; set; }

    [BsonElement("location")]
    public string? Location { get; set; }

    /// <summary>When it happened (the Time column); defaults to when it was created.</summary>
    [BsonElement("raised_at")]
    public DateTime? RaisedAt { get; set; }

    /// <summary>Manual, Rule or KPI.</summary>
    [BsonElement("source")]
    public string? Source { get; set; }

    [BsonElement("rule_id")]
    public string? RuleId { get; set; }

    [BsonElement("rule_name")]
    public string? RuleName { get; set; }

    /// <summary>In-App, Email, SMS: the channels it was sent on.</summary>
    [BsonElement("channels")]
    public List<string> Channels { get; set; } = [];

    [BsonElement("assigned_to")]
    public string? AssignedTo { get; set; }

    [BsonElement("acknowledged_at")]
    public DateTime? AcknowledgedAt { get; set; }

    [BsonElement("acknowledged_by")]
    public string? AcknowledgedBy { get; set; }

    [BsonElement("started_at")]
    public DateTime? StartedAt { get; set; }

    [BsonElement("resolved_at")]
    public DateTime? ResolvedAt { get; set; }

    [BsonElement("resolved_by")]
    public string? ResolvedBy { get; set; }

    [BsonElement("resolution")]
    public string? Resolution { get; set; }

    [BsonElement("history")]
    public List<AlertEvent> History { get; set; } = [];

    [BsonElement("deleted_at")]
    public DateTime? DeletedAt { get; set; }

    // ---- legacy fields

    [BsonElement("asset_id")]
    public string? AssetId { get; set; }

    [BsonElement("asset_name")]
    public string? AssetName { get; set; }

    [BsonElement("alert_type")]
    public string? AlertType { get; set; }

    [BsonElement("trigger_condition")]
    public string? TriggerCondition { get; set; }

    [BsonElement("notification_channel")]
    public string? NotificationChannel { get; set; }

    [BsonElement("recipient_role")]
    public string? RecipientRole { get; set; }

    [BsonElement("escalation_level")]
    public string? EscalationLevel { get; set; }
}

public class AlertEvent
{
    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("by")]
    public string? By { get; set; }

    /// <summary>Raised, Acknowledged, Started, Resolved, Reopened, Updated, Note.</summary>
    [BsonElement("action")]
    public string Action { get; set; } = null!;

    [BsonElement("note")]
    public string? Note { get; set; }
}

/// <summary>
/// An alert rule (Create Alert Rule): a name, a condition in words (e.g. "Temperature &gt; 80°C for 5 min"), and the
/// category and severity of the alerts it raises. The rule engine that watches the condition is part of the
/// connectivity work; until then a rule can be fired by hand (or by the engine) through …/rules/{id}/trigger.
/// </summary>
[BsonIgnoreExtraElements]
public class AlertRule : BaseEntity
{
    /// <summary>RUL-NNN.</summary>
    [BsonElement("rule_id")]
    public string RuleId { get; set; } = null!;

    [BsonElement("rule_name")]
    public string RuleName { get; set; } = null!;

    [BsonElement("condition")]
    public string Condition { get; set; } = null!;

    [BsonElement("category")]
    public string Category { get; set; } = null!;

    [BsonElement("severity")]
    public string Severity { get; set; } = null!;

    [BsonElement("enabled")]
    public bool Enabled { get; set; } = true;

    /// <summary>Channels its alerts go out on; empty = the client's enabled channels.</summary>
    [BsonElement("channels")]
    public List<string> Channels { get; set; } = [];

    [BsonElement("recipients")]
    public List<string> Recipients { get; set; } = [];

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("last_triggered_at")]
    public DateTime? LastTriggeredAt { get; set; }

    [BsonElement("trigger_count")]
    public int TriggerCount { get; set; }

    [BsonElement("deleted_at")]
    public DateTime? DeletedAt { get; set; }
}

/// <summary>Notification Channels of a client: In-App, Email and SMS, each on or off, with its recipients.</summary>
[BsonIgnoreExtraElements]
public class AlertChannelSettings : BaseEntity
{
    [BsonElement("channels")]
    public List<AlertChannel> Channels { get; set; } = [];
}

public class AlertChannel
{
    [BsonElement("channel")]
    public string Channel { get; set; } = null!;

    [BsonElement("enabled")]
    public bool Enabled { get; set; }

    /// <summary>E-mail addresses / phone numbers / roles; not used by In-App.</summary>
    [BsonElement("recipients")]
    public List<string> Recipients { get; set; } = [];

    /// <summary>Only alerts at or above this severity go out on the channel (null = all).</summary>
    [BsonElement("min_severity")]
    public string? MinSeverity { get; set; }

    /// <summary>Incoming-webhook URL (Microsoft Teams, Slack).</summary>
    [BsonElement("webhook_url")]
    public string? WebhookUrl { get; set; }
}

public static class AlertStatuses
{
    public const string Open = "Open";
    public const string Acknowledged = "Acknowledged";
    public const string InProgress = "In Progress";
    public const string Resolved = "Resolved";

    public static readonly IReadOnlyList<string> All = [Open, Acknowledged, InProgress, Resolved];

    /// <summary>The stored status, read leniently ("in_progress", "Closed", legacy Active / Inactive, …).</summary>
    public static string Of(string? status)
    {
        var key = status?.Trim().Replace(" ", string.Empty).Replace("_", string.Empty).Replace("-", string.Empty).ToLowerInvariant();

        return key switch
        {
            "acknowledged" or "ack" => Acknowledged,
            "inprogress" or "working" => InProgress,
            "resolved" or "closed" or "done" or "inactive" => Resolved,
            _ => Open
        };
    }

    public static bool IsActive(string? status) => Of(status) != Resolved;

    /// <summary>Open, Acknowledged and In Progress: the Unresolved tab.</summary>
    public static readonly IReadOnlyList<string> Unresolved = [Open, Acknowledged, InProgress];

    /// <summary>A status as sent by a client (case, spaces, '_' and '-' ignored), or null when it is none of the four.</summary>
    public static string? Parse(string? status)
    {
        var key = status?.Trim().Replace(" ", string.Empty).Replace("_", string.Empty).Replace("-", string.Empty).ToLowerInvariant();

        return key switch
        {
            "open" or "new" or "active" => Open,
            "acknowledged" or "acknowledge" or "ack" => Acknowledged,
            "inprogress" or "working" => InProgress,
            "resolved" or "closed" => Resolved,
            _ => null
        };
    }
}

public static class AlertDefaults
{
    public const string Prefix = "ALT-";
    public const string RulePrefix = "RUL-";

    public static readonly IReadOnlyList<string> Categories = ["Maintenance", "Operations", "IoT / Tracking", "Compliance", "SLA / Delay", "Others"];
    public const string DefaultCategory = "IoT / Tracking";

    public static readonly IReadOnlyList<string> Severities = ["Critical", "High", "Medium", "Low"];
    public const string DefaultSeverity = "High";

    public static readonly IReadOnlyList<string> RelatedTypes = ["Job Order", "Asset", "Permit", "SLA", "KPI", "Location", "Other"];

    public static readonly IReadOnlyList<string> Channels = ["In-App", "Email", "SMS", "Mobile Push", "Microsoft Teams", "Slack"];

    /// <summary>Channels that post to an incoming webhook.</summary>
    public static readonly IReadOnlyList<string> WebhookChannels = ["Microsoft Teams", "Slack"];

    /// <summary>On by default (until the client saves its settings): In-App, Email and Mobile Push.</summary>
    public static bool EnabledByDefault(string channel) => channel is "In-App" or "Email" or "Mobile Push";

    public static readonly IReadOnlyList<string> Sources = ["Manual", "Rule", "KPI"];

    /// <summary>0 = Critical … 3 = Low; unknown = 4.</summary>
    public static int Rank(string? severity)
    {
        for (var i = 0; i < Severities.Count; i++)
        {
            if (string.Equals(Severities[i], severity?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return Severities.Count;
    }

    public static string? SeverityOf(string? value) =>
        Severities.FirstOrDefault(s => string.Equals(s, value?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string? CategoryOf(string? value) =>
        Categories.FirstOrDefault(c => string.Equals(c, value?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>A channel by name (spaces / '-' ignored) or by the screen's key (app, email, sms, push, teams, slack).</summary>
    public static string? ChannelOf(string? value)
    {
        var key = value?.Trim().Replace("-", string.Empty).Replace(" ", string.Empty);

        return Channels.FirstOrDefault(c => string.Equals(c.Replace("-", string.Empty).Replace(" ", string.Empty), key, StringComparison.OrdinalIgnoreCase))
            ?? key?.ToLowerInvariant() switch
            {
                "app" or "inapp" => "In-App",
                "mail" or "email" => "Email",
                "push" or "mobile" => "Mobile Push",
                "teams" or "msteams" => "Microsoft Teams",
                _ => null
            };
    }

    /// <summary>A category for a legacy alert_type (e.g. "Temperature", "Breakdown", "SLA Breach").</summary>
    public static string LegacyCategory(string? alertType)
    {
        var t = alertType?.ToLowerInvariant() ?? string.Empty;

        if (CategoryOf(alertType) is { } exact) return exact;
        if (t.Contains("sla") || t.Contains("delay") || t.Contains("overdue")) return "SLA / Delay";
        if (t.Contains("permit") || t.Contains("complian") || t.Contains("safety")) return "Compliance";
        if (t.Contains("maint") || t.Contains("breakdown") || t.Contains("repair")) return "Maintenance";
        if (t.Contains("iot") || t.Contains("sensor") || t.Contains("temperature") || t.Contains("heat") || t.Contains("pressure") || t.Contains("humidity") || t.Contains("vibration") || t.Contains("geofence") || t.Contains("tracking")) return "IoT / Tracking";
        if (t.Contains("production") || t.Contains("operation") || t.Contains("job")) return "Operations";

        return "Others";
    }

    /// <summary>A severity for a legacy escalation_level (L1 … L4 / Level 1 … / a severity name).</summary>
    public static string LegacySeverity(string? escalationLevel)
    {
        if (SeverityOf(escalationLevel) is { } exact) return exact;

        var digit = escalationLevel?.FirstOrDefault(char.IsDigit);
        return digit switch
        {
            '1' => "Low",
            '2' => "Medium",
            '3' => "High",
            '4' or '5' => "Critical",
            _ => "Medium"
        };
    }
}
