using System.Globalization;
using System.Text.Json.Serialization;
using A360.MasterDataManagement.Domain.ValueObjects;
using ShiftEntity = A360.MasterDataManagement.Domain.Entities.Shift;

namespace A360.MasterDataManagement.Api.Contracts;

public static class ShiftTimes
{
    public const string Format = "HH:mm";

    private const int MinutesPerDay = 24 * 60;

    // Monday first, matching how working days are stored and returned.
    private static readonly DayOfWeek[] WeekOrder =
    [
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday,
        DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday
    ];

    public static bool TryParseTime(string? value, out TimeOnly time)
    {
        return TimeOnly.TryParseExact(value?.Trim(), Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
    }

    /// <summary>Minutes from start to end; an end before the start runs past midnight. 0 when either is missing.</summary>
    public static int DurationMinutes(string? startTime, string? endTime)
    {
        if (!TryParseTime(startTime, out _) || !TryParseTime(endTime, out _))
        {
            return 0;
        }

        return DurationMinutesOf(startTime!, endTime!);
    }

    /// <summary>Minutes from midnight of a valid "HH:mm" time.</summary>
    public static int MinuteOfDay(string time)
    {
        TryParseTime(time, out var value);
        return value.Hour * 60 + value.Minute;
    }

    /// <summary>Minutes from the shift's start to the given time, counting past midnight.</summary>
    public static int MinutesAfter(string shiftStart, string time)
    {
        var minutes = MinuteOfDay(time) - MinuteOfDay(shiftStart);
        return minutes < 0 ? minutes + MinutesPerDay : minutes;
    }

    private static int DurationMinutesOf(string startTime, string endTime)
    {
        TryParseTime(startTime, out var start);
        TryParseTime(endTime, out var end);

        var minutes = (end.Hour * 60 + end.Minute) - (start.Hour * 60 + start.Minute);
        return minutes <= 0 ? minutes + MinutesPerDay : minutes;
    }

    /// <summary>Accepts full names or three-letter abbreviations in any case, e.g. "monday" or "Mon".</summary>
    public static bool TryParseDay(string? value, out DayOfWeek day)
    {
        var text = value?.Trim() ?? string.Empty;

        foreach (var candidate in WeekOrder)
        {
            var name = candidate.ToString();

            if (text.Equals(name, StringComparison.OrdinalIgnoreCase)
                || (text.Length == 3 && name.StartsWith(text, StringComparison.OrdinalIgnoreCase)))
            {
                day = candidate;
                return true;
            }
        }

        day = default;
        return false;
    }

    /// <summary>Turns valid day entries into distinct full names in Monday-to-Sunday order.</summary>
    public static List<string> NormalizeDays(IEnumerable<string>? values)
    {
        var days = (values ?? [])
            .Select(x => TryParseDay(x, out var day) ? (DayOfWeek?)day : null)
            .Where(x => x is not null)
            .Select(x => x!.Value)
            .ToHashSet();

        return WeekOrder.Where(days.Contains).Select(x => x.ToString()).ToList();
    }
}

public static class ShiftOptions
{
    public const string Regular = "Regular";
    public const string Flexible = "Flexible";
    public const string OnCall = "On Call";
    public const string Rotational = "Rotational";

    public static readonly string[] ShiftTypes = [Regular, Flexible, OnCall, Rotational];

    public static readonly string[] Colors =
        ["#1E88E5", "#FB8C00", "#8E24AA", "#43A047", "#546E7A", "#E53935", "#039BE5", "#5D6D7E", "#FBC02D", "#D81B60"];

