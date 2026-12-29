using A360.Dashboard.Api.Contracts;
using A360.Dashboard.Api.Scope;
using A360.Dashboard.Repository.MaintenanceOverview;
using A360.Dashboard.Repository.Scope;

namespace A360.Dashboard.Api.MaintenanceOverview;

/// <summary>
/// Dashboard › Maintenance Overview. Read-only.
/// <list type="bullet">
/// <item>work orders of the period = scheduled in it (created in it when never scheduled), without cancelled ones;</item>
/// <item>cost = parts, labour and additional cost of the work orders finished in it (else scheduled, due or created in it);</item>
/// <item>upcoming = every unfinished work order due today or later, whatever the period;</item>
/// <item>downtime, MTTR and MTBF: see <see cref="MaintenanceReliabilityCalculator"/>.</item>
/// </list>
/// A figure without data is null, never an assumed value.
/// </summary>
public sealed class MaintenanceOverviewService(IMaintenanceOverviewRepository repository, DashboardScopeLoader scopes, IConfiguration configuration)
{
    public const string All = "all";
    public const string Upcoming = "upcoming";
    public const string Overdue = "overdue";
    public const string PmOverdue = "pm-overdue";
    public const string PmPending = "pm-pending";
    public const string InRepair = "in-repair";
    public const string HighCriticality = "high-criticality";

    public static readonly string[] WorkOrderViews = [All, Upcoming, Overdue, PmOverdue, PmPending];
    public static readonly string[] AssetViews = [InRepair, HighCriticality];

    private const int WidgetRows = 5;

    private const string Completed = "Completed";
    private const string InProgress = "In Progress";
    private const string OnHold = "On Hold";
    private const string Open = "Open";

    public async Task<(MaintenanceOverviewResponse? Overview, Dictionary<string, string[]>? Errors)> GetAsync(string? clientId, DashboardFilterQuery query, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var period = query.Period(now);
        var previous = period.Previous;

        var scopeTask = scopes.LoadAsync(clientId, query, ct);
        var ordersTask = repository.GetWorkOrdersAsync(clientId, previous.From, ct);
        // The first trend point looks back one period from its own date, which is never before the previous period.
        var downtimeTask = repository.GetDowntimeAsync(clientId, previous.From, period.To, ct);
        await Task.WhenAll(scopeTask, ordersTask, downtimeTask);

        var (scope, allAssets, errors) = scopeTask.Result;
        if (errors is not null) return (null, errors);

        var assets = allAssets.Where(scope.Covers).ToList();
        var orders = Covered(scope, ordersTask.Result);
        var current = InPeriod(orders, period);
        var pm = current.Where(IsPreventive).ToList();
        var pmBefore = InPeriod(orders, previous).Where(IsPreventive).ToList();

        var reliability = new MaintenanceReliabilityCalculator(scope, assets, downtimeTask.Result.Where(d => scope.Covers(d.AssetId)), now);
        var measured = reliability.Measure(period.From, period.To);
        var measuredBefore = reliability.Measure(previous.From, previous.To);
        var mttrChange = Change(measured.Mttr, measuredBefore.Mttr);

        var statuses = current.GroupBy(StatusOf).ToDictionary(g => g.Key, g => g.Count());
        var overdue = current.Count(o => IsOverdue(o, now));
        var pmCompleted = pm.Count(IsCompleted);
        var pmOverdue = pm.Count(o => IsOverdue(o, now));
        var compliance = Compliance(pm);
        var complianceBefore = Compliance(pmBefore);
        MaintenanceKpi Share(int count, bool higherIsBetter = true) => new(count, "work orders", Percent(count, current.Count), HigherIsBetter: higherIsBetter);

        var types = current.GroupBy(TypeOf).ToDictionary(g => g.Key, g => g.Count());

        return (new MaintenanceOverviewResponse(
            period.From,
            period.To,
            now,
            new MaintenanceCards(
                new MaintenanceKpi(current.Count, "work orders", null, Change(current.Count, InPeriod(orders, previous).Count)),
                Share(statuses.GetValueOrDefault(Completed)),
                Share(statuses.GetValueOrDefault(InProgress)),
                Share(statuses.GetValueOrDefault(OnHold), higherIsBetter: false),
                Share(overdue, higherIsBetter: false),
                new MaintenanceKpi(measured.Mttr, "hours", null, mttrChange, HigherIsBetter: false)),
            new MaintenanceDonut(current.Count, WorkOrderRules.Types
                .Where((t, index) => index < WorkOrderRules.TypesAlwaysShown || types.ContainsKey(t.Key))
                .Select(t => new MaintenanceSlice(t.Key, t.Name, types.GetValueOrDefault(t.Key), Percent(types.GetValueOrDefault(t.Key), current.Count))).ToList()),
            new MaintenanceCompliance(
                compliance, compliance is null || complianceBefore is null ? null : Math.Round(compliance.Value - complianceBefore.Value, 1),
                pm.Count, pmCompleted, pm.Count - pmCompleted - pmOverdue, pmOverdue),
            new MaintenanceReliability(measured.Mttr, mttrChange, measured.Mtbf, Change(measured.Mtbf, measuredBefore.Mtbf), reliability.Trend(period)),
            new MaintenanceDonut(current.Count, new[] { Completed, InProgress, OnHold, Open }
                .Select(s => new MaintenanceSlice(s.ToLowerInvariant().Replace(' ', '-'), s, statuses.GetValueOrDefault(s), Percent(statuses.GetValueOrDefault(s), current.Count))).ToList()),
            Cost(orders, period),
            Downtime(measured, measuredBefore),
            Pick(orders, period, now, Upcoming).Take(WidgetRows).Select(o => Row(scope, o, now)).ToList(),
            TopAssets(scope, orders, period),
            Alerts(assets, overdue, pmOverdue, pm.Count - pmCompleted - pmOverdue)), null);
    }

