namespace A360.SharedPlatform.Api.SlaEngine.Shared;

/// <summary>Records in one group (a business service, a priority, a day …) and how they stand against their SLA.</summary>
/// <param name="CompliancePercent">Records not breached, of all records.</param>
/// <param name="AverageResolutionHours">From start to completion, over the completed records.</param>
/// <param name="AverageBreachedResolutionHours">The same over the completed records that were breached.</param>
public sealed record SlaRecordCounts(
    string Key, string Label, int Total, int WithinSla, int AtRisk, int Breached, double? CompliancePercent, double? AverageResolutionHours,
    double? AverageBreachedResolutionHours)
{
    /// <summary>Of the records within SLA, those only there because their breach was excluded.</summary>
    public int Excluded { get; init; }

    public double? WithinSlaPercent => Share(WithinSla);
    public double? AtRiskPercent => Share(AtRisk);
    public double? BreachedPercent => Share(Breached);

    private double? Share(int count) => Total == 0 ? null : Math.Round(100.0 * count / Total, 1);
}

public sealed record SlaAgingBucket(string Bucket, int Count);

/// <summary>The records started from <paramref name="From"/> until the next point.</summary>
public sealed record SlaTrendPoint(DateTime From, int Total, int Breached, double? CompliancePercent);

/// <summary>
/// Record-level SLA figures for the Monitoring, Breach Alerts and Reporting screens. A record (one clock) is Breached when
/// any of its targets was breached (and not excluded), At Risk when it is still open and a running target is at risk,
/// otherwise Within SLA. Cancelled clocks are left out.
/// </summary>
public static class SlaStatistics
{
    public const string WithinSla = "Within SLA";
    public const string AtRisk = "At Risk";
    public const string Breached = "Breached";
    public const string Cancelled = "Cancelled";
    public const string NoPriority = "Unspecified";

    public static string StatusOf(SlaTracker tracker)
    {
        if (tracker.Status == SlaTrackerStatus.Cancelled)
        {
            return Cancelled;
        }

        var counted = tracker.Timers.Where(t => t.Outcome != SlaOutcomes.Cancelled && !t.Excluded).ToList();
        if (counted.Any(t => t.Outcome == SlaOutcomes.Breached))
        {
            return Breached;
        }

        return tracker.IsOpen && counted.Any(t => t.Status == SlaTimerStatus.Running && t.State == SlaStates.AtRisk) ? AtRisk : WithinSla;
    }

    public static string ServiceOf(SlaTracker tracker) => tracker.BusinessService ?? tracker.SourceModule;

    public static string PriorityOf(SlaTracker tracker) => tracker.PriorityLevel ?? NoPriority;

    public static SlaRecordCounts Count(string key, string label, IEnumerable<SlaTracker> trackers)
    {
        var list = trackers.Where(t => t.Status != SlaTrackerStatus.Cancelled).Select(t => (Tracker: t, Status: StatusOf(t))).ToList();
        var breached = list.Count(x => x.Status == Breached);
        var atRisk = list.Count(x => x.Status == AtRisk);
        double? Hours(IEnumerable<SlaTracker> done)
        {
            var hours = done.Where(t => t.CompletedAt is not null).Select(t => (t.CompletedAt!.Value - t.StartedAt).TotalHours).ToList();
            return hours.Count == 0 ? null : Math.Round(hours.Average(), 1);
        }

        return new SlaRecordCounts(
            key, label, list.Count, list.Count - breached - atRisk, atRisk, breached,
            list.Count == 0 ? null : Math.Round(100.0 * (list.Count - breached) / list.Count, 1),
            Hours(list.Select(x => x.Tracker)), Hours(list.Where(x => x.Status == Breached).Select(x => x.Tracker)))
        {
            Excluded = list.Count(x => x.Status != Breached && x.Tracker.Timers.Any(t => t is { Excluded: true, Outcome: SlaOutcomes.Breached }))
        };
    }

    /// <summary>Counts per group, largest first (or in <paramref name="order"/> when given).</summary>
    public static IReadOnlyList<SlaRecordCounts> By(IEnumerable<SlaTracker> trackers, Func<SlaTracker, string> key, IReadOnlyList<string>? order = null)
    {
        var groups = trackers.Where(t => t.Status != SlaTrackerStatus.Cancelled)
            .GroupBy(key, StringComparer.OrdinalIgnoreCase)
            .Select(g => Count(g.Key, g.Key, g))
            .ToList();
        return order is null
            ? groups.OrderByDescending(g => g.Total).ThenBy(g => g.Label).ToList()
            : groups.OrderBy(g => Rank(order, g.Key)).ThenBy(g => g.Label).ToList();
    }

