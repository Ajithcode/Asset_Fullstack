using System.Globalization;
using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Domain.Entities;

namespace A360.MovementCustody.Api.Reservations;

/// <summary>Periods, durations, local days and statuses of reservations.</summary>
public static class ReservationPlanner
{
    public const int MaxInterval = 30;

    /// <summary>
    /// The reserved periods: From–To, repeated by the recurrence. Errors are added for a recurrence that is
    /// incomplete, has too many occurrences, or whose occurrences overlap.
    /// </summary>
    public static List<ReservationPeriod> BuildPeriods(
        DateTime from, DateTime to, ReservationRecurrence? recurrence, ReservationSettings settings, Dictionary<string, string[]> errors)
    {
        var periods = new List<ReservationPeriod> { new() { Start = from, End = to } };
        if (recurrence is null)
        {
            return periods;
        }

        var maxOccurrences = Math.Max(1, settings.MaxOccurrences);
        if (recurrence.Occurrences is > 0 && recurrence.Occurrences > maxOccurrences)
        {
            errors["Recurrence.Occurrences"] = [$"A recurring reservation can have at most {maxOccurrences} occurrences"];
            return periods;
        }

        var limit = recurrence.Occurrences ?? maxOccurrences + 1;
        for (var index = 1; index < limit; index++)
        {
            var start = Shift(from, recurrence, index);
            if (recurrence.Until is { } until && start.Date > until.Date)
            {
                break;
            }

            periods.Add(new ReservationPeriod { Start = start, End = Shift(to, recurrence, index) });
        }

        if (periods.Count > maxOccurrences)
        {
            errors["Recurrence.Until"] = [$"A recurring reservation can have at most {maxOccurrences} occurrences; choose an earlier end"];
        }
        else if (periods.Count > 1 && periods[1].Start < periods[0].End)
        {
            errors["Recurrence"] = ["The occurrences overlap: the period is longer than the time between two occurrences"];
        }

        return periods;
    }

