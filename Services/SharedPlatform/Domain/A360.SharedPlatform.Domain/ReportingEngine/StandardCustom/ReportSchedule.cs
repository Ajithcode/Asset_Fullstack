using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.ReportingEngine.StandardCustom;

/// <summary>
/// A scheduled report (Scheduled Reports tab, builder step "Schedule &amp; Share"): a report run on a timetable, saved as
/// a file and sent to its recipients (Report Distribution) as a notification with a download link. It runs with the
/// permissions its owner had when the schedule was last saved (<see cref="Access"/>), never more.
/// Status (BaseEntity): Active or Paused.
/// </summary>
public sealed class ReportSchedule : BaseEntity
{
    /// <summary>SCH-001 (Numbering Engine).</summary>
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("report_id")]
    public string? ReportId { get; set; }

    [BsonElement("report_code")]
    public string ReportCode { get; set; } = null!;

    [BsonElement("report_name")]
    public string? ReportName { get; set; }

    [BsonElement("module")]
    public string? Module { get; set; }

    [BsonElement("parameters")]
    public Dictionary<string, string> Parameters { get; set; } = [];

    /// <summary><see cref="ScheduleFrequencies"/>.</summary>
    [BsonElement("frequency")]
    public string Frequency { get; set; } = ScheduleFrequencies.Weekly;

    /// <summary>Local time of day, "HH:mm".</summary>
    [BsonElement("time_of_day")]
    public string TimeOfDay { get; set; } = "08:00";

    /// <summary>Weekly: the days ("Monday" …).</summary>
    [BsonElement("days_of_week")]
    public List<string> DaysOfWeek { get; set; } = [];

    /// <summary>Monthly / quarterly: day of the month (1–28, or 31 for the last day).</summary>
    [BsonElement("day_of_month")]
    public int? DayOfMonth { get; set; }

    [BsonElement("time_zone")]
    public string TimeZone { get; set; } = "UTC";

    [BsonElement("starts_on")]
    public DateTime? StartsOn { get; set; }

    [BsonElement("ends_on")]
    public DateTime? EndsOn { get; set; }

    /// <summary>Data of the last N days (the report's date filter); 0 for the report's own period.</summary>
    [BsonElement("period_days")]
    public int PeriodDays { get; set; }

    /// <summary><see cref="ExportFormats"/>.</summary>
    [BsonElement("format")]
    public string Format { get; set; } = ExportFormats.Pdf;

    [BsonElement("options")]
    public ExportOptions Options { get; set; } = new();

    [BsonElement("recipients")]
    public List<ReportRecipient> Recipients { get; set; } = [];

    [BsonElement("subject")]
    public string? Subject { get; set; }

    [BsonElement("message")]
    public string? Message { get; set; }

    [BsonElement("next_run_at")]
    public DateTime? NextRunAt { get; set; }

    [BsonElement("last_run_at")]
    public DateTime? LastRunAt { get; set; }

    /// <summary>Sent, Failed or Skipped.</summary>
    [BsonElement("last_status")]
    public string? LastStatus { get; set; }

    [BsonElement("last_error")]
    public string? LastError { get; set; }

    [BsonElement("run_count")]
    public long RunCount { get; set; }

    /// <summary>A worker is running it until then (stops two instances sending twice).</summary>
    [BsonElement("locked_until")]
    public DateTime? LockedUntil { get; set; }

    [BsonElement("owner")]
    public string? Owner { get; set; }

    [BsonElement("owner_keys")]
    public List<string> OwnerKeys { get; set; } = [];

    [BsonElement("access")]
    public ReportAccessSnapshot Access { get; set; } = new();
}

/// <summary>Who receives a scheduled report: a user, everyone with a role, or a distribution list.</summary>
public sealed class ReportRecipient
{
    /// <summary><see cref="ReportRecipientTypes"/>.</summary>
    [BsonElement("type")]
    public string Type { get; set; } = ReportRecipientTypes.User;

    /// <summary>User id, role name or distribution list code.</summary>
    [BsonElement("key")]
    public string Key { get; set; } = null!;

    [BsonElement("name")]
    public string? Name { get; set; }

    [BsonElement("email")]
    public string? Email { get; set; }