    public static IReadOnlyList<SlaRecordCounts> ByPriority(IEnumerable<SlaTracker> trackers) => By(trackers, PriorityOf, SlaPriorityLevels.All);

    public static IReadOnlyList<SlaRecordCounts> ByService(IEnumerable<SlaTracker> trackers) => By(trackers, ServiceOf);

    /// <summary>Records per day they started (yyyy-MM-dd), oldest first.</summary>
    public static IReadOnlyList<SlaRecordCounts> ByDay(IEnumerable<SlaTracker> trackers) =>
        By(trackers, t => t.StartedAt.ToString("yyyy-MM-dd")).OrderBy(g => g.Key, StringComparer.Ordinal).ToList();

    /// <summary>Compliance through the period up to now: every 4 hours of a day, each day of a month, each week of a longer period.</summary>
    public static IReadOnlyList<SlaTrendPoint> Trend(IEnumerable<SlaTracker> trackers, SlaPeriod period, DateTime now)
    {
        var days = (period.To - period.From).TotalDays;
        var step = days <= 1 ? TimeSpan.FromHours(4) : TimeSpan.FromDays(days <= 31 ? 1 : 7);
        var groups = trackers.Where(t => t.Status != SlaTrackerStatus.Cancelled)
            .ToLookup(t => (int)Math.Floor((t.StartedAt - period.From) / step), t => StatusOf(t) == Breached);
        var points = new List<SlaTrendPoint>();
        for (var (from, i) = (period.From, 0); from < period.To && from <= now; from += step, i++)
        {
            var (total, breached) = (groups[i].Count(), groups[i].Count(late => late));
            points.Add(new SlaTrendPoint(from, total, breached, total == 0 ? null : Math.Round(100.0 * (total - breached) / total, 1)));
        }

        return points;
    }

    /// <summary>How long the open records have been open: &gt; 4 hrs, 2 – 4 hrs, 1 – 2 hrs, ≤ 1 hr.</summary>
    public static IReadOnlyList<SlaAgingBucket> Aging(IEnumerable<SlaTracker> open, DateTime now)
    {
        var hours = open.Where(t => t.IsOpen).Select(t => (now - t.StartedAt).TotalHours).ToList();
        return
        [
            new("> 4 hrs", hours.Count(h => h > 4)),
            new("2 – 4 hrs", hours.Count(h => h > 2 && h <= 4)),
            new("1 – 2 hrs", hours.Count(h => h > 1 && h <= 2)),
            new("≤ 1 hr", hours.Count(h => h <= 1))
        ];
    }

    /// <summary>Percent change from the previous figure (null when there is nothing to compare with).</summary>
    public static double? Change(double? current, double? previous) =>
        current is { } now && previous is { } before && before != 0 ? Math.Round(100 * (now - before) / before, 1) : null;

    private static int Rank(IReadOnlyList<string> order, string key)
    {
        for (var i = 0; i < order.Count; i++)
        {
            if (order[i].Equals(key, StringComparison.OrdinalIgnoreCase)) return i;
        }

        return order.Count;
    }
}

/// <summary>A report or chart period: whole UTC days, [From, To) with To the day after the last one; the last 30 days by default.</summary>
public sealed record SlaPeriod(DateTime From, DateTime To)
{
    public const int MaxDays = 1100;

    public DateTime LastDay => To.AddDays(-1);

    /// <summary>The period just before this one, as long.</summary>
    public SlaPeriod Previous => new(From - (To - From), From);

    public static SlaPeriod Of(DateTime? from, DateTime? to, DateTime now)
    {
        var end = (to?.ToUniversalTime().Date ?? now.Date).AddDays(1);
        var start = from?.ToUniversalTime().Date ?? end.AddDays(-30);
        if (start >= end) throw PlatformException.Invalid("'from' must be on or before 'to'.");
        if ((end - start).TotalDays > MaxDays) throw PlatformException.Invalid($"A period covers at most {MaxDays} days.");
        return new SlaPeriod(start, end);
    }
}