    /// <summary>A trimmed recurrence, or null when none was asked for. Errors are added for an invalid one.</summary>
    public static ReservationRecurrence? CleanRecurrence(ReservationRecurrenceRequest? request, DateTime? from, Dictionary<string, string[]> errors)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Pattern))
        {
            return null;
        }

        var pattern = ReservationRecurrencePatterns.All.FirstOrDefault(value =>
            string.Equals(value, request.Pattern.Trim(), StringComparison.OrdinalIgnoreCase));
        if (pattern is null)
        {
            errors["Recurrence.Pattern"] = [$"Pattern must be one of: {string.Join(", ", ReservationRecurrencePatterns.All)}"];
            return null;
        }

        var interval = request.Interval ?? 1;
        if (interval < 1 || interval > MaxInterval)
        {
            errors["Recurrence.Interval"] = [$"Interval must be between 1 and {MaxInterval}"];
        }

        if (request.Occurrences is null && request.Until is null)
        {
            errors["Recurrence.Occurrences"] = ["Give the number of occurrences or the Until date"];
        }
        else if (request.Occurrences is < 2)
        {
            errors["Recurrence.Occurrences"] = ["A recurring reservation has at least 2 occurrences"];
        }
        else if (request.Until is { } until && from is { } start && until.Date <= start.Date)
        {
            errors["Recurrence.Until"] = ["Until must be after the first day"];
        }

        return new ReservationRecurrence
        {
            Pattern = pattern,
            Interval = interval,
            Occurrences = request.Occurrences,
            Until = request.Until
        };
    }

    private static DateTime Shift(DateTime value, ReservationRecurrence recurrence, int index) => recurrence.Pattern switch
    {
        ReservationRecurrencePatterns.Daily => value.AddDays(index * recurrence.Interval),
        ReservationRecurrencePatterns.Weekly => value.AddDays(7 * index * recurrence.Interval),
        _ => value.AddMonths(index * recurrence.Interval)
    };

    /// <summary>"8 Hours", "1 Day 8.5 Hours", "3 Days".</summary>
    public static string DurationLabel(TimeSpan span)
    {
        var days = (int)Math.Floor(span.TotalDays);
        var hours = Math.Round(span.TotalHours - days * 24, 1);
        if (hours >= 24)
        {
            days++;
            hours = 0;
        }

        var parts = new List<string>();
        if (days > 0)
        {
            parts.Add(days == 1 ? "1 Day" : $"{days} Days");
        }

        if (hours > 0 || days == 0)
        {
            var text = hours.ToString("0.#", CultureInfo.InvariantCulture);
            parts.Add(hours == 1 ? "1 Hour" : $"{text} Hours");
        }

        return string.Join(" ", parts);
    }

    /// <summary>"4 Days 18 Hours", whole hours.</summary>
    public static string OverdueLabel(TimeSpan span)
    {
        var totalHours = (int)Math.Floor(span.TotalHours);
        var days = totalHours / 24;
        var hours = totalHours % 24;
        if (days == 0)
        {
            return totalHours == 0 ? $"{Math.Max(1, (int)span.TotalMinutes)} Minutes" : hours == 1 ? "1 Hour" : $"{hours} Hours";
        }

        return $"{(days == 1 ? "1 Day" : $"{days} Days")} {(hours == 1 ? "1 Hour" : $"{hours} Hours")}";
    }

    /// <summary>The period under way, else the next one; null when all have ended.</summary>
    public static ReservationPeriod? CurrentOrNext(AssetReservation reservation, DateTime now) =>
        reservation.Periods.OrderBy(period => period.Start).FirstOrDefault(period => period.End > now);

    /// <summary>The period whose assets may be checked out now (from EarlyCheckOutMinutes before its start until its end).</summary>
    public static ReservationPeriod? CheckOutPeriod(AssetReservation reservation, DateTime now, ReservationSettings settings) =>
        reservation.Periods
            .OrderBy(period => period.Start)
            .FirstOrDefault(period => period.Start.AddMinutes(-Math.Max(0, settings.EarlyCheckOutMinutes)) <= now && now < period.End);

    public static bool IsOpen(ReservationUsage usage) => usage.CheckOutId is not null && usage.CheckedInAt is null;

    public static bool IsOverdue(AssetReservation reservation, DateTime now) =>
        reservation.Usages.Any(usage => IsOpen(usage) && usage.ExpectedReturnAt < now);

    public static string DisplayStatus(AssetReservation reservation, DateTime now) =>
        reservation.Status == ReservationStatus.InUse && IsOverdue(reservation, now)
            ? ReservationStatus.Overdue
            : reservation.Status ?? ReservationStatus.Draft;

    /// <summary>
    /// Moves the status after check-outs, check-ins or the passing of time: In Use while an asset is out; back to
    /// Booked between occurrences; Completed (something was used) or Expired (nothing was) once every period ended or
    /// every asset came back from the last one.
    /// Returns true when the status changed.
    /// </summary>
    public static bool RefreshStatus(AssetReservation reservation, DateTime now)
    {
        var before = reservation.Status;
        var open = reservation.Usages.Any(IsOpen);
        // Ended: every period is over, or every asset was used and returned in the last period.
        var lastStart = reservation.Periods.Count == 0 ? (DateTime?)null : reservation.Periods.Max(period => period.Start);
        var ended = (reservation.EndAt is { } end && end <= now)
                    || (!open && lastStart is not null && reservation.Items.Count > 0
                        && reservation.Items.All(item => reservation.Usages.Any(usage =>
                            usage.AssetId == item.AssetId && usage.PeriodStart == lastStart && usage.CheckedInAt is not null)));

        switch (reservation.Status)
        {
            case ReservationStatus.Booked or ReservationStatus.InUse when open:
                reservation.Status = ReservationStatus.InUse;
                break;
            case ReservationStatus.InUse when !ended:
                reservation.Status = ReservationStatus.Booked;
                break;
            case ReservationStatus.PendingApproval or ReservationStatus.Approved or ReservationStatus.Booked
                or ReservationStatus.InUse when ended:
                var used = reservation.Usages.Any(usage => usage.CheckOutId is not null);
                reservation.Status = used ? ReservationStatus.Completed : ReservationStatus.Expired;
                reservation.CompletedAt = now;
                if (before == ReservationStatus.PendingApproval)
                {
                    ReservationWorkflow.SkipRemaining(reservation);
                }

                break;
        }

        return reservation.Status != before;
    }

    public static void SetPeriods(AssetReservation reservation, List<ReservationPeriod> periods)
    {
        reservation.Periods = periods.OrderBy(period => period.Start).ToList();
        reservation.StartAt = reservation.Periods.FirstOrDefault()?.Start;
        reservation.EndAt = reservation.Periods.Count == 0 ? null : reservation.Periods.Max(period => period.End);
    }

    public static bool SamePeriods(IReadOnlyList<ReservationPeriod> a, IReadOnlyList<ReservationPeriod> b) =>
        a.Count == b.Count && a.Zip(b).All(pair => pair.First.Start == pair.Second.Start && pair.First.End == pair.Second.End);

    // ------------------------------------------------------------ Local time and working hours

    public static DateTime ToLocal(DateTime utc, int offsetMinutes) => utc.AddMinutes(offsetMinutes);

    public static DateTime ToUtc(DateTime local, int offsetMinutes) =>
        DateTime.SpecifyKind(local.AddMinutes(-offsetMinutes), DateTimeKind.Utc);

    /// <summary>"09:00 – 18:00", local; dates are added when the range spans days.</summary>
    public static string TimeRange(DateTime startUtc, DateTime endUtc, int offsetMinutes)
    {
        var start = ToLocal(startUtc, offsetMinutes);
        var end = ToLocal(endUtc, offsetMinutes);
        return start.Date == end.Date || (end.TimeOfDay == TimeSpan.Zero && end.Date == start.Date.AddDays(1))
            ? $"{start:HH:mm} – {(end.TimeOfDay == TimeSpan.Zero ? "24:00" : end.ToString("HH:mm", CultureInfo.InvariantCulture))}"
            : $"{start.ToString("dd MMM HH:mm", CultureInfo.InvariantCulture)} – {end.ToString("dd MMM HH:mm", CultureInfo.InvariantCulture)}";
    }

    /// <summary>"09:00 AM – 05:00 PM", local.</summary>
    public static string SlotLabel(DateTime startUtc, DateTime endUtc, int offsetMinutes) =>
        $"{ToLocal(startUtc, offsetMinutes).ToString("hh:mm tt", CultureInfo.InvariantCulture)} – {ToLocal(endUtc, offsetMinutes).ToString("hh:mm tt", CultureInfo.InvariantCulture)}";

    /// <summary>The working hours (local working days and hours) of one local day, in UTC; null on a day off.</summary>
    public static (DateTime Start, DateTime End)? WorkingWindow(DateTime localDate, int offsetMinutes, ReservationSettings settings) =>
        settings.IsWorkingDay(localDate.DayOfWeek)
            ? (ToUtc(localDate.Date.AddHours(settings.StartHour), offsetMinutes), ToUtc(localDate.Date.AddHours(settings.EndHour), offsetMinutes))
            : null;

    /// <summary>Working hours between two UTC times.</summary>
    public static double WorkingHours(DateTime fromUtc, DateTime toUtc, int offsetMinutes, ReservationSettings settings)
    {
        if (toUtc <= fromUtc)
        {
            return 0;
        }

        var hours = 0.0;
        for (var day = ToLocal(fromUtc, offsetMinutes).Date; day <= ToLocal(toUtc, offsetMinutes).Date; day = day.AddDays(1))
        {
            if (WorkingWindow(day, offsetMinutes, settings) is { } window)
            {
                hours += Overlap(fromUtc, toUtc, window.Start, window.End).TotalHours;
            }
        }

        return hours;
    }

    /// <summary>Working hours covered by a set of (possibly overlapping) busy intervals, each hour counted once.</summary>
    public static double BusyWorkingHours(
        IEnumerable<(DateTime Start, DateTime End)> busy, DateTime fromUtc, DateTime toUtc, int offsetMinutes, ReservationSettings settings) =>
        Union(busy.Select(item => (Start: Max(item.Start, fromUtc), End: Min(item.End, toUtc))).Where(item => item.End > item.Start))
            .Sum(item => WorkingHours(item.Start, item.End, offsetMinutes, settings));

    public static List<(DateTime Start, DateTime End)> Union(IEnumerable<(DateTime Start, DateTime End)> intervals)
    {
        var merged = new List<(DateTime Start, DateTime End)>();
        foreach (var interval in intervals.OrderBy(item => item.Start))
        {
            if (merged.Count > 0 && interval.Start <= merged[^1].End)
            {
                merged[^1] = (merged[^1].Start, Max(merged[^1].End, interval.End));
            }
            else
            {
                merged.Add(interval);
            }
        }

        return merged;
    }

    public static TimeSpan Overlap(DateTime aStart, DateTime aEnd, DateTime bStart, DateTime bEnd)
    {
        var start = Max(aStart, bStart);
        var end = Min(aEnd, bEnd);
        return end > start ? end - start : TimeSpan.Zero;
    }

    public static bool Overlaps(DateTime aStart, DateTime aEnd, DateTime bStart, DateTime bEnd) => aStart < bEnd && bStart < aEnd;

    public static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    public static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;

    public static decimal Percent(double part, double whole) =>
        whole <= 0 ? 0 : Math.Round((decimal)(part * 100 / whole), 1);
}
