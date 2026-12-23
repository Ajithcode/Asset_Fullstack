using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IotEngine.EventManagement;

/// <summary>Event Management of one client: event types, who is told and how, escalation, repeats, closing and storage.</summary>
public sealed class IotEventSettings
{
    /// <summary>None: the standard types.</summary>
    [BsonElement("types")]
    [BsonIgnoreIfNull]
    public List<IotEventType>? Types { get; set; }

    [BsonElement("in_app")]
    public bool InApp { get; set; } = true;

    [BsonElement("email")]
    public bool Email { get; set; }

    [BsonElement("sms")]
    public bool Sms { get; set; }

    /// <summary>Told about events whose rule names nobody.</summary>
    [BsonElement("recipients")]
    public IotAudience Recipients { get; set; } = new();

    [BsonElement("escalation")]
    public List<IotEscalationLevel> Escalation { get; set; } = [];

    /// <summary>When escalation was switched on: events raised before aren't escalated.</summary>
    [BsonElement("escalation_from")]
    [BsonIgnoreIfNull]
    public DateTime? EscalationFrom { get; set; }

    [BsonElement("live_seconds")]
    public int LiveSeconds { get; set; } = 15;

    /// <summary>A rule breaking again on a device this soon after its event was resolved reopens that event; 0: a new one each time.</summary>
    [BsonElement("dedupe_minutes")]
    public int DedupeMinutes { get; set; }

    [BsonElement("auto_acknowledge_low")]
    public bool AutoAcknowledgeLow { get; set; }

    /// <summary>Events of AutoResolve rules close when the condition clears; off: none do.</summary>
    [BsonElement("auto_close")]
    public bool AutoClose { get; set; } = true;

    /// <summary>Resolved events move to the archive this long after they were resolved …</summary>
    [BsonElement("online_days")]
    public int OnlineDays { get; set; } = 90;

    /// <summary>… and are deleted this long after they were archived.</summary>
    [BsonElement("archive_days")]
    public int ArchiveDays { get; set; } = 1095;

    public IReadOnlyList<IotEventType> AllTypes() => Types ?? IotEventType.Standard;
}

public sealed class IotEventType
{
    [BsonElement("name")]
    public string Name { get; set; } = null!;

    /// <summary>Severity of its events when the rule doesn't say.</summary>
    [BsonElement("severity")]
    public string Severity { get; set; } = "Medium";

    public const string DeviceOffline = "Device Offline";

    public static IReadOnlyList<IotEventType> Standard =>
    [
        new() { Name = "High Temperature", Severity = "Critical" },
        new() { Name = "Geofence Breach", Severity = "High" },
        new() { Name = DeviceOffline, Severity = "High" },
        new() { Name = "Low Battery", Severity = "Medium" },
        new() { Name = "Asset Movement", Severity = "Medium" },
        new() { Name = "Vibration Alarm", Severity = "High" }
    ];
}

/// <summary>People by user, by role, and plain email addresses / phone numbers.</summary>
public sealed class IotAudience
{
    [BsonElement("users")]
    public List<string> Users { get; set; } = [];

    [BsonElement("roles")]
    public List<string> Roles { get; set; } = [];

    [BsonElement("addresses")]
    public List<string> Addresses { get; set; } = [];
}

/// <summary>An event nobody acknowledged this long after it was raised is escalated to these people.</summary>
public sealed class IotEscalationLevel
{
    [BsonElement("after_minutes")]
    public int AfterMinutes { get; set; }

    [BsonElement("notify")]
    public IotAudience Notify { get; set; } = new();
}

/// <summary>What a rule does besides raising the event.</summary>
public static class IotRuleActions
{
    public const string CreateAlert = "Create Alert";
    public const string NotifyTeam = "Notify Team";
    public const string RaiseIncident = "Raise Incident";
    public const string CreateWorkOrder = "Create Work Order";

    public static readonly string[] All = [CreateAlert, NotifyTeam, RaiseIncident, CreateWorkOrder];
}

/// <summary>Which open event of the same type a new break is counted on instead of raising another.</summary>
public static class IotCorrelations
{
    public const string Device = "Same device";
    public const string Asset = "Same asset";
    public const string Site = "Same site";

    public static readonly string[] All = [Device, Asset, Site];
}

/// <summary>An incident (raised by the platform) or a work order (by Maintenance) asked for by a rule.</summary>
public sealed class IotFollowUp
{
    /// <summary><see cref="IotRuleActions.RaiseIncident"/> or <see cref="IotRuleActions.CreateWorkOrder"/>.</summary>
    [BsonElement("action")]
    public string Action { get; set; } = null!;

    /// <summary>User the incident is assigned to.</summary>
    [BsonElement("assign_to")]
    [BsonIgnoreIfNull]
    public string? AssignTo { get; set; }

    /// <summary>Requested, Done or Failed.</summary>
    [BsonElement("status")]
    public string Status { get; set; } = IotFollowUpStatus.Requested;

    /// <summary>Number of the incident or work order.</summary>
    [BsonElement("reference")]
    [BsonIgnoreIfNull]
    public string? Reference { get; set; }

    [BsonElement("note")]
    [BsonIgnoreIfNull]
    public string? Note { get; set; }

    [BsonElement("handled_by")]
    [BsonIgnoreIfNull]
    public string? HandledBy { get; set; }

    [BsonElement("handled_at")]
    [BsonIgnoreIfNull]
    public DateTime? HandledAt { get; set; }
}

public static class IotFollowUpStatus
{
    public const string Requested = "Requested";
    public const string Done = "Done";
    public const string Failed = "Failed";
}
