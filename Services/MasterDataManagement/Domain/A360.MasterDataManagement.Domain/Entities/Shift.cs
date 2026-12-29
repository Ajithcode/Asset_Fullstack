using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;
using A360.MasterDataManagement.Domain.ValueObjects;

namespace A360.MasterDataManagement.Domain.Entities;

public class Shift : BaseEntity
{
    [BsonElement("shift_name")]
    public string ShiftName { get; set; } = null!;

    [BsonElement("code")]
    public string Code { get; set; } = null!;

    // A label for the part of the day, e.g. "Morning" or "Night".
    [BsonElement("shift_time")]
    public string? ShiftTime { get; set; }

    // Regular, Flexible, On Call, Rotational. Older records have none and count as Regular.
    [BsonElement("shift_type")]
    public string? ShiftType { get; set; }

    // 24-hour "HH:mm". An end time before the start time means the shift runs past midnight.
    // Empty for Flexible and On Call shifts, which have no fixed hours.
    [BsonElement("start_time")]
    public string? StartTime { get; set; }

    [BsonElement("end_time")]
    public string? EndTime { get; set; }

    // Minutes from start to end, worked out from the times.
    [BsonElement("duration")]
    public int Duration { get; set; }

    // Full day names, Monday first, e.g. ["Monday", "Tuesday"].
    [BsonElement("working_days")]
    public List<string> WorkingDays { get; set; } = [];

    // Hex colour used to show the shift, e.g. "#1565C0".
    [BsonElement("color")]
    public string? Color { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("effective_from")]
    public DateTime? EffectiveFrom { get; set; }

    [BsonElement("effective_to")]
    public DateTime? EffectiveTo { get; set; }

    // Rotational shifts: days on, then days off, repeating.
    [BsonElement("rotation_days_on")]
    public int? RotationDaysOn { get; set; }

    [BsonElement("rotation_days_off")]
    public int? RotationDaysOff { get; set; }

    [BsonElement("breaks")]
    public List<ShiftBreak> Breaks { get; set; } = [];

    [BsonElement("assignments")]
    public ShiftAssignments? Assignments { get; set; }

    [BsonElement("settings")]
    public ShiftSettings? Settings { get; set; }

    [BsonElement("rotation_pattern")]
    public string? RotationPattern { get; set; }

    [BsonElement("night_allowance")]
    public bool NightAllowance { get; set; }
}