    /// <summary>Added by the person themselves (Subscribe), rather than by the owner.</summary>
    [BsonElement("self_subscribed")]
    public bool SelfSubscribed { get; set; }

    [BsonElement("added_at")]
    public DateTime? AddedAt { get; set; }
}

public static class ReportRecipientTypes
{
    public const string User = "User";
    public const string Role = "Role";
    public const string List = "List";
    public static readonly string[] All = [User, Role, List];
}

public static class ScheduleFrequencies
{
    public const string Once = "Once";
    public const string Daily = "Daily";
    public const string Weekdays = "Weekdays";
    public const string Weekly = "Weekly";
    public const string Monthly = "Monthly";
    public const string Quarterly = "Quarterly";
    public static readonly string[] All = [Once, Daily, Weekdays, Weekly, Monthly, Quarterly];
}

public static class ReportScheduleStatus
{
    public const string Active = "Active";
    public const string Paused = "Paused";
    public static readonly string[] All = [Active, Paused];
}

/// <summary>
/// The permissions a person had when they saved a schedule or created an API key, kept so the report can run later
/// without them: never more than they could see then.
/// </summary>
public sealed class ReportAccessSnapshot
{
    [BsonElement("user")]
    public string? User { get; set; }

    [BsonElement("keys")]
    public List<string> Keys { get; set; } = [];

    [BsonElement("roles")]
    public List<string> Roles { get; set; } = [];

    [BsonElement("full_access")]
    public bool FullAccess { get; set; }

    [BsonElement("modules")]
    public List<ReportModuleAccess> Modules { get; set; } = [];

    [BsonElement("sites")]
    public List<string>? Sites { get; set; }

    [BsonElement("categories")]
    public List<string>? Categories { get; set; }

    [BsonElement("taken_at")]
    public DateTime TakenAt { get; set; }
}

public sealed class ReportModuleAccess
{
    [BsonElement("module")]
    public string Module { get; set; } = null!;

    [BsonElement("actions")]
    public List<string> Actions { get; set; } = [];
}

/// <summary>A named group of recipients reused by schedules (Report Distribution tab). Code DST-001.</summary>
public sealed class ReportDistributionList : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>Users and roles (not other lists).</summary>
    [BsonElement("members")]
    public List<ReportRecipient> Members { get; set; } = [];

    /// <summary>When a report was last sent to the list.</summary>
    [BsonElement("last_sent_at")]
    public DateTime? LastSentAt { get; set; }

    [BsonElement("owner")]
    public string? Owner { get; set; }

    [BsonElement("owner_keys")]
    public List<string> OwnerKeys { get; set; } = [];
}

/// <summary>One sending of a scheduled report (or "send now"): to whom, which file, and how it went. Number DLV-00001.</summary>
public sealed class ReportDelivery : BaseEntity
{
    [BsonElement("number")]
    public string Number { get; set; } = null!;

    [BsonElement("schedule_id")]
    public string? ScheduleId { get; set; }

    [BsonElement("schedule_code")]
    public string? ScheduleCode { get; set; }

    [BsonElement("schedule_name")]
    public string? ScheduleName { get; set; }

    [BsonElement("report_code")]
    public string ReportCode { get; set; } = null!;

    [BsonElement("report_name")]
    public string? ReportName { get; set; }

    [BsonElement("export_id")]
    public string? ExportId { get; set; }

    [BsonElement("export_number")]
    public string? ExportNumber { get; set; }

    [BsonElement("format")]
    public string? Format { get; set; }

    /// <summary>Resolved users ("user id") and roles ("role:name").</summary>
    [BsonElement("recipients")]
    public List<string> Recipients { get; set; } = [];

    [BsonElement("recipient_count")]
    public int RecipientCount { get; set; }

    [BsonElement("rows")]
    public int Rows { get; set; }

    /// <summary>Scheduled or Manual.</summary>
    [BsonElement("trigger")]
    public string Trigger { get; set; } = "Scheduled";

    /// <summary>Sent, Failed or Skipped.</summary>
    [BsonElement("outcome")]
    public string Outcome { get; set; } = "Sent";

    [BsonElement("error")]
    public string? Error { get; set; }

    [BsonElement("delivered_at")]
    public DateTime DeliveredAt { get; set; }
}
