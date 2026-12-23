using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.NotificationEngine.EventBased;

/// <summary>
/// Schedule-Based tab: a notification that goes out by the clock instead of an event. Status (BaseEntity) Active or Paused.
/// Times are the client's local time.
/// </summary>
public sealed class NotificationSchedule : BaseEntity
{
    /// <summary>"SCH-001".</summary>
    [BsonElement("number")]
    public string Number { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("module")]
    public string Module { get; set; } = null!;

    /// <summary>Daily, Weekly or Monthly.</summary>
    [BsonElement("frequency")]
    public string Frequency { get; set; } = NotificationScheduleFrequencies.Daily;

    /// <summary>"08:00".</summary>
    [BsonElement("time")]
    public string Time { get; set; } = "08:00";

    /// <summary>Weekly: "Monday" … "Sunday".</summary>
    [BsonElement("day_of_week")]
    public string? DayOfWeek { get; set; }

    /// <summary>Monthly: 1 to 28.</summary>
    [BsonElement("day_of_month")]
    public int? DayOfMonth { get; set; }

    [BsonElement("channels")]
    public List<string> Channels { get; set; } = [];

    /// <summary>As typed: recipient groups, users, roles, email addresses or phone numbers.</summary>
    [BsonElement("recipients")]
    public List<string> Recipients { get; set; } = [];

    /// <summary>Wording; none: the schedule's name and <see cref="Message"/>.</summary>
    [BsonElement("template_code")]
    public string? TemplateCode { get; set; }

    [BsonElement("message")]
    public string? Message { get; set; }

    /// <summary>UTC; none while paused.</summary>
    [BsonElement("next_run_at")]
    public DateTime? NextRunAt { get; set; }

    [BsonElement("last_run_at")]
    public DateTime? LastRunAt { get; set; }

    [BsonElement("run_count")]
    public long RunCount { get; set; }

    [BsonElement("last_result")]
    public string? LastResult { get; set; }
}

public static class NotificationScheduleFrequencies
{
    public const string Daily = "Daily";
    public const string Weekly = "Weekly";
    public const string Monthly = "Monthly";

    public static readonly string[] All = [Daily, Weekly, Monthly];
}

public static class NotificationScheduleStatus
{
    public const string Active = "Active";
    public const string Paused = "Paused";

    public static readonly string[] All = [Active, Paused];
}