    /// <summary>The work orders of one view, by due date; "all" is every work order of the period.</summary>
    public async Task<(List<MaintenanceWorkOrderRow>? Rows, Dictionary<string, string[]>? Errors)> GetWorkOrdersAsync(
        string? clientId, DashboardFilterQuery query, string view, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var period = query.Period(now);
        var scopeTask = scopes.LoadAsync(clientId, query, ct);
        var ordersTask = repository.GetWorkOrdersAsync(clientId, period.From, ct);
        await Task.WhenAll(scopeTask, ordersTask);

        var (scope, _, errors) = scopeTask.Result;
        return errors is not null ? (null, errors) : (Pick(Covered(scope, ordersTask.Result), period, now, view).Select(o => Row(scope, o, now)).ToList(), null);
    }

    /// <summary>The assets counted by one of the asset alerts, as they are now.</summary>
    public async Task<(List<MaintenanceAssetRow>? Rows, Dictionary<string, string[]>? Errors)> GetAssetsAsync(
        string? clientId, DashboardFilterQuery query, string view, CancellationToken ct)
    {
        var (scope, assets, errors) = await scopes.LoadAsync(clientId, query, ct);
        if (errors is not null) return (null, errors);

        return (assets.Where(a => scope.Covers(a) && (view == InRepair ? IsInRepair(a) : IsHighCriticalityDown(a)))
            .OrderBy(a => a.Tag ?? a.RegistrationId, StringComparer.OrdinalIgnoreCase)
            .Select(a => new MaintenanceAssetRow(a.Id, a.RegistrationId, a.Tag, a.Name, a.Category, a.Criticality, a.Status, scope.SiteOf(a)?.Name))
            .ToList(), null);
    }

    // ------------------------------------------------------------------ work orders

