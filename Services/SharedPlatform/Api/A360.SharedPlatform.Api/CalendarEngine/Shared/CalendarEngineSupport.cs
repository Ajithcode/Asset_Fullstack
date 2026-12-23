using System.Globalization;
using A360.Repository.Sequences;

namespace A360.SharedPlatform.Api.CalendarEngine.Shared;

/// <summary>Record numbers from Administration › Numbering Sequences, falling back to CAL- / HOL- counters.</summary>
public sealed class CalendarNumbers(INumberingService numbering)
{
    public const string Module = "Shared Platform Services";

    private static readonly NumberingDefault Working = new("platform_calendar_working", n => $"CAL-{n:D3}");
    private static readonly NumberingDefault Holidays = new("platform_calendar_holiday", n => $"HOL-{n:D3}");
    private static readonly NumberingDefault Shifts = new("platform_calendar_shift", n => $"SH-{n:D2}");

    public Task<string> WorkingAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Working Calendar", Working, clientId, cancellationToken);

    /// <summary>The code the next working calendar would get (e.g. CAL-009); not taken.</summary>
    public async Task<string?> NextWorkingCodeAsync(string? clientId, CancellationToken cancellationToken)
    {
        if (numbering is not NumberingService service)
        {
            return null;
        }

        var peek = await service.PeekAsync(Module, "Working Calendar", clientId, null, Working.CounterName, cancellationToken);
        return peek.NextNumber ?? Working.Format(peek.CounterValue + 1);
    }

    public Task<string> HolidaysAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Holiday Calendar", Holidays, clientId, cancellationToken);

    public Task<string> ShiftAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Calendar Shift", Shifts, clientId, cancellationToken);
}

/// <summary>What changed in a working calendar, worded for its Audit History.</summary>
public sealed record CalendarSnapshot(
    string? Name, string? Description, string? Scope, string? TimeZone, string? Status, IReadOnlyDictionary<string, string> Week, string Breaks, string AppliesTo,
    string Holidays, IReadOnlyDictionary<string, string> Exceptions)
{
    public static CalendarSnapshot Of(WorkCalendar c) => new(
        c.Name, c.Description, c.Scope, c.TimeZone, c.Status,
        c.Week.ToDictionary(d => d.Day, d => d.Hours ?? ""),
        string.Join("; ", c.Breaks.Select(b => $"{b.Name} {b.Start}–{b.End} {string.Join(",", b.Days)} {b.Paid}")),
        string.Join("; ", c.AppliesTo.Select(t => $"{t.Type} {t.RefId} {t.Name}")),
        string.Join(", ", c.HolidayCalendarCodes),
        c.Exceptions.ToDictionary(e => e.Date, e => $"{e.Name} {string.Join(", ", e.Shifts.Select(s => $"{s.Start} – {s.End}"))}"));

    /// <summary>The changes from this snapshot to <paramref name="after"/>, one line each.</summary>
    public IReadOnlyList<string> ChangesTo(CalendarSnapshot after)
    {
        var changes = new List<string>();
        if (Name != after.Name) changes.Add($"Name changed to {after.Name}");
        if (Description != after.Description) changes.Add("Description updated");
        if (Scope != after.Scope) changes.Add($"Scope changed to {after.Scope}");
        if (TimeZone != after.TimeZone) changes.Add($"Time zone changed to {after.TimeZone}");
        if (Status != after.Status) changes.Add(after.Status == WorkCalendarStatus.Active ? "Calendar activated" : "Calendar deactivated");
        foreach (var (day, hours) in after.Week)
        {
            if (Week.GetValueOrDefault(day, "") != hours) changes.Add(hours.Length == 0 ? $"{day} set to non-working" : $"{day} hours changed to {hours}");
        }

        if (Breaks != after.Breaks) changes.Add("Breaks updated");
        if (AppliesTo != after.AppliesTo) changes.Add("Applicability updated");
        if (Holidays != after.Holidays) changes.Add("Holiday calendars updated");
        foreach (var (date, text) in after.Exceptions)
        {
            if (!Exceptions.TryGetValue(date, out var old)) changes.Add($"Exception added for {date}");
            else if (old != text) changes.Add($"Exception changed for {date}");
        }

        changes.AddRange(Exceptions.Keys.Where(date => !after.Exceptions.ContainsKey(date)).Select(date => $"Exception removed for {date}"));
        return changes;
    }
}

