namespace A360.SharedPlatform.Api.SlaEngine.Shared;

/// <summary>
/// How an SLA counts time: every hour (24×7), or only the working hours of a working calendar (Calendar Engine).
/// All clock arithmetic goes through this, so a target of 480 minutes is 8 hours either way, just different hours.
/// </summary>
public abstract class SlaTime
{
    /// <summary>The working calendar's code; null for 24×7.</summary>
    public abstract string? CalendarCode { get; }

    /// <summary>The instant <paramref name="minutes"/> of counted time after <paramref name="start"/>.</summary>
    public abstract DateTime Add(DateTime start, double minutes);

    /// <summary>Counted minutes from <paramref name="from"/> to <paramref name="to"/> (negative when earlier).</summary>
    public abstract double Between(DateTime from, DateTime to);

    public static readonly SlaTime AllHours = new WallClock();

    public static SlaTime Working(CalendarSchedule schedule) => new WorkingHours(schedule);

    private sealed class WallClock : SlaTime
    {
        public override string? CalendarCode => null;

        public override DateTime Add(DateTime start, double minutes) => start.AddMinutes(minutes);

        public override double Between(DateTime from, DateTime to) => (to - from).TotalMinutes;
    }

    private sealed class WorkingHours(CalendarSchedule schedule) : SlaTime
    {
        public override string? CalendarCode => schedule.Code;

        public override DateTime Add(DateTime start, double minutes) => schedule.AddWorkingMinutes(start, minutes);

        public override double Between(DateTime from, DateTime to) => schedule.WorkingMinutesBetween(from, to);
    }
}

/// <summary>
/// Finds the time an SLA or a running clock counts in. A running clock keeps counting in its calendar even after the
/// calendar was set Inactive; if the calendar is gone, it falls back to every hour (and says so).
/// </summary>
public sealed class SlaTimeSource(CalendarService calendars)
{
    public async Task<(SlaTime Time, string? Warning)> ForAsync(string? calendarCode, string? clientId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(calendarCode))
        {
            return (SlaTime.AllHours, null);
        }

        var schedule = await calendars.FindScheduleAsync(calendarCode, clientId, cancellationToken);
        return schedule is null
            ? (SlaTime.AllHours, $"Working calendar {calendarCode} no longer exists; counting every hour.")
            : (SlaTime.Working(schedule), null);
    }

    public async Task<SlaTime> ForTrackerAsync(SlaTracker tracker, CancellationToken cancellationToken) =>
        (await ForAsync(tracker.CalendarCode, tracker.ClientId, cancellationToken)).Time;

    /// <summary>The time of each clock, each calendar loaded once.</summary>
    public async Task<Func<SlaTracker, SlaTime>> ForTrackersAsync(IEnumerable<SlaTracker> trackers, CancellationToken cancellationToken)
    {
        var times = new Dictionary<(string?, string), SlaTime>();
        foreach (var tracker in trackers.Where(t => t.CalendarCode is not null))
        {
            var key = (tracker.ClientId, tracker.CalendarCode!.ToLowerInvariant());
            if (!times.ContainsKey(key)) times[key] = await ForTrackerAsync(tracker, cancellationToken);
        }

        return tracker => tracker.CalendarCode is null ? SlaTime.AllHours : times[(tracker.ClientId, tracker.CalendarCode.ToLowerInvariant())];
    }
}
