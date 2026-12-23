using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.SlaEngine.SlaDefinition;

/// <summary>
/// A client's SLA setup (one per client): the default targets per priority (SLA Rules &amp; Targets tab), the escalation
/// matrix (Escalation Matrix tab) and the SLA's own business hours and holidays (SLA Calendar tab). Nothing here has an
/// effect until it is saved.
/// </summary>
public sealed class SlaSetup : BaseEntity
{
    /// <summary>Stands for these business hours where an SLA or a clock names its working calendar (no such code can be made in the Calendar Engine).</summary>
    public const string CalendarCode = "SLA calendar";

    /// <summary>None until first saved. Once saved, a record no SLA covers is timed by the targets of its priority.</summary>
    [BsonElement("targets")]
    public List<SlaPriorityTarget> Targets { get; set; } = [];

    /// <summary>Lowest trigger first, numbered from 1.</summary>
    [BsonElement("escalation")]
    public List<SlaEscalationLevel> Escalation { get; set; } = [];

    /// <summary>Monday to Sunday; none until first saved.</summary>
    [BsonElement("week")]
    public List<SlaWorkDay> Week { get; set; } = [];

    [BsonElement("holidays")]
    public List<SlaHoliday> Holidays { get; set; } = [];

    /// <summary>SLAs without a working calendar of their own count only these business hours (off: every hour).</summary>
    [BsonElement("pause_outside_hours")]
    public bool PauseOutsideHours { get; set; }

    /// <summary>The time zone the business hours are in.</summary>
    [BsonElement("time_zone")]
    public string? TimeZone { get; set; }

    public SlaPriorityTarget? TargetFor(string? priority) =>
        Targets.FirstOrDefault(t => t.Priority.Equals(priority?.Trim(), StringComparison.OrdinalIgnoreCase));
}

public sealed class SlaPriorityTarget
{
    [BsonElement("priority")]
    public string Priority { get; set; } = null!;

    [BsonElement("response_minutes")]
    public int ResponseMinutes { get; set; }

    [BsonElement("resolution_minutes")]
    public int ResolutionMinutes { get; set; }

    /// <summary>Share of a target's time after which it is At Risk, for SLAs that don't say.</summary>
    [BsonElement("at_risk_percent")]
    public int AtRiskPercent { get; set; }

    /// <summary>Off: the clock keeps running while the module says the record is on hold.</summary>
    [BsonElement("pause_on_hold")]
    public bool PauseOnHold { get; set; } = true;
}

public sealed class SlaEscalationLevel
{
    [BsonElement("level")]
    public int Level { get; set; }

    /// <summary>Percent of the target's time gone (100: when it is breached).</summary>
    [BsonElement("trigger")]
    public int Trigger { get; set; }

    /// <summary>A role, or <see cref="Assignees"/>.</summary>
    [BsonElement("notify")]
    public string Notify { get; set; } = null!;

    /// <summary>See <see cref="SlaEscalationChannels"/>.</summary>
    [BsonElement("channel")]
    public string Channel { get; set; } = SlaEscalationChannels.Email;

    [BsonElement("action")]
    public string Action { get; set; } = null!;

    /// <summary>Whoever the record is assigned to, rather than a role.</summary>
    public const string Assignees = "Assigned Technician";
}

public static class SlaEscalationChannels
{
    public const string Email = "Email";
    public const string EmailInApp = "Email + In-app";
    public const string EmailSms = "Email + SMS";
    public const string Sms = "SMS";
    public const string InApp = "In-app";
    public static readonly string[] All = [Email, EmailInApp, EmailSms, Sms, InApp];
}

public sealed class SlaWorkDay
{
    /// <summary>Monday … Sunday.</summary>
    [BsonElement("day")]
    public string Day { get; set; } = null!;

    [BsonElement("working")]
    public bool Working { get; set; }

    /// <summary>Local "HH:mm".</summary>
    [BsonElement("start")]
    public string Start { get; set; } = null!;

    [BsonElement("end")]
    public string End { get; set; } = null!;
}

public sealed class SlaHoliday
{
    /// <summary>"yyyy-MM-dd".</summary>
    [BsonElement("date")]
    public string Date { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;
}
