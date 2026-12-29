using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class ShiftValidationExtensions
{
    private const int MaxBreaks = 10;
    private const int MaxAssignments = 1000;

    public static Dictionary<string, string[]> Validate(
        this CreateShiftRequest request)
    {
        return request.CheckScreen(ValidateFields(
            request.ShiftName, request.Code, request.ShiftType, request.StartTime, request.EndTime, request.WorkingDays,
            request.Color, request.Description, request.Status, request.EffectiveFrom, request.EffectiveTo,
            request.RotationDaysOn, request.RotationDaysOff, request.Breaks, request.Assignments, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateShiftRequest request)
    {
        return request.CheckScreen(ValidateFields(
            request.ShiftName, request.Code, request.ShiftType, request.StartTime, request.EndTime, request.WorkingDays,
            request.Color, request.Description, request.Status, request.EffectiveFrom, request.EffectiveTo,
            request.RotationDaysOn, request.RotationDaysOff, request.Breaks, request.Assignments, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateShiftStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? shiftName,
        string? code,
        string? shiftType,
        string? startTime,
        string? endTime,
        List<string>? workingDays,
        string? color,
        string? description,
        string? status,
        DateTime? effectiveFrom,
        DateTime? effectiveTo,
        int? rotationDaysOn,
        int? rotationDaysOff,
        List<ShiftBreakDto>? breaks,
        ShiftAssignmentsDto? assignments,
        ShiftSettingsDto? settings)
    {
        var errors = new Dictionary<string, string[]>();

        // Basic Information
        AssetMasterSectionValidation.Required(errors, "ShiftName", shiftName, "Shift name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);

        // Older clients send no type; those shifts are Regular.
        var type = string.IsNullOrWhiteSpace(shiftType) ? ShiftOptions.Regular : PeopleOptions.Match(ShiftOptions.ShiftTypes, shiftType);

        if (type is null)
        {
            errors["ShiftType"] = [$"Shift type must be one of: {string.Join(", ", ShiftOptions.ShiftTypes)}"];
        }

        AssetMasterSectionValidation.HexColor(errors, "Color", color, "Color");
        AssetMasterSectionValidation.Description(errors, description);
        AssetMasterSectionValidation.Status(errors, status);

        // Schedule
        var hasStart = !string.IsNullOrWhiteSpace(startTime);
        var hasEnd = !string.IsNullOrWhiteSpace(endTime);
        var needsHours = ShiftOptions.NeedsFixedHours(type);
        var startValid = ShiftTimes.TryParseTime(startTime, out var start);
        var endValid = ShiftTimes.TryParseTime(endTime, out var end);

        if ((needsHours || hasStart) && !startValid)
        {
            errors["StartTime"] = [$"Start time is required as a 24-hour time ({ShiftTimes.Format}), e.g. 06:00"];
        }

        if ((needsHours || hasEnd) && !endValid)
        {
            errors["EndTime"] = [$"End time is required as a 24-hour time ({ShiftTimes.Format}), e.g. 14:00"];
        }

        if (startValid && endValid && start == end)
        {
            errors["EndTime"] = ["End time must be different from the start time"];
        }

        var invalidDays = (workingDays ?? [])
            .Where(x => !ShiftTimes.TryParseDay(x, out _))
            .ToList();

        if (invalidDays.Count > 0)
        {
            errors["WorkingDays"] =
                [$"Unknown working day(s): {string.Join(", ", invalidDays)}. Use day names such as Monday or Mon"];
        }

        if (effectiveFrom is { } from && effectiveTo is { } to && to.Date < from.Date)
        {
            errors["EffectiveTo"] = ["Effective to cannot be before effective from"];
        }

        if (type == ShiftOptions.Rotational)
        {
            if (rotationDaysOn is null or < 1 or > 60)
            {
                errors["RotationDaysOn"] = ["Days on is required for a rotational shift (1 to 60)"];
            }

            if (rotationDaysOff is null or < 0 or > 60)
            {
                errors["RotationDaysOff"] = ["Days off is required for a rotational shift (0 to 60)"];
            }
        }

        // Breaks
        if (breaks is not null)
        {
            ValidateBreaks(errors, breaks, startValid && endValid ? startTime!.Trim() : null, startValid && endValid ? ShiftTimes.DurationMinutes(startTime, endTime) : null);
        }

        // Assignments: every entry is a record in this service, so it is picked by id.
        if (assignments is not null)
        {
            AssignmentList(errors, "Assignments.Sites", assignments.Sites, "site");
            AssignmentList(errors, "Assignments.Teams", assignments.Teams, "team");
            AssignmentList(errors, "Assignments.Technicians", assignments.Technicians, "technician");
            AssignmentList(errors, "Assignments.Employees", assignments.Employees, "employee");
        }

        // Settings
        if (settings is not null)
        {
            if (settings.AllowOvertime && settings.MaxOvertimeMinutes is < 1 or > 720)
            {
                errors["Settings.MaxOvertimeMinutes"] = ["Maximum overtime must be between 1 and 720 minutes"];
            }

            if (settings.RequiresCheckIn && settings.GracePeriodMinutes is < 0 or > 240)
            {
                errors["Settings.GracePeriodMinutes"] = ["Grace period must be between 0 and 240 minutes"];
            }

            if (settings.NotifyBeforeStartMinutes is < 0 or > 1440)
            {
                errors["Settings.NotifyBeforeStartMinutes"] = ["Reminder must be between 0 and 1440 minutes before the start"];
            }
        }

        return errors;
    }

    /// <summary>
    /// Each break needs a name and valid times. With fixed shift hours a break must sit inside the shift
    /// (counting past midnight); breaks may not overlap.
    /// </summary>
    private static void ValidateBreaks(Dictionary<string, string[]> errors, List<ShiftBreakDto> breaks, string? shiftStart, int? shiftMinutes)
    {
        if (breaks.Count > MaxBreaks)
        {
            errors["Breaks"] = [$"A shift can have at most {MaxBreaks} breaks"];
            return;
        }

        var spans = new List<(int Start, int End, string Name)>();

        for (var i = 0; i < breaks.Count; i++)
        {
            var item = breaks[i];
            var prefix = $"Breaks[{i}]";

            if (item is null)
            {
                errors[prefix] = ["Break is required"];
                continue;
            }

            AssetMasterSectionValidation.Required(errors, $"{prefix}.Name", item.Name, "Break name", 100);

            // The screens ask for a name and a length; the start is optional and can lie anywhere.
            if (item.FromScreen)
            {
                if (item.Duration is null or < 1 or > 1439)
                {
                    errors[$"{prefix}.Minutes"] = ["Break length must be between 1 and 1439 minutes"];
                }

                if (!string.IsNullOrWhiteSpace(item.StartTime) && !ShiftTimes.TryParseTime(item.StartTime, out _))
                {
                    errors[$"{prefix}.Start"] = [$"Break start must be a 24-hour time ({ShiftTimes.Format})"];
                }

                continue;
            }

            var startValid = ShiftTimes.TryParseTime(item.StartTime, out var start);
            var endValid = ShiftTimes.TryParseTime(item.EndTime, out var end);

            if (!startValid)
            {
                errors[$"{prefix}.StartTime"] = [$"Break start is required as a 24-hour time ({ShiftTimes.Format})"];
            }

            if (!endValid)
            {
                errors[$"{prefix}.EndTime"] = [$"Break end is required as a 24-hour time ({ShiftTimes.Format})"];
            }

            if (!startValid || !endValid)
            {
                continue;
            }

            if (start == end)
            {
                errors[$"{prefix}.EndTime"] = ["Break end must be different from its start"];
                continue;
            }

            int spanStart, spanEnd;

            if (shiftStart is not null && shiftMinutes is { } length)
            {
                spanStart = ShiftTimes.MinutesAfter(shiftStart, item.StartTime!);
                spanEnd = ShiftTimes.MinutesAfter(shiftStart, item.EndTime!);

                if (spanEnd == 0)
                {
                    spanEnd = 24 * 60;
                }

                if (spanStart >= length || spanEnd > length || spanEnd <= spanStart)
                {
                    errors[$"{prefix}.StartTime"] = ["Break must fall within the shift's start and end time"];
                    continue;
                }
            }
            else
            {
                spanStart = ShiftTimes.MinuteOfDay(item.StartTime!);
                spanEnd = spanStart + ShiftTimes.DurationMinutes(item.StartTime, item.EndTime);
            }

            var overlap = spans.FirstOrDefault(span => spanStart < span.End && span.Start < spanEnd);

            if (overlap.Name is not null)
            {
                errors[$"{prefix}.StartTime"] = [$"Break overlaps '{overlap.Name}'"];
                continue;
            }

            spans.Add((spanStart, spanEnd, item.Name?.Trim() ?? string.Empty));
        }

        if (shiftMinutes is { } total && spans.Sum(span => span.End - span.Start) >= total)
        {
            errors["Breaks"] = ["Breaks cannot take up the whole shift"];
        }
    }

    private static void AssignmentList(Dictionary<string, string[]> errors, string field, List<MasterDataReferenceDto>? list, string label)
    {
        if (list is null)
        {
            return;
        }

        if (list.Count > MaxAssignments)
        {
            errors[field] = [$"At most {MaxAssignments} entries"];
        }
        else if (list.Any(entry => entry is null || string.IsNullOrWhiteSpace(entry.Id)))
        {
            errors[field] = [$"Every entry needs a {label} id"];
        }
    }
}
