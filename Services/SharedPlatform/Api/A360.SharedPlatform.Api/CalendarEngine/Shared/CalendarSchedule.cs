namespace A360.SharedPlatform.Api.CalendarEngine.Shared;

/// <summary>A holiday on a given date (from which list), including optional ones that don't close the day.</summary>
public sealed record HolidayOnDate(string Name, string Type, string ListCode, bool ClosesDay);

/// <summary>One date of a working calendar: its local working shifts and why.</summary>
/// <param name="Source">Week, Holiday or Exception.</param>
public sealed record CalendarDay(
    DateOnly Date, string DayOfWeek, bool IsWorkingDay, IReadOnlyList<WorkingShift> Shifts, double WorkingMinutes, string Source, string? Reason,
    IReadOnlyList<HolidayOnDate> Holidays);

/// <summary>A span of working time in UTC.</summary>
public readonly record struct WorkingInterval(DateTime Start, DateTime End);

/// <summary>
/// A working calendar with its holidays, ready for arithmetic: the working shifts of any date, whether an instant is
/// working time, adding working minutes to an instant and counting the working minutes between two instants.
/// Local shift times are turned into UTC in the calendar's time zone (a time skipped by a clock change moves to the
/// first valid minute after it). Pure: nothing is read or saved.
/// </summary>
public sealed class CalendarSchedule
{
    /// <summary>How far ahead (or back) the arithmetic looks for working time before giving up.</summary>
    public const int MaxDays = 3700;

    private readonly WorkCalendar _calendar;
    private readonly IReadOnlyList<HolidayList> _holidays;
    private readonly Dictionary<string, WorkingDay> _week;
    private readonly Dictionary<DateOnly, CalendarException> _exceptions;
    private readonly Dictionary<DateOnly, CalendarDay> _days = [];

    public CalendarSchedule(WorkCalendar calendar, IEnumerable<HolidayList> holidays)
    {
        _calendar = calendar;
        _holidays = holidays.Where(h => h.Status != HolidayListStatus.Inactive && !h.IsDeleted).ToList();
        Zone = CalendarText.Zone(calendar.TimeZone);
        _week = calendar.Week.Where(d => CalendarText.CanonicalDay(d.Day) is not null)
            .GroupBy(d => CalendarText.CanonicalDay(d.Day)!).ToDictionary(g => g.Key, g => g.First());
        _exceptions = calendar.Exceptions.Where(e => CalendarText.TryDate(e.Date, out _))
            .GroupBy(e => DateOnly.ParseExact(e.Date, "yyyy-MM-dd")).ToDictionary(g => g.Key, g => g.First());
        HasWorkingTime = _week.Values.Any(d => d.Shifts.Count > 0) || _exceptions.Values.Any(e => e.Shifts.Count > 0);
    }

    public TimeZoneInfo Zone { get; }

    public string Code => _calendar.Code;

    /// <summary>False for a calendar with no working shift anywhere: nothing can be added to it.</summary>
    public bool HasWorkingTime { get; }

    public CalendarDay Day(DateOnly date)
    {
        if (_days.TryGetValue(date, out var cached))
        {
            return cached;
        }

        var holidays = HolidaysOn(date);
        IReadOnlyList<WorkingShift> shifts;
        string source;
        string? reason;
        if (_exceptions.TryGetValue(date, out var exception))
        {
            (shifts, source, reason) = (exception.Shifts, "Exception", exception.Name);
        }
        else if (holidays.FirstOrDefault(h => h.ClosesDay) is { } holiday)
        {
            (shifts, source, reason) = ([], "Holiday", holiday.Name);
        }
        else
        {
            var weekday = CalendarText.Day(date.DayOfWeek);
            (shifts, source, reason) = (CalendarText.WithoutBreaks(_week.TryGetValue(weekday, out var day) ? day.Shifts : [], _calendar.Breaks, weekday), "Week", null);
        }

        var minutes = shifts.Sum(s => CalendarText.TryMinutes(s.Start, out var a) && CalendarText.TryMinutes(s.End, out var b) ? b - a : 0);
        var result = new CalendarDay(date, CalendarText.Day(date.DayOfWeek), minutes > 0, shifts, minutes, source, reason, holidays);
        if (_days.Count > 20000) _days.Clear();
        _days[date] = result;
        return result;
    }

    /// <summary>The date's working time in UTC, in order.</summary>
    public IEnumerable<WorkingInterval> Intervals(DateOnly date)
    {
        foreach (var shift in Day(date).Shifts)
        {
            if (!CalendarText.TryMinutes(shift.Start, out var start) || !CalendarText.TryMinutes(shift.End, out var end) || end <= start)
            {
                continue;
            }

            var midnight = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
            var from = ToUtc(midnight.AddMinutes(start));
            var to = ToUtc(midnight.AddMinutes(end));
            if (to > from)
            {
                yield return new WorkingInterval(from, to);
            }
        }
    }

