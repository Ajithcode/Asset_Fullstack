using System.Globalization;
using A360.Repository.Sequences;

namespace A360.SharedPlatform.Api.CalendarEngine.Shared;

/// <summary>Record numbers from Administration › Numbering Sequences, falling back to CAL- / HOL- counters.</summary>
public sealed class CalendarNumbers(INumberingService numbering)
{
    public const string Module = "Shared Platform Services";

    private static readonly NumberingDefault Working = new("platform_calendar_working", n => $"CAL-{n:D3}");
    private static readonly NumberingDefault Holidays = new("platform_calendar_holiday", n => $"HOL-{n:D3}");

    public Task<string> WorkingAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Working Calendar", Working, clientId, cancellationToken);

    public Task<string> HolidaysAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Holiday Calendar", Holidays, clientId, cancellationToken);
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
}
