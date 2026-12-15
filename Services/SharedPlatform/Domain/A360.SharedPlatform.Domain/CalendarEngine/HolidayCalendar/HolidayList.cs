using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.CalendarEngine.HolidayCalendar;

/// <summary>
/// A list of holidays (national, regional, company …) that working calendars take as days off. A holiday is on one
/// date, or every year on the same day, and may last several days. Optional holidays are shown but don't close a day.
/// Status (BaseEntity) Active / Inactive; an inactive list closes no days.
/// </summary>
public sealed class HolidayList : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>Country or region it is for, e.g. "IN-TN" (free text).</summary>
    [BsonElement("region")]
    public string? Region { get; set; }

    [BsonElement("holidays")]
    public List<Holiday> Holidays { get; set; } = [];
}

public sealed class Holiday
{
    /// <summary>Stable id within the list.</summary>
    [BsonElement("key")]
    public string Key { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    /// <summary>"yyyy-MM-dd": the (first) day; for a yearly holiday, the year it starts from.</summary>
    [BsonElement("date")]
    public string Date { get; set; } = null!;

    /// <summary>Days it lasts (1 or more).</summary>
    [BsonElement("days")]
    public int Days { get; set; } = 1;

    /// <summary>Every year on the same month and day, from <see cref="Date"/>'s year on.</summary>
    [BsonElement("recurs_annually")]
    public bool RecursAnnually { get; set; }

    /// <summary>Public, Company or Optional: see <see cref="HolidayTypes"/>.</summary>
    [BsonElement("type")]
    public string Type { get; set; } = HolidayTypes.Public;

    /// <summary>Active or Cancelled (a cancelled holiday is listed but closes no day).</summary>
    [BsonElement("status")]
    public string Status { get; set; } = HolidayStatus.Active;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>All (the whole region), the organization, or sites / departments / teams.</summary>
    [BsonElement("applicable_to")]
    public List<CalendarTarget> ApplicableTo { get; set; } = [];

    [BsonElement("history")]
    public List<CalendarAuditEntry> History { get; set; } = [];

    /// <summary>A day it closes in working calendars: active and not optional.</summary>
    [BsonIgnore]
    public bool ClosesDay => Status != HolidayStatus.Cancelled && Type != HolidayTypes.Optional;
}

public sealed class CalendarAuditEntry
{
    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("action")]
    public string Action { get; set; } = null!;

    [BsonElement("by")]
    public string By { get; set; } = null!;

    [BsonElement("remarks")]
    public string? Remarks { get; set; }
}

public static class HolidayStatus
{
    public const string Active = "Active";
    public const string Cancelled = "Cancelled";
    public static readonly string[] All = [Active, Cancelled];
}

public static class HolidayTypes
{
    public const string Public = "Public";
    public const string Organization = "Organization";

    /// <summary>The former name of <see cref="Organization"/> (still closes the day).</summary>
    public const string Company = "Company";

    /// <summary>Listed, but the day stays a working day.</summary>
    public const string Optional = "Optional";

    public static readonly string[] All = [Public, Organization, Optional];

    /// <summary>The type for "public holiday", "organization", "company", "optional holiday" …; null when unknown.</summary>
    public static string? Of(string? text)
    {
        var value = text?.Trim().ToLowerInvariant().Replace(" holiday", "");
        return value switch
        {
            "public" => Public,
            "organization" or "organisation" or "company" => Organization,
            "optional" => Optional,
            _ => null
        };
    }
}

public static class HolidayListStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];
}