/// <summary>Dates ("yyyy-MM-dd"), times ("HH:mm", "24:00" for the end of a day), days of the week and time zones.</summary>
public static class CalendarText
{
    public static readonly string[] Days = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];

    public static bool TryDate(string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    /// <summary>Minutes after midnight (0 – 1440).</summary>
    public static bool TryMinutes(string? text, out int minutes)
    {
        minutes = 0;
        var value = text?.Trim();
        if (value == "24:00")
        {
            minutes = 1440;
            return true;
        }

        if (!TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            return false;
        }

        minutes = time.Hour * 60 + time.Minute;
        return true;
    }

    public static string Day(DayOfWeek day) => day.ToString();

    public static string? CanonicalDay(string? text) => Days.FirstOrDefault(d => d.Equals(text?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static bool TryZone(string? id, out TimeZoneInfo zone)
    {
        zone = TimeZoneInfo.Utc;
        if (string.IsNullOrWhiteSpace(id)) return false;
        if (TimeZoneInfo.TryFindSystemTimeZoneById(id.Trim(), out var found))
        {
            zone = found;
            return true;
        }

        return false;
    }

    public static TimeZoneInfo Zone(string id) => TryZone(id, out var zone) ? zone : TimeZoneInfo.Utc;

    /// <summary>Problems with a list of shifts: each "HH:mm" to a later "HH:mm" (or "24:00"), not overlapping.</summary>
    public static List<string> CheckShifts(List<WorkingShift>? shifts, string label)
    {
        var errors = new List<string>();
        var spans = new List<(int Start, int End)>();
        if (shifts?.Count > 6) errors.Add($"{label}: at most 6 shifts a day");
        foreach (var shift in shifts ?? [])
        {
            shift.Start = shift.Start?.Trim()!;
            shift.End = shift.End?.Trim()!;
            if (!TryMinutes(shift.Start, out var start) || start == 1440 || !TryMinutes(shift.End, out var end))
                errors.Add($"{label}: times are HH:mm (an end may be 24:00)");
            else if (end <= start)
                errors.Add($"{label}: {shift.Start}–{shift.End} ends before it starts (split a night shift over two days)");
            else
                spans.Add((start, end));
        }

        var ordered = spans.OrderBy(s => s.Start).ToList();
        for (var i = 1; i < ordered.Count; i++)
        {
            if (ordered[i].Start < ordered[i - 1].End) errors.Add($"{label}: shifts overlap");
        }

        shifts?.Sort((a, b) => string.CompareOrdinal(a.Start, b.Start));
        return errors;
    }

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>"HH:mm" for minutes after midnight (1440 → "24:00").</summary>
    public static string Time(int minutes) => minutes >= 1440 ? "24:00" : $"{minutes / 60:D2}:{minutes % 60:D2}";

    /// <summary>"166h 30m", "9h", "45m".</summary>
    public static string Hours(double minutes)
    {
        var total = (int)Math.Round(minutes);
        return total < 60 ? $"{total}m" : total % 60 == 0 ? $"{total / 60}h" : $"{total / 60}h {total % 60}m";
    }

    /// <summary>The shifts with the day's unpaid breaks cut out (a break inside a shift splits it).</summary>
    public static IReadOnlyList<WorkingShift> WithoutBreaks(IReadOnlyList<WorkingShift> shifts, IReadOnlyList<WorkingBreak>? breaks, string day)
    {
        var cuts = (breaks ?? []).Where(b => !b.Paid && (b.Days.Count == 0 || b.Days.Contains(day, StringComparer.OrdinalIgnoreCase)))
            .Select(b => TryMinutes(b.Start, out var s) && TryMinutes(b.End, out var e) && e > s ? (Start: s, End: e) : (Start: 0, End: 0))
            .Where(c => c.End > c.Start).OrderBy(c => c.Start).ToList();
        if (cuts.Count == 0 || shifts.Count == 0)
        {
            return shifts;
        }

        var result = new List<WorkingShift>();
        foreach (var shift in shifts)
        {
            if (!TryMinutes(shift.Start, out var start) || !TryMinutes(shift.End, out var end)) continue;
            var cursor = start;
            foreach (var (cutStart, cutEnd) in cuts.Where(c => c.End > start && c.Start < end))
            {
                if (cutStart > cursor) result.Add(new WorkingShift { Start = Time(cursor), End = Time(cutStart) });
                cursor = Math.Max(cursor, cutEnd);
            }

            if (cursor < end) result.Add(new WorkingShift { Start = Time(cursor), End = Time(end) });
        }

        return result;
    }

    /// <summary>Problems with breaks: a name, "HH:mm" to a later "HH:mm", known days; at most 20.</summary>
    public static List<string> CheckBreaks(List<WorkingBreak>? breaks)
    {
        var errors = new List<string>();
        if (breaks?.Count > 20) errors.Add("At most 20 breaks");
        foreach (var item in breaks ?? [])
        {
            item.Name = item.Name?.Trim() ?? "";
            item.Start = item.Start?.Trim()!;
            item.End = item.End?.Trim()!;
            var label = item.Name.Length > 0 ? item.Name : "A break";
            if (item.Name.Length is 0 or > 100) errors.Add($"{label}: a name is required (at most 100 characters)");
            if (!TryMinutes(item.Start, out var start) || !TryMinutes(item.End, out var end) || end <= start)
                errors.Add($"{label}: from HH:mm to a later HH:mm");
            item.Days ??= [];
            var days = new List<string>();
            foreach (var day in item.Days)
            {
                if (CanonicalDay(day) is { } name) { if (!days.Contains(name)) days.Add(name); }
                else errors.Add($"{label}: \"{day}\" isn't a day of the week");
            }

            item.Days = days;
        }

        return errors;
    }

    /// <summary>
    /// Problems with "applies to" entries (type All, Organization, Site, Department or Team, an optional id and name);
    /// cleans them. All can't be combined with anything else.
    /// </summary>
    public static List<string> CheckTargets(List<CalendarTarget>? targets, string label)
    {
        var errors = new List<string>();
        if (targets?.Count > 200) errors.Add($"{label}: at most 200 entries");
        foreach (var target in targets ?? [])
        {
            var type = CalendarTargetTypes.Kinds.FirstOrDefault(k => k.Equals(target.Type?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (type is null) errors.Add($"{label}: \"{target.Type}\" is not one of {string.Join(", ", CalendarTargetTypes.Kinds)}");
            else target.Type = type;
            target.RefId = Clean(target.RefId);
            target.Name = Clean(target.Name);
            if (target.RefId?.Length > 100 || target.Name?.Length > 150) errors.Add($"{label}: ids are at most 100 characters, names 150");
        }

        if (targets is { Count: > 1 } && targets.Any(t => t.Type == CalendarTargetTypes.All)) errors.Add($"{label}: All can't be combined with anything else");
        return errors;
    }

    /// <summary>"All (India)", "Organization", "Site: Chennai, Pune" …</summary>
    public static string TargetsLabel(IReadOnlyList<CalendarTarget> targets, string? region) =>
        targets.Count == 0 || targets.Any(t => t.Type == CalendarTargetTypes.All)
            ? (region is null ? "All" : $"All ({region})")
            : string.Join("; ", targets.GroupBy(t => t.Type).Select(g =>
                g.Any(t => t.RefId is null && t.Name is null) ? g.Key : $"{g.Key}: {string.Join(", ", g.Select(t => t.Name ?? t.RefId))}"));
}
