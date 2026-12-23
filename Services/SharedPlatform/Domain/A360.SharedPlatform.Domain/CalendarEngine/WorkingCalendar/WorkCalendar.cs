using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.CalendarEngine.WorkingCalendar;

/// <summary>
/// When work happens: working hours for each day of the week in a time zone, the holiday calendars whose holidays are
/// days off, and date exceptions (an extra working Saturday, a half day, a closure). A date's hours come from its
/// exception first, then a holiday (closed), then the week. One calendar per client is the default.
/// Status (BaseEntity) Active / Inactive.
/// </summary>
public sealed class WorkCalendar : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>IANA or Windows time zone id, e.g. "Asia/Kolkata", "Europe/London", "UTC".</summary>
    [BsonElement("time_zone")]
    public string TimeZone { get; set; } = "UTC";

    /// <summary>Seven entries, Monday to Sunday; a day without shifts is a day off.</summary>
    [BsonElement("week")]
    public List<WorkingDay> Week { get; set; } = [];

    /// <summary>Codes of the holiday calendars whose holidays are days off.</summary>
    [BsonElement("holiday_calendar_codes")]
    public List<string> HolidayCalendarCodes { get; set; } = [];

    [BsonElement("exceptions")]
    public List<CalendarException> Exceptions { get; set; } = [];

    /// <summary>Used when a caller names no calendar.</summary>
    [BsonElement("is_default")]
    public bool IsDefault { get; set; }

    /// <summary>Organization, Site, Department or Team: see <see cref="CalendarScopes"/>.</summary>
    [BsonElement("scope")]
    public string Scope { get; set; } = CalendarScopes.Organization;

    /// <summary>The sites / departments / teams it is for (Applicability tab); none: the whole scope.</summary>
    [BsonElement("applies_to")]
    public List<CalendarTarget> AppliesTo { get; set; } = [];

    /// <summary>Breaks within the working hours (Breaks tab); unpaid ones are not working time.</summary>
    [BsonElement("breaks")]
    public List<WorkingBreak> Breaks { get; set; } = [];

    /// <summary>
    /// Holidays of its holiday calendars that are not days off here (Linked Calendars unticked), as
    /// "{holiday calendar id}:{holiday key}": see <see cref="HolidayRef"/>.
    /// </summary>
    [BsonElement("excluded_holidays")]
    public List<string> ExcludedHolidays { get; set; } = [];

    /// <summary>Audit History tab, oldest first; kept by the engine, not the caller.</summary>
    [BsonElement("history")]
    public List<CalendarAuditEntry> History { get; set; } = [];

    public static string HolidayRef(string holidayCalendarId, string holidayKey) => $"{holidayCalendarId}:{holidayKey}";
}

/// <summary>A site, department, team … a calendar or holiday applies to; without an id, all of that kind.</summary>
public sealed class CalendarTarget
{
    /// <summary>All, Organization, Site, Department or Team.</summary>
    [BsonElement("type")]
    public string Type { get; set; } = null!;

    [BsonElement("ref_id")]
    public string? RefId { get; set; }

    [BsonElement("name")]
    public string? Name { get; set; }
}

/// <summary>A daily break, local "HH:mm"; on the listed days (none: every working day).</summary>
public sealed class WorkingBreak
{
    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("start")]
    public string Start { get; set; } = null!;

    [BsonElement("end")]
    public string End { get; set; } = null!;

    [BsonElement("days")]
    public List<string> Days { get; set; } = [];

    /// <summary>A paid break still counts as working time.</summary>
    [BsonElement("paid")]
    public bool Paid { get; set; }
}

public static class CalendarScopes
{
    public const string Organization = "Organization";
    public const string Site = "Site";
    public const string Department = "Department";
    public const string Team = "Team";
    public static readonly string[] All = [Organization, Site, Department, Team];
}

public static class CalendarTargetTypes
{
    public const string All = "All";
    public static readonly string[] Kinds = [All, CalendarScopes.Organization, CalendarScopes.Site, CalendarScopes.Department, CalendarScopes.Team];
}

public sealed class WorkingDay
{
    /// <summary>Monday … Sunday.</summary>
    [BsonElement("day")]
    public string Day { get; set; } = null!;

    [BsonElement("shifts")]
    public List<WorkingShift> Shifts { get; set; } = [];

    /// <summary>The Working toggle.</summary>
    [BsonIgnore]
    public bool Working => Shifts.Count > 0;

    /// <summary>"08:00 – 17:00" (shifts joined with ", ").</summary>
    [BsonIgnore]
    public string? Hours => Shifts.Count == 0 ? null : string.Join(", ", Shifts.Select(s => $"{s.Start} – {s.End}"));

    /// <summary>Shift time before breaks, e.g. "9h", "8h 30m".</summary>
    [BsonIgnore]
    public string? Total
    {
        get
        {
            var minutes = Shifts.Sum(s => Minutes(s.End) - Minutes(s.Start));
            return minutes <= 0 ? null : minutes % 60 == 0 ? $"{minutes / 60}h" : $"{minutes / 60}h {minutes % 60}m";
        }
    }

    private static int Minutes(string? hhmm) =>
        hhmm == "24:00" ? 1440 : TimeOnly.TryParseExact(hhmm, "HH:mm", out var t) ? t.Hour * 60 + t.Minute : 0;
}

/// <summary>Working time within one day, local time "HH:mm"; End "24:00" is midnight at the end of the day.</summary>
public sealed class WorkingShift
{
    [BsonElement("start")]
    public string Start { get; set; } = null!;

    [BsonElement("end")]
    public string End { get; set; } = null!;
}

/// <summary>A date that doesn't follow the week: its own shifts, or none (closed).</summary>
public sealed class CalendarException
{
    /// <summary>"yyyy-MM-dd".</summary>
    [BsonElement("date")]
    public string Date { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("shifts")]
    public List<WorkingShift> Shifts { get; set; } = [];
}

public static class WorkCalendarStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];
}