    private static List<MaintenanceWorkOrder> Covered(DashboardScope scope, IEnumerable<MaintenanceWorkOrder> orders) =>
        orders.Where(o => !WorkOrderRules.IsCancelled(o.Status) && scope.Covers(o.AssetId, o.Site)).ToList();

    private static List<MaintenanceWorkOrder> InPeriod(List<MaintenanceWorkOrder> orders, DashboardPeriod period) =>
        orders.Where(o => period.Contains(o.ScheduledDate ?? o.CreatedAt)).ToList();

    private static IEnumerable<MaintenanceWorkOrder> Pick(List<MaintenanceWorkOrder> orders, DashboardPeriod period, DateTime now, string view)
    {
        var current = InPeriod(orders, period);
        return (view switch
            {
                Upcoming => orders.Where(o => !IsCompleted(o) && DueOf(o) >= now.Date),
                Overdue => current.Where(o => IsOverdue(o, now)),
                PmOverdue => current.Where(o => IsPreventive(o) && IsOverdue(o, now)),
                PmPending => current.Where(o => IsPreventive(o) && !IsCompleted(o) && !IsOverdue(o, now)),
                _ => current
            })
            .OrderBy(o => DueOf(o) ?? DateTime.MaxValue).ThenBy(o => o.WorkOrderId, StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsCompleted(MaintenanceWorkOrder order) => WorkOrderRules.IsCompleted(order.Status);

    private static bool IsPreventive(MaintenanceWorkOrder order) => TypeOf(order) == WorkOrderRules.Preventive;

    private static bool IsOverdue(MaintenanceWorkOrder order, DateTime now) => !IsCompleted(order) && DueOf(order) < now;

    private static DateTime? DueOf(MaintenanceWorkOrder order) => order.DueDate ?? order.ScheduledDate;

    private static string TypeOf(MaintenanceWorkOrder order) => WorkOrderRules.TypeOf(order.WorkType);

    private static string StatusOf(MaintenanceWorkOrder order) => IsCompleted(order) ? Completed
        : order.Status?.Trim().ToLowerInvariant().Replace('-', ' ').Replace('_', ' ') switch
        {
            "in progress" or "inprogress" or "started" or "ongoing" or "work in progress" => InProgress,
            "on hold" or "onhold" or "hold" or "paused" or "waiting" or "waiting for parts" => OnHold,
            _ => Open
        };

    private static double? Compliance(List<MaintenanceWorkOrder> scheduled) => scheduled.Count == 0 ? null : Percent(scheduled.Count(IsCompleted), scheduled.Count);

    private static MaintenanceWorkOrderRow Row(DashboardScope scope, MaintenanceWorkOrder o, DateTime now)
    {
        var asset = scope.FindAsset(o.AssetId);
        return new MaintenanceWorkOrderRow(
            o.Id, o.WorkOrderId, o.Title, asset?.RegistrationId ?? o.AssetId, asset?.Tag, asset?.Name ?? o.AssetName, WorkOrderRules.NameOf(TypeOf(o)), o.Priority, StatusOf(o),
            IsOverdue(o, now), scope.SiteOf(o.AssetId, o.Site)?.Name ?? o.Site, o.Technician, o.ScheduledDate, DueOf(o), Math.Round(o.Cost, 2));
    }

    // ------------------------------------------------------------------ cost and downtime

    private static List<MaintenanceWorkOrder> CostIn(List<MaintenanceWorkOrder> orders, DashboardPeriod period) =>
        orders.Where(o => o.Cost > 0 && period.Contains(o.ActualEndDate ?? o.ScheduledDate ?? o.DueDate ?? o.CreatedAt)).ToList();

    private MaintenanceCost Cost(List<MaintenanceWorkOrder> orders, DashboardPeriod period)
    {
        var costs = CostIn(orders, period);
        var total = costs.Sum(o => o.Cost);
        var byType = costs.GroupBy(TypeOf).ToDictionary(g => g.Key, g => g.Sum(o => o.Cost));

        return new MaintenanceCost(
            configuration["Dashboard:Currency"] is { Length: > 0 } currency ? currency : null,
            Math.Round(total, 2),
            Change(total, CostIn(orders, period.Previous).Sum(o => o.Cost)),
            WorkOrderRules.Types.Where((t, index) => index < WorkOrderRules.TypesAlwaysShown || byType.ContainsKey(t.Key))
                .Select(t => new MaintenanceAmount(t.Key, t.Name, Math.Round(byType.GetValueOrDefault(t.Key), 2), Percent(byType.GetValueOrDefault(t.Key), total))).ToList());
    }

    private static List<MaintenanceAssetCost> TopAssets(DashboardScope scope, List<MaintenanceWorkOrder> orders, DashboardPeriod period) => CostIn(orders, period)
        .Where(o => o.AssetId is not null)
        .GroupBy(o => scope.FindAsset(o.AssetId)?.Id ?? o.AssetId!, StringComparer.OrdinalIgnoreCase)
        .Select(g => (First: g.First(), Asset: scope.FindAsset(g.First().AssetId), Amount: g.Sum(o => o.Cost)))
        .OrderByDescending(x => x.Amount)
        .Take(WidgetRows)
        .Select(x => new MaintenanceAssetCost(
            x.Asset?.RegistrationId ?? x.First.AssetId, x.Asset?.Tag, x.Asset?.Name ?? x.First.AssetName ?? x.First.AssetId!, Math.Round(x.Amount, 2)))
        .ToList();

    private static MaintenanceDowntimeWidget Downtime(MaintenanceReliabilityCalculator.Window now, MaintenanceReliabilityCalculator.Window before)
    {
        var total = now.PlannedHours + now.UnplannedHours;
        return new MaintenanceDowntimeWidget(
            Math.Round(total, 1), Change(total, before.PlannedHours + before.UnplannedHours),
            Math.Round(now.UnplannedHours, 1), Percent(now.UnplannedHours, total), Math.Round(now.PlannedHours, 1), Percent(now.PlannedHours, total));
    }

    // ------------------------------------------------------------------ alerts

    private static bool IsInRepair(ScopeAsset asset) => Is(asset.Status, "In Repair", "Under Repair");

    private static bool IsHighCriticalityDown(ScopeAsset asset) =>
        Is(asset.Criticality, "Critical", "High") && (IsInRepair(asset) || Is(asset.Status, "Under Maintenance"));

    /// <summary>Only those with something to act on.</summary>
    private static List<MaintenanceAlert> Alerts(List<ScopeAsset> assets, int overdue, int pmOverdue, int pmPending)
    {
        var repair = assets.Count(IsInRepair);
        var critical = assets.Count(IsHighCriticalityDown);
        static string N(int count, string one, string many) => $"{count} {(count == 1 ? one : many)}";

        return new List<MaintenanceAlert>
        {
            new(Overdue, "Critical", overdue, N(overdue, "overdue work order requires immediate action", "overdue work orders require immediate action")),
            new(PmOverdue, "Warning", pmOverdue, N(pmOverdue, "PM task not completed as per schedule", "PM tasks not completed as per schedule")),
            new(InRepair, "Info", repair, N(repair, "asset in repair", "assets in repair")),
            new(PmPending, "Info", pmPending, N(pmPending, "PM task pending", "PM tasks pending")),
            new(HighCriticality, "Warning", critical, N(critical, "high-criticality asset under maintenance", "high-criticality assets under maintenance"))
        }.Where(a => a.Count > 0).ToList();
    }

    // ------------------------------------------------------------------ maths

    private static double Percent(double part, double total) => total <= 0 ? 0 : Math.Round(100 * part / total, 1);

    private static double? Change(double? current, double? before) =>
        current is null || before is null or <= 0 ? null : Math.Round(100 * (current.Value - before.Value) / before.Value, 1);

    private static bool Is(string? value, params string[] options) =>
        value is not null && options.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase);
}
