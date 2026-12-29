using A360.Dashboard.Api.Contracts;
using A360.Dashboard.Api.Scope;
using A360.Dashboard.Repository.MaintenanceOverview;
using A360.Dashboard.Repository.Scope;

namespace A360.Dashboard.Api.MaintenanceOverview;

/// <summary>
/// Downtime, MTTR and MTBF from the downtime records, by the rules of Reports › Asset Performance: downtime is planned when its
/// reason mentions planned, preventive or scheduled work; the rest are failures. MTTR = average length of the failures that
/// ended in the window; MTBF = hours the registered assets were up ÷ their failures that started in it.
/// </summary>
public sealed class MaintenanceReliabilityCalculator
{
    /// <param name="Availability">Hours the registered assets were up ÷ all their hours × 100; null when no downtime is recorded at all.</param>
    public sealed record Window(double PlannedHours, double UnplannedHours, double? Mttr, double? Mtbf, double? Availability = null);

    private sealed record Item(string Asset, bool Registered, DateTime Start, DateTime? End, bool Planned);

    private readonly List<Item> _items;
    private readonly IReadOnlyList<ScopeAsset> _assets;
    private readonly DateTime _now;

    public MaintenanceReliabilityCalculator(DashboardScope scope, IReadOnlyList<ScopeAsset> assets, IEnumerable<MaintenanceDowntime> downtime, DateTime now)
    {
        _assets = assets;
        _now = now;
        _items = downtime
            .Where(d => d.End is null || d.End > d.Start)
            .Select(d => scope.FindAsset(d.AssetId) is { } asset
                ? new Item(asset.Id, true, d.Start, d.End, IsPlanned(d.Reason))
                : new Item(d.AssetId ?? string.Empty, false, d.Start, d.End, IsPlanned(d.Reason)))
            .ToList();
    }

    public Window Measure(DateTime from, DateTime to)
    {
        var end = to < _now ? to : _now;
        if (end <= from) return new Window(0, 0, null, null);

        double planned = 0, unplanned = 0;
        var downByAsset = new Dictionary<string, double>();
        foreach (var group in _items.GroupBy(i => i.Asset))
        {
            var plannedHours = group.Where(i => i.Planned).Sum(Overlap);
            var unplannedHours = group.Where(i => !i.Planned).Sum(Overlap);

            // Overlapping records cannot make an asset down for longer than the window.
            var down = Math.Min(plannedHours + unplannedHours, (end - from).TotalHours);
            var scale = down > 0 ? down / (plannedHours + unplannedHours) : 0;
            planned += plannedHours * scale;
            unplanned += unplannedHours * scale;
            downByAsset[group.Key] = down;
        }

        var repairs = _items.Where(i => !i.Planned && i.End >= from && i.End < end).Select(i => (i.End!.Value - i.Start).TotalHours).ToList();
        var failures = _items.Count(i => !i.Planned && i.Registered && i.Start >= from && i.Start < end);
        var hours = _assets.Select(a => (a.Id, Hours: Math.Max(0, (end - (a.CreatedAt > from ? a.CreatedAt.Value : from)).TotalHours))).ToList();
        var upHours = hours.Sum(a => Math.Max(0, a.Hours - downByAsset.GetValueOrDefault(a.Id)));
        var allHours = hours.Sum(a => a.Hours);

        return new Window(planned, unplanned,
            repairs.Count == 0 ? null : Math.Round(repairs.Average(), 1),
            failures == 0 ? null : Math.Round(upHours / failures, 1),
            _items.Count == 0 || allHours <= 0 ? null : Math.Round(100 * upHours / allHours, 1));

        double Overlap(Item item)
        {
            var itemEnd = item.End ?? _now;
            return Math.Max(0, ((itemEnd < end ? itemEnd : end) - (item.Start > from ? item.Start : from)).TotalHours);
        }
    }

    public List<MaintenanceTrendPoint> Trend(DashboardPeriod period) => period.Intervals()
        .Select(i => (i.Label, i.To, Window: Measure(i.To - (period.To - period.From), i.To)))
        .Select(p => new MaintenanceTrendPoint(p.Label, p.To, p.Window.Mttr, p.Window.Mtbf))
        .ToList();

    private static bool IsPlanned(string? reason)
    {
        var text = reason?.ToLowerInvariant() ?? string.Empty;
        return !text.Contains("unplanned") && !text.Contains("unscheduled")
            && (text.Contains("planned") || text.Contains("preventive") || text.Contains("scheduled"));
    }
}