    /// <summary>Flexible and On Call shifts may have no fixed hours.</summary>
    public static bool NeedsFixedHours(string? shiftType) =>
        PeopleOptions.Match(ShiftTypes, shiftType) is null or Regular or Rotational;
}

/// <summary>A break. Send its Id to keep an existing one; leave it out for a new one.</summary>
public sealed record ShiftBreakDto(
    string? Id,
    string? Name,
    string? StartTime,
    string? EndTime,
    bool Paid,
    int? Duration = null)
{
    /// <summary>The screens give a break as a start (which may be open) and a length in minutes.</summary>
    public string? Start { get => AssetMasterText.TrimOrNull(StartTime); init { StartTime ??= value; FromScreen = true; } }

    public int? Minutes { get => Duration; init { Duration ??= value; FromScreen = true; } }

    internal bool FromScreen { get; private init; }

    // Works out the end, and keeps the id and "paid" of a stored break with the same name.
    private ShiftBreakDto Resolved(List<ShiftBreak> stored)
    {
        if (!FromScreen)
        {
            return this;
        }

        var known = string.IsNullOrWhiteSpace(Id) ? ScreenText.Take(stored, Name, item => item.Name) : null;
        var end = ShiftTimes.TryParseTime(StartTime, out var start)
            ? start.AddMinutes(Duration ?? 0).ToString(ShiftTimes.Format, CultureInfo.InvariantCulture)
            : string.Empty;

        return this with { Id = known?.Id ?? Id, StartTime = StartTime ?? string.Empty, EndTime = end, Paid = known?.Paid ?? Paid };
    }

    public static List<ShiftBreak> ToEntities(IEnumerable<ShiftBreakDto>? breaks, string? shiftStart, IEnumerable<ShiftBreak>? existing = null)
    {
        var stored = existing?.ToList() ?? [];
        var existingIds = stored.Select(item => item.Id).ToHashSet();
        var rows = (breaks ?? []).Select(item => item.Resolved(stored)).ToList();

        var entries = rows
            .Select(item => new ShiftBreak
            {
                Id = AssetMasterText.KeepOrNewId(item.Id, existingIds),
                Name = item.Name!.Trim(),
                StartTime = item.StartTime!.Trim(),
                EndTime = item.EndTime!.Trim(),
                Duration = item.FromScreen ? item.Duration ?? 0 : ShiftTimes.DurationMinutes(item.StartTime, item.EndTime),
                Paid = item.Paid
            });

        // In the order they happen during the shift; the screens keep their own order, as a break may have no start.
        return (rows.Any(item => item.FromScreen)
            ? entries
            : entries.OrderBy(item => shiftStart is null ? ShiftTimes.MinuteOfDay(item.StartTime) : ShiftTimes.MinutesAfter(shiftStart, item.StartTime)))
            .ToList();
    }

    public static List<ShiftBreakDto> FromEntities(IEnumerable<ShiftBreak>? breaks)
    {
        return (breaks ?? [])
            .Select(item => new ShiftBreakDto(item.Id, item.Name, item.StartTime, item.EndTime, item.Paid, item.Duration))
            .ToList();
    }
}

public sealed record ShiftAssignmentsDto(
    List<MasterDataReferenceDto>? Sites,
    List<MasterDataReferenceDto>? Teams,
    List<MasterDataReferenceDto>? Technicians,
    List<MasterDataReferenceDto>? Employees)
{
    public ShiftAssignments ToEntity()
    {
        return new ShiftAssignments
        {
            Sites = PeopleContractText.References(Sites),
            Teams = PeopleContractText.References(Teams),
            Technicians = PeopleContractText.References(Technicians),
            Employees = PeopleContractText.References(Employees)
        };
    }

    public static ShiftAssignmentsDto? FromEntity(ShiftAssignments? entity)
    {
        return entity is null
            ? null
            : new ShiftAssignmentsDto(
                PeopleContractText.ReferenceDtos(entity.Sites),
                PeopleContractText.ReferenceDtos(entity.Teams),
                PeopleContractText.ReferenceDtos(entity.Technicians),
                PeopleContractText.ReferenceDtos(entity.Employees));
    }
}

public sealed record ShiftSettingsDto(
    bool AllowOvertime,
    int? MaxOvertimeMinutes,
    bool RequiresCheckIn,
    int? GracePeriodMinutes,
    int? NotifyBeforeStartMinutes,
    bool IsDefault)
{
    public ShiftSettings ToEntity()
    {
        return new ShiftSettings
        {
            AllowOvertime = AllowOvertime,
            MaxOvertimeMinutes = AllowOvertime ? MaxOvertimeMinutes : null,
            RequiresCheckIn = RequiresCheckIn,
            GracePeriodMinutes = RequiresCheckIn ? GracePeriodMinutes : null,
            NotifyBeforeStartMinutes = NotifyBeforeStartMinutes,
            IsDefault = IsDefault
        };
    }

    public static ShiftSettingsDto? FromEntity(ShiftSettings? entity)
    {
        return entity is null
            ? null
            : new ShiftSettingsDto(
                entity.AllowOvertime,
                entity.MaxOvertimeMinutes,
                entity.RequiresCheckIn,
                entity.GracePeriodMinutes,
                entity.NotifyBeforeStartMinutes,
                entity.IsDefault);
    }
}

/// <summary>
/// StartTime / EndTime are required for Regular and Rotational shifts and optional for Flexible and On Call.
/// On update, Breaks, Assignments and Settings left out (null) are kept as they are.
/// </summary>
public sealed record CreateShiftRequest(
    string? ShiftName,
    string? Code,
    string? ShiftType,
    string? ShiftTime,
    string? StartTime,
    string? EndTime,
    List<string>? WorkingDays,
    string? Color,
    string? Description,
    string? Status,
    [property: JsonConverter(typeof(CalendarDateConverter))] DateTime? EffectiveFrom,
    [property: JsonConverter(typeof(CalendarDateConverter))] DateTime? EffectiveTo,
    int? RotationDaysOn,
    int? RotationDaysOff,
    List<ShiftBreakDto>? Breaks,
    ShiftAssignmentsDto? Assignments,
    ShiftSettingsDto? Settings,
    string? CreatedBy,
    string? ClientId,
    string? TenantId) : ShiftScreenFields
{
    public ShiftEntity ToEntity()
    {
        var shift = new ShiftEntity
        {
            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : PeopleContractText.ActiveInactive(Status),
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        ShiftFields.Apply(shift, ShiftName, Code, ShiftType, ShiftTime, StartTime, EndTime, WorkingDays, Color, Description,
            EffectiveFrom, EffectiveTo, RotationDaysOn, RotationDaysOff);
        shift.Breaks = ShiftBreakDto.ToEntities(Breaks, shift.StartTime);
        shift.Assignments = (Assignments ?? new ShiftAssignmentsDto(null, null, null, null)).ToEntity();
        shift.Settings = (Settings ?? new ShiftSettingsDto(false, null, false, null, null, false)).ToEntity();

        Apply(shift);

        return shift;
    }
}

public sealed record UpdateShiftRequest(
    string? ShiftName,
    string? Code,
    string? ShiftType,
    string? ShiftTime,
    string? StartTime,
    string? EndTime,
    List<string>? WorkingDays,
    string? Color,
    string? Description,
    string? Status,
    [property: JsonConverter(typeof(CalendarDateConverter))] DateTime? EffectiveFrom,
    [property: JsonConverter(typeof(CalendarDateConverter))] DateTime? EffectiveTo,
    int? RotationDaysOn,
    int? RotationDaysOff,
    List<ShiftBreakDto>? Breaks,
    ShiftAssignmentsDto? Assignments,
    ShiftSettingsDto? Settings,
    string? UpdatedBy) : ShiftScreenFields
{
    public void ApplyTo(ShiftEntity shift)
    {
        ShiftFields.Apply(shift, ShiftName, Code, ShiftType, ShiftTime, StartTime, EndTime, WorkingDays, Color, Description,
            EffectiveFrom, EffectiveTo, RotationDaysOn, RotationDaysOff);

        if (Breaks is not null)
        {
            shift.Breaks = ShiftBreakDto.ToEntities(Breaks, shift.StartTime, shift.Breaks);
        }

        if (Assignments is not null)
        {
            shift.Assignments = Assignments.ToEntity();
        }

        if (Settings is not null)
        {
            shift.Settings = Settings.ToEntity();
        }

        shift.UpdatedBy = UpdatedBy;
        shift.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            shift.Status = PeopleContractText.ActiveInactive(Status);
        }

        Apply(shift);
    }
}

internal static class ShiftFields
{
    public static void Apply(
        ShiftEntity shift,
        string? shiftName,
        string? code,
        string? shiftType,
        string? shiftTime,
        string? startTime,
        string? endTime,
        List<string>? workingDays,
        string? color,
        string? description,
        DateTime? effectiveFrom,
        DateTime? effectiveTo,
        int? rotationDaysOn,
        int? rotationDaysOff)
    {
        var type = PeopleOptions.Match(ShiftOptions.ShiftTypes, shiftType) ?? ShiftOptions.Regular;
        var hasHours = ShiftTimes.TryParseTime(startTime, out _) && ShiftTimes.TryParseTime(endTime, out _);

        shift.ShiftName = shiftName!.Trim();
        shift.Code = code!.Trim();
        shift.ShiftType = type;
        shift.ShiftTime = AssetMasterText.TrimOrNull(shiftTime);
        shift.StartTime = hasHours ? startTime!.Trim() : null;
        shift.EndTime = hasHours ? endTime!.Trim() : null;
        shift.Duration = ShiftTimes.DurationMinutes(shift.StartTime, shift.EndTime);
        shift.WorkingDays = ShiftTimes.NormalizeDays(workingDays);
        shift.Color = AssetMasterText.TrimOrNull(color)?.ToUpperInvariant();
        shift.Description = AssetMasterText.TrimOrNull(description);
        shift.EffectiveFrom = effectiveFrom?.Date;
        shift.EffectiveTo = effectiveTo?.Date;
        shift.RotationDaysOn = type == ShiftOptions.Rotational ? rotationDaysOn : null;
        shift.RotationDaysOff = type == ShiftOptions.Rotational ? rotationDaysOff : null;
    }
}

public sealed record UpdateShiftStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record ShiftOptionsResponse(
    string[] ShiftTypes,
    string[] Colors,
    string[] WorkingDays,
    string[] Statuses);

/// <summary>
/// Duration and NetWorkingMinutes are in minutes (net = duration less unpaid breaks); DurationHours is the
/// list column. StartTime / EndTime are null for shifts without fixed hours.
/// </summary>
public sealed record ShiftResponse(
    string Id,
    string ShiftName,
    string Code,
    string ShiftType,
    string? ShiftTime,
    string? StartTime,
    string? EndTime,
    int Duration,
    double? DurationHours,
    int NetWorkingMinutes,
    IReadOnlyList<string> WorkingDays,
    string? Color,
    string? Description,
    [property: JsonConverter(typeof(CalendarDateConverter))] DateTime? EffectiveFrom,
    [property: JsonConverter(typeof(CalendarDateConverter))] DateTime? EffectiveTo,
    int? RotationDaysOn,
    int? RotationDaysOff,
    List<ShiftBreakDto> Breaks,
    ShiftAssignmentsDto? Assignments,
    int AssignedCount,
    ShiftSettingsDto? Settings,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted) : ShiftScreenFields
{
    public static ShiftResponse FromEntity(ShiftEntity shift)
    {
        var unpaidBreaks = (shift.Breaks ?? []).Where(item => !item.Paid).Sum(item => item.Duration);
        var assignments = shift.Assignments;

        var response = new ShiftResponse(
            shift.Id ?? string.Empty,
            shift.ShiftName ?? string.Empty,
            shift.Code ?? string.Empty,
            shift.ShiftType ?? ShiftOptions.Regular,
            shift.ShiftTime,
            shift.StartTime,
            shift.EndTime,
            shift.Duration,
            shift.Duration > 0 ? Math.Round(shift.Duration / 60.0, 2) : null,
            Math.Max(0, shift.Duration - unpaidBreaks),
            shift.WorkingDays ?? [],
            shift.Color,
            shift.Description,
            shift.EffectiveFrom,
            shift.EffectiveTo,
            shift.RotationDaysOn,
            shift.RotationDaysOff,
            ShiftBreakDto.FromEntities(shift.Breaks),
            ShiftAssignmentsDto.FromEntity(assignments),
            assignments is null ? 0 : assignments.Technicians.Count + assignments.Employees.Count,
            ShiftSettingsDto.FromEntity(shift.Settings),
            shift.CreatedBy,
            shift.CreatedAt,
            shift.UpdatedBy,
            shift.UpdatedAt,
            shift.ClientId,
            shift.TenantId,
            shift.Status,
            shift.IsDeleted
        );

        response.Fill(shift);

        return response;
    }
}