    public DateOnly LocalDate(DateTime utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(Utc(utc), Zone));

    public bool IsWorkingTime(DateTime utc)
    {
        var at = Utc(utc);
        var date = LocalDate(at);
        return Intervals(date).Any(i => i.Start <= at && at < i.End);
    }

    /// <summary>The first working instant at or after <paramref name="utc"/>; null when none within <see cref="MaxDays"/>.</summary>
    public DateTime? NextWorkingTime(DateTime utc)
    {
        var at = Utc(utc);
        var date = LocalDate(at).AddDays(-1);  // a shift of the previous local day can still be running
        for (var i = 0; i <= MaxDays; i++, date = date.AddDays(1))
        {
            foreach (var interval in Intervals(date))
            {
                if (interval.End > at) return interval.Start > at ? interval.Start : at;
            }
        }

        return null;
    }

    /// <summary>The instant <paramref name="minutes"/> of working time after <paramref name="startUtc"/> (0: the start itself).</summary>
    public DateTime AddWorkingMinutes(DateTime startUtc, double minutes)
    {
        var at = Utc(startUtc);
        if (minutes <= 0) return at;
        if (!HasWorkingTime) throw PlatformException.Conflict($"Calendar {Code} has no working hours.");

        var left = TimeSpan.FromMinutes(minutes);
        var date = LocalDate(at).AddDays(-1);
        for (var i = 0; i <= MaxDays; i++, date = date.AddDays(1))
        {
            foreach (var interval in Intervals(date))
            {
                if (interval.End <= at) continue;
                var from = interval.Start > at ? interval.Start : at;
                var available = interval.End - from;
                if (available >= left) return from + left;
                left -= available;
                at = interval.End;
            }
        }

        throw PlatformException.Conflict($"Calendar {Code} has too little working time to add {minutes:0} minutes.");
    }

    /// <summary>Working minutes between two instants (negative when <paramref name="toUtc"/> is earlier).</summary>
    public double WorkingMinutesBetween(DateTime fromUtc, DateTime toUtc)
    {
        var from = Utc(fromUtc);
        var to = Utc(toUtc);
        if (to < from) return -WorkingMinutesBetween(to, from);
        if ((to - from).TotalDays > MaxDays) throw PlatformException.Invalid($"At most {MaxDays} days apart.");

        var total = TimeSpan.Zero;
        for (var date = LocalDate(from).AddDays(-1); date <= LocalDate(to); date = date.AddDays(1))
        {
            foreach (var interval in Intervals(date))
            {
                var start = interval.Start > from ? interval.Start : from;
                var end = interval.End < to ? interval.End : to;
                if (end > start) total += end - start;
            }
        }

        return Math.Round(total.TotalMinutes, 2);
    }

    /// <summary>Holidays of the active lists on a date (a yearly one from its first year on, a long one on each of its days).</summary>
    public IReadOnlyList<HolidayOnDate> HolidaysOn(DateOnly date)
    {
        var found = new List<HolidayOnDate>();
        foreach (var list in _holidays)
        {
            foreach (var holiday in list.Holidays)
            {
                if (holiday.Status != HolidayStatus.Cancelled && Covers(holiday, date)
                    && !_calendar.ExcludedHolidays.Contains(WorkCalendar.HolidayRef(list.Id, holiday.Key)))
                {
                    found.Add(new HolidayOnDate(holiday.Name, holiday.Type, list.Code, holiday.ClosesDay));
                }
            }
        }

        return found;
    }

    public static bool Covers(Holiday holiday, DateOnly date)
    {
        if (!CalendarText.TryDate(holiday.Date, out var first)) return false;
        var days = Math.Max(1, holiday.Days);
        if (!holiday.RecursAnnually)
        {
            return date >= first && date <= first.AddDays(days - 1);
        }

        for (var year = date.Year - 1; year <= date.Year; year++)  // one starting late last year may run into this one
        {
            if (year < first.Year || first.Day > DateTime.DaysInMonth(year, first.Month)) continue;  // 29 Feb only in leap years
            var start = new DateOnly(year, first.Month, first.Day);
            if (date >= start && date <= start.AddDays(days - 1)) return true;
        }

        return false;
    }

    private DateTime ToUtc(DateTime local)
    {
        for (var i = 0; i < 8 && Zone.IsInvalidTime(local); i++)
        {
            local = local.AddMinutes(15);  // skipped by a clock change
        }

        return TimeZoneInfo.ConvertTimeToUtc(local, Zone);
    }

    private static DateTime Utc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
