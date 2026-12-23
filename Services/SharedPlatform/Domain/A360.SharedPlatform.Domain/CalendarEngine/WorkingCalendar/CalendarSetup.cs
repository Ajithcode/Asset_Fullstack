using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.CalendarEngine.WorkingCalendar;

/// <summary>
/// A named shift worked in a working calendar (Shift Calendar tab). For planning: the calendar's own week decides what is
/// working time. An end at or before the start runs past midnight.
/// </summary>
public sealed class CalendarShift : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("calendar_id")]
    public string CalendarId { get; set; } = null!;

    /// <summary>Local "HH:mm".</summary>
    [BsonElement("start")]
    public string Start { get; set; } = null!;

    [BsonElement("end")]
    public string End { get; set; } = null!;

    /// <summary>Monday … Sunday; none: every day.</summary>
    [BsonElement("days")]
    public List<string> Days { get; set; } = [];

    [BsonElement("headcount")]
    public int Headcount { get; set; }
}

/// <summary>A working calendar given to a site, department or team from a date (Calendar Assignments tab).</summary>
public sealed class CalendarAssignment : BaseEntity
{
    [BsonElement("calendar_id")]
    public string CalendarId { get; set; } = null!;

    [BsonElement("assigned_to")]
    public string AssignedTo { get; set; } = null!;

    /// <summary>Organization, Site, Department or Team: see <see cref="CalendarScopes"/>.</summary>
    [BsonElement("type")]
    public string Type { get; set; } = null!;

    /// <summary>"yyyy-MM-dd".</summary>
    [BsonElement("effective_from")]
    public string EffectiveFrom { get; set; } = null!;
}

/// <summary>A client's Calendar Settings tab (one per client). The default calendar is kept on the calendars themselves.</summary>
public sealed class CalendarSettings : BaseEntity
{
    [BsonElement("week_start")]
    public string WeekStart { get; set; } = "Monday";

    [BsonElement("time_zone")]
    public string? TimeZone { get; set; }

    [BsonElement("time_format")]
    public string TimeFormat { get; set; } = CalendarTimeFormats.Hours24;

    [BsonElement("fiscal_start")]
    public string FiscalStart { get; set; } = "January";

    /// <summary>New working calendars that name no holiday calendars take the active ones with public holidays.</summary>
    [BsonElement("auto_holidays")]
    public bool AutoHolidays { get; set; }
}

public static class CalendarTimeFormats
{
    public const string Hours24 = "24-hour";
    public const string Hours12 = "12-hour";
    public static readonly string[] All = [Hours24, Hours12];
}
