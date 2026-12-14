namespace A360.SharedPlatform.Api.SlaEngine.Monitoring;

/// <summary>A timer that changed state: it became At Risk or Breached.</summary>
public sealed record SlaTransition(SlaTimer Timer, string State);

/// <summary>
/// The clock arithmetic, without storage: timers start with the clock, a pause moves their At Risk and due times later by
/// its length (a breached timer stays breached), and a running timer goes On Track → At Risk → Breached as time passes,
/// never back. Minutes are counted in the clock's <see cref="SlaTime"/>: every hour, or a working calendar's hours only
/// (then due times skip nights, days off and holidays, and resuming sets them from the working time that was left).
/// </summary>
public static class SlaClock
{
    public static SlaTimer NewTimer(SlaTargetDefinition target, DateTime start, int defaultAtRiskPercent, SlaTime time)
    {
        var percent = Math.Clamp(target.AtRiskPercent ?? defaultAtRiskPercent, 1, 100);
        return new SlaTimer
        {
            Key = target.Key, Name = target.Name, TargetMinutes = target.TargetMinutes, AtRiskPercent = percent, StartedAt = start,
            AtRiskAt = time.Add(start, target.TargetMinutes * percent / 100.0), DueAt = time.Add(start, target.TargetMinutes)
        };
    }

    /// <summary>Moves running timers to the state they have at <paramref name="now"/> (the pause time while paused).</summary>
    public static IReadOnlyList<SlaTransition> Evaluate(SlaTracker tracker, DateTime now)
    {
        var at = tracker.PausedAt ?? now;
        var changes = new List<SlaTransition>();
        foreach (var timer in tracker.Timers.Where(t => t.Status == SlaTimerStatus.Running))
        {
            var state = at >= timer.DueAt ? SlaStates.Breached : at >= timer.AtRiskAt ? SlaStates.AtRisk : SlaStates.OnTrack;
            if (SlaStates.Rank(state) <= SlaStates.Rank(timer.State))
            {
                continue;
            }

            if (timer.State == SlaStates.OnTrack)
            {
                timer.AtRiskSince = timer.AtRiskAt;  // also when it went straight to Breached (one alert, not two)
            }

            if (state == SlaStates.Breached)
            {
                timer.BreachedAt = timer.DueAt;
                timer.Outcome = SlaOutcomes.Breached;
            }

            timer.State = state;
            changes.Add(new SlaTransition(timer, state));
        }

        Refresh(tracker);
        return changes;
    }

    public static void Pause(SlaTracker tracker, DateTime now, string? reason)
    {
        tracker.PausedAt = now;
        tracker.PauseReason = reason;
        tracker.Status = SlaTrackerStatus.Paused;
        Refresh(tracker);
    }

    /// <summary>Restarts the clock: each running timer gets the time it had left when paused, counted from now.</summary>
    public static void Resume(SlaTracker tracker, DateTime now, SlaTime time)
    {
        var pausedAt = tracker.PausedAt is { } at && at < now ? at : now;
        var paused = Math.Max(0, time.Between(pausedAt, now));
        foreach (var timer in tracker.Timers.Where(t => t.Status == SlaTimerStatus.Running))
        {
            timer.PausedMinutes += paused;
            if (timer.State != SlaStates.Breached)
            {
                timer.DueAt = time.Add(now, Math.Max(0, time.Between(pausedAt, timer.DueAt)));
                if (timer.State == SlaStates.OnTrack) timer.AtRiskAt = time.Add(now, Math.Max(0, time.Between(pausedAt, timer.AtRiskAt)));
            }
        }

        tracker.PausedAt = null;
        tracker.PauseReason = null;
        tracker.Status = SlaTrackerStatus.Running;
        Refresh(tracker);
    }

    /// <summary>
    /// Marks the timer met at <paramref name="at"/> (now, or earlier when the module reports it late). Met after it was due
    /// it stays a breach (met late); met in time it is met even if the monitor had already called it breached.
    /// </summary>
    public static void Meet(SlaTracker tracker, SlaTimer timer, DateTime at, SlaTime time)
    {
        var effective = tracker.PausedAt is { } pausedAt && at > pausedAt ? pausedAt : at;  // the clock stood still since the pause
        timer.Status = SlaTimerStatus.Met;
        timer.MetAt = at;
        timer.ElapsedMinutes = Math.Round(Math.Max(0, time.Between(timer.StartedAt, effective) - timer.PausedMinutes), 2);
        timer.PausedMinutes += Math.Max(0, time.Between(effective, at));
        if (effective > timer.DueAt)
        {
            timer.State = SlaStates.Breached;
            timer.BreachedAt ??= timer.DueAt;
            timer.Outcome = SlaOutcomes.Breached;
        }
        else
        {
            timer.State = effective >= timer.AtRiskAt ? SlaStates.AtRisk : SlaStates.OnTrack;
            timer.BreachedAt = null;
            timer.Outcome = SlaOutcomes.Met;
        }

        Refresh(tracker);
    }

    public static void Cancel(SlaTimer timer)
    {
        timer.Status = SlaTimerStatus.Cancelled;
        timer.Outcome = SlaOutcomes.Cancelled;
    }

    /// <summary>The clock's overall state (worst of its running timers, or of all once nothing runs) and its next check.</summary>
    public static void Refresh(SlaTracker tracker)
    {
        var running = tracker.Timers.Where(t => t.Status == SlaTimerStatus.Running).ToList();
        var counted = running.Count > 0 ? running : tracker.Timers.Where(t => t.Status != SlaTimerStatus.Cancelled).ToList();
        tracker.State = counted.Select(t => t.State).OrderByDescending(SlaStates.Rank).FirstOrDefault() ?? SlaStates.OnTrack;
        tracker.NextCheckAt = tracker.Status == SlaTrackerStatus.Running
            ? running.Select(t => t.State switch { SlaStates.OnTrack => t.AtRiskAt, SlaStates.AtRisk => t.DueAt, _ => (DateTime?)null })
                .Where(t => t is not null).Min()
            : null;
    }

    /// <summary>Minutes left before the timer is due (negative once overdue), counting a pause going on as stopped time.</summary>
    public static double RemainingMinutes(SlaTracker tracker, SlaTimer timer, DateTime now, SlaTime time) =>
        Math.Round(time.Between(tracker.PausedAt ?? now, timer.DueAt), 1);

    /// <summary>Minutes the timer has run so far, paused time not counted.</summary>
    public static double ElapsedMinutes(SlaTracker tracker, SlaTimer timer, DateTime now, SlaTime time) =>
        timer.ElapsedMinutes ?? Math.Round(Math.Max(0, time.Between(timer.StartedAt, tracker.PausedAt ?? now) - timer.PausedMinutes), 1);
}
