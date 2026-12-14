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
}

public sealed class WorkingDay
{
    /// <summary>Monday … Sunday.</summary>
    [BsonElement("day")]
    public string Day { get; set; } = null!;

    [BsonElement("shifts")]
    public List<WorkingShift> Shifts { get; set; } = [];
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
