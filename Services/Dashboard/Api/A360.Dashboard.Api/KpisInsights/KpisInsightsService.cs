using System.Globalization;
using A360.Dashboard.Api.AssetOverview;
using A360.Dashboard.Api.ComplianceOverview;
using A360.Dashboard.Api.Contracts;
using A360.Dashboard.Api.FinancialOverview;
using A360.Dashboard.Api.InspectionOverview;
using A360.Dashboard.Api.IotTracking;
using A360.Dashboard.Api.MaintenanceOverview;
using A360.Dashboard.Api.Scope;
using A360.Dashboard.Repository.AssetOverview;
using A360.Dashboard.Repository.Executive;
using A360.Dashboard.Repository.InspectionOverview;
using A360.Dashboard.Repository.KpisInsights;
using A360.Dashboard.Repository.MaintenanceOverview;

namespace A360.Dashboard.Api.KpisInsights;

/// <summary>
/// Dashboard › KPIs &amp; Insights. Read-only. A figure another dashboard shows is taken from that dashboard, so both agree; asset
/// health, SLA, utilization and OEE are worked out here (see the contracts). Insights and focus areas are sentences made by
/// rules from the figures. A figure without data is null, never 0 or an assumed value.
/// </summary>
public sealed class KpisInsightsService(
    IKpisInsightsRepository repository,
    IExecutiveDashboardRepository work,
    IAssetOverviewRepository assetRecords,
    IMaintenanceOverviewRepository maintenanceRecords,
    IInspectionOverviewRepository inspectionRecords,
    MaintenanceOverviewService maintenanceOverview,
    InspectionOverviewService inspectionOverview,
    ComplianceOverviewService complianceOverview,
    FinancialOverviewService financialOverview,
    IotTrackingService iotOverview,
    DashboardScopeLoader scopes,
    IConfiguration configuration)
{
    private const int TrendMonths = 6;
    private const int AtRiskDays = 3;
    private const int TopSites = 5;
    private const int RepeatFailures = 2;
    private const double UtilizationTarget = 85;
    private const double HealthyScore = 90;
    private const double WatchScore = 70;

    private const string AtLeast = "AtLeast";
    private const string AtMost = "AtMost";
    private const string Rupees = "INR";

    private sealed record Data(
        DashboardScope Scope, DashboardPeriod Period, DateTime Now, AssetOverviewSnapshot Snapshot, List<OverviewAsset> Held, List<OverviewAsset> Disposed,
        List<ExecutiveWorkOrder> Orders, List<ExecutiveUtilization> Usage, List<KpiProductionRun> Runs)
    {
        public DateTime End => Period.To < Now ? Period.To : Now;
    }

    public Task<DashboardFiltersResponse> GetFiltersAsync(string? clientId, CancellationToken ct) => scopes.GetFiltersAsync(clientId, ct);

    public async Task<(KpisInsightsResponse? Dashboard, Dictionary<string, string[]>? Errors)> GetAsync(
        string? clientId, DashboardFilterQuery query, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var period = query.Period(now);
        var month = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var since = month.AddMonths(1 - TrendMonths) < period.Previous.From ? month.AddMonths(1 - TrendMonths) : period.Previous.From;

        var (scope, scopeAssets, errors) = await scopes.LoadAsync(clientId, query, ct);
        if (errors is not null) return (null, errors);

        var assetsTask = assetRecords.GetAssetsAsync(clientId, ct);
        var assessmentsTask = assetRecords.GetAssessmentsAsync(clientId, now, ct);
        var ordersTask = work.GetWorkOrdersAsync(clientId, since, ct);
        var usageTask = work.GetUtilizationAsync(clientId, period.Previous.From, period.To, ct);
        var runsTask = repository.GetProductionRunsAsync(clientId, since, ct);
        var stockTask = scope.IsEverything ? repository.GetStockAsync(clientId, ct) : Task.FromResult(new KpiStock(0, 0));
        var downtimeTask = maintenanceRecords.GetDowntimeAsync(clientId, period.Previous.From, period.To, ct);
        var dueInspectionsTask = inspectionRecords.GetInspectionsAsync(clientId, now, ct);
        var maintenanceTask = maintenanceOverview.GetAsync(clientId, query, ct);
        var inspectionTask = inspectionOverview.GetAsync(clientId, query, ct);
        var complianceTask = complianceOverview.GetAsync(clientId, query, ct);
        var costTask = financialOverview.GetAsync(clientId, Financial(query, period), ct);
        var yearTask = financialOverview.GetAsync(clientId, new FinancialOverviewQuery
        {
            OrganizationId = query.OrganizationId, SiteId = query.SiteId, Period = FinancialOverviewQuery.YearToDate
        }, ct);
        // The IoT dashboard has no organization filter, so its figure is left out when one is chosen.
        var iotTask = query.Organization is null
            ? iotOverview.GetAsync(clientId, new IotTrackingQuery { Days = query.Days, From = query.From, To = query.To, SiteId = query.SiteId }, ct)
            : null;
        await Task.WhenAll([assetsTask, assessmentsTask, ordersTask, usageTask, runsTask, stockTask, downtimeTask, dueInspectionsTask,
            maintenanceTask, inspectionTask, complianceTask, costTask, yearTask, .. iotTask is null ? Array.Empty<Task>() : [iotTask]]);

        var covered = assetsTask.Result.Where(a => scope.Covers(a.Id)).ToLookup(IsDisposed);
        var data = new Data(
            scope, period, now,
            new AssetOverviewSnapshot(now, now, assetsTask.Result, [], [], assessmentsTask.Result, [], new Dictionary<string, int>(), [], []),
            covered[false].ToList(), covered[true].ToList(),
            ordersTask.Result.Where(o => !WorkOrderRules.IsCancelled(o.Status) && scope.Covers(o.AssetId, o.Site)).ToList(),
            usageTask.Result.Where(u => scope.Covers(u.AssetId, u.SiteName)).ToList(),
            runsTask.Result.Where(r => scope.Covers(r.AssetId)).ToList());

        var maintenance = maintenanceTask.Result.Overview!;
        var inspection = inspectionTask.Result.Overview!;
        var compliance = complianceTask.Result.Overview!.Cards.OverallCompliance;
        var cost = costTask.Result.Overview!;
        var year = yearTask.Result.Overview!;
        var availability = new MaintenanceReliabilityCalculator(
                scope, scopeAssets.Where(scope.Covers).ToList(), downtimeTask.Result.Where(d => scope.Covers(d.AssetId)), now)
            .Measure(period.From, period.To).Availability;

        var health = Health(data, data.Held, data.End);
        var sla = Sla(data.Orders, period, now);
        var efficiency = Efficiency(data, period);
        var utilization = Utilization(data.Usage.Where(u => period.Contains(u.Date)));
        var cards = new KpiCards(
            Card(health, Health(data, data.Held, period.From)),
            Card(sla.Adherence, Sla(data.Orders, period.Previous, now).Adherence),
            new KpiCard(inspection.Cards.ComplianceRate.Value, "%", inspection.Cards.ComplianceRate.Change, "pts"),
            Card(efficiency, Efficiency(data, period.Previous)),
            Card(utilization, Utilization(data.Usage.Where(u => period.Previous.Contains(u.Date)))),
            new KpiCard(compliance.Value, "%", compliance.Change, "pts"));

        var overdueOrders = data.Orders.Count(o => !WorkOrderRules.IsFinished(o.Status) && DueOf(o) < now);
        var overdueInspections = dueInspectionsTask.Result.Count(i =>
            scope.Covers(i.AssetCode, i.SiteName, i.Location) && InspectionWindow.StatusAt(i, now, now) == InspectionWindow.Overdue);
        var stock = stockTask.Result;

        return (new KpisInsightsResponse(
            period.From,
            period.To,
            now,
            cost.Currency,
            cards,
            [
                Kpi("asset-availability", "Asset Availability", "%", availability, AtLeast, 97),
                Kpi("pm-compliance", "PM Compliance", "%", maintenance.Compliance.Compliance, AtLeast, 80),
                Kpi("mttr", "MTTR (Mean Time To Repair)", "hours", maintenance.Reliability.Mttr, AtMost, 6),
                Kpi("mtbf", "MTBF (Mean Time Between Failures)", "hours", maintenance.Reliability.Mtbf, AtLeast, 1200),
                Kpi("work-order-on-time", "Work Order On-Time", "%", OnTime(data), AtLeast, 92),
                Kpi("inspection-pass-rate", "Inspection Pass Rate", "%", inspection.Cards.ComplianceRate.Value, AtLeast, 85),
                // The default target is an amount in rupees, so it says nothing about another currency.
                Kpi("cost-per-asset", "Cost per Asset", "currency", cost.Performance.CostPerAsset.Value, AtMost, cost.Currency == Rupees ? 6000 : null)
            ],
            Enumerable.Range(0, TrendMonths).Select(i => month.AddMonths(i + 1 - TrendMonths)).Select(m =>
            {
                var window = new DashboardPeriod(m, m.AddMonths(1));
                return new KpiTrendPoint(
                    m.ToString("yyyy-MM", CultureInfo.InvariantCulture), m.ToString("MMM", CultureInfo.InvariantCulture),
                    Health(data, data.Held, window.To < now ? window.To : now), Sla(data.Orders, window, now).Adherence, Efficiency(data, window));
            }).ToList(),
            Insights(cards, maintenance.Reliability, year, overdueOrders, overdueInspections),
            [
                new KpiModule("assets", "Assets", health, "Asset health"),
                new KpiModule("maintenance", "Maintenance", sla.Adherence, "SLA adherence"),
                new KpiModule("inspection", "Inspection", cards.InspectionCompliance.Value, "Passed inspections"),
                new KpiModule("inventory", "Inventory", Ratio(stock.AboveMinimum, stock.Parts), "Spare parts above their minimum stock"),
                new KpiModule("wip", "WIP / Operations", efficiency, "OEE"),
                new KpiModule("iot", "IoT & Tracking", iotTask?.Result.Overview?.Cards.Coverage.Value, "Connected assets heard in the period"),
                new KpiModule("compliance", "Compliance", compliance.Value, "Compliant items")
            ],
            sla,
            Value(year),
            HealthWidget(data, health),
            Sites(data),
            FocusAreas(data, overdueOrders, overdueInspections, utilization, year)), null);
    }

    /// <summary>The same days as the other figures; without days or dates the Financial Overview would take 12 months.</summary>
    private static FinancialOverviewQuery Financial(DashboardFilterQuery query, DashboardPeriod period) => new()
    {
        OrganizationId = query.OrganizationId, SiteId = query.SiteId, From = period.From, To = period.To.AddDays(-1)
    };

    // ------------------------------------------------------------------ asset health

    private static bool IsDisposed(OverviewAsset asset) => Is(asset.Status, "Disposed", "Retired", "Scrapped");

    private static double? Health(Data data, IEnumerable<OverviewAsset> assets, DateTime at) =>
        Average(assets.Where(a => a.CreatedAt is null || a.CreatedAt < at).Select(a => data.Snapshot.HealthScore(a, at)));

    private static KpiHealthWidget HealthWidget(Data data, double? overall)
    {
        var rated = data.Held.Select(a => (Asset: a, Score: data.Snapshot.HealthScore(a, data.End))).ToList();
        var total = rated.Count + data.Disposed.Count;
        KpiSlice Band(string key, string name, int count) => new(key, name, count, Ratio(count, total) ?? 0);

        return new KpiHealthWidget(overall, total,
        [
            Band("healthy", "Healthy", rated.Count(r => r.Score >= HealthyScore)),
            Band("watch", "Watch", rated.Count(r => r.Score is >= WatchScore and < HealthyScore)),
            Band("critical", "Critical", rated.Count(r => r.Score < WatchScore)),
            Band("not-rated", "Not Rated", rated.Count(r => r.Score is null) + data.Disposed.Count)
        ],
        rated.GroupBy(r => r.Asset.Category ?? "Uncategorized", StringComparer.OrdinalIgnoreCase)
            .Select(g => new KpiCategoryHealth(g.Key, g.Count(), g.Count(r => r.Score is not null), Average(g.Select(r => r.Score))))
            .OrderByDescending(c => c.Assets).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList());
    }

    // ------------------------------------------------------------------ work orders

    private static DateTime? DueOf(ExecutiveWorkOrder order) => order.DueDate ?? order.ScheduledDate;

    private static DateTime? FinishedAt(ExecutiveWorkOrder order) => WorkOrderRules.IsCompleted(order.Status) ? order.ActualEndDate ?? order.UpdatedAt : null;

    /// <summary>Judged as things stood when the period closed (now, for a running one). Orders finished at an unknown time are left out.</summary>
    private static KpiSla Sla(IEnumerable<ExecutiveWorkOrder> orders, DashboardPeriod period, DateTime now)
    {
        var at = period.To < now ? period.To : now;
        int within = 0, risk = 0, breached = 0;
        foreach (var order in orders)
        {
            var finished = FinishedAt(order);
            if (DueOf(order) is not { } due || order.CreatedAt >= at || finished < period.From || (finished is null && WorkOrderRules.IsCompleted(order.Status))) continue;

            if (finished < at ? !WorkOrderRules.IsOnTime(due, finished.Value) : due < at) breached++;
            else if (finished < at || due > at.AddDays(AtRiskDays)) within++;
            else risk++;
        }

        var total = within + risk + breached;
        KpiSlice Slice(string key, string name, int count) => new(key, name, count, Ratio(count, total) ?? 0);
        return new KpiSla(total, Ratio(total - breached, total), [Slice("within", "Within SLA", within), Slice("at-risk", "At Risk", risk), Slice("breached", "Breached", breached)]);
    }

    /// <summary>Finished by the due day ÷ finished in the period, of those with a due date.</summary>
    private static double? OnTime(Data data)
    {
        var finished = data.Orders.Where(o => DueOf(o) is not null && data.Period.Contains(FinishedAt(o))).ToList();
        return Ratio(finished.Count(o => WorkOrderRules.IsOnTime(DueOf(o)!.Value, FinishedAt(o)!.Value)), finished.Count);
    }

    // ------------------------------------------------------------------ operations

    private static double? Efficiency(Data data, DashboardPeriod period) =>
        Average(data.Runs.Where(r => period.Contains(r.Date)).Select(r => Oee(r, data.Now)));

    /// <summary>Availability × performance × quality of a run, as the WIP service works it out (ProductionMath).</summary>
    private static double? Oee(KpiProductionRun run, DateTime now)
    {
        if (run.StartedAt is not { } start || run.ActualQty <= 0 || (run.EndedAt ?? (run.IsRunning ? now : null)) is not { } end || end <= start) return null;

        var minutes = (end - start).TotalMinutes;
        var performance = run.PlannedQty > 0 ? Math.Min(run.ActualQty / run.PlannedQty, 1) : 1;
        return Math.Round(100 * Math.Clamp((minutes - run.DowntimeMinutes) / minutes, 0, 1) * performance * Math.Max(0, run.ActualQty - run.RejectQty) / run.ActualQty, 1);
    }

    private static double? Utilization(IEnumerable<ExecutiveUtilization> usage)
    {
        var days = usage.ToList();
        return Ratio(days.Sum(d => d.RunningMinutes), days.Sum(d => d.RunningMinutes + d.IdleMinutes));
    }

    // ------------------------------------------------------------------ sites

    /// <summary>The best sites; one without any figure cannot be ranked.</summary>
    private static List<KpiSite> Sites(Data data)
    {
        var assets = data.Held.ToLookup(a => data.Scope.SiteOf(a.Id)?.Id);
        var orders = data.Orders.ToLookup(o => data.Scope.SiteOf(o.AssetId, o.Site)?.Id);
        var usage = data.Usage.Where(u => data.Period.Contains(u.Date)).ToLookup(u => data.Scope.SiteOf(u.AssetId, u.SiteName)?.Id);
        return data.Scope.Sites
            .Select(s => (Site: s, Health: Health(data, assets[s.Id], data.End), Sla: Sla(orders[s.Id], data.Period, data.Now).Adherence, Utilization: Utilization(usage[s.Id])))
            .Select(s => (s.Site, s.Health, s.Sla, s.Utilization, Score: Average([s.Health, s.Sla, s.Utilization])))
            .Where(s => s.Score is not null)
            .OrderByDescending(s => s.Score).ThenBy(s => s.Site.Name, StringComparer.OrdinalIgnoreCase)
            .Take(TopSites)
            .Select((s, index) => new KpiSite(index + 1, s.Site.Id, s.Site.Name, s.Health, s.Sla, s.Utilization))
            .ToList();
    }

    // ------------------------------------------------------------------ value

    private static KpiValueWidget Value(FinancialOverviewResponse year)
    {
        var (value, lost) = (year.Cards.NetBookValue.Value, year.Cards.Depreciation.Value);
        return new KpiValueWidget(
            new KpiCard(year.Cards.MaintenanceCost.Value, "currency", year.Cards.MaintenanceCost.Change, "%", HigherIsBetter: false),
            new KpiCard(value, "currency", value + lost > 0 ? Math.Round(-100 * lost!.Value / (value!.Value + lost.Value), 1) : null, "%"),
            new KpiCard(year.Performance.AssetRoi.Value, "%", year.Performance.AssetRoi.Change, "pts"));
    }

    // ------------------------------------------------------------------ insights and actions

    /// <summary>One sentence per figure that has something to say.</summary>
    private static List<KpiInsight> Insights(
        KpiCards cards, MaintenanceReliability reliability, FinancialOverviewResponse year, int overdueOrders, int overdueInspections)
    {
        var insights = new List<KpiInsight>();
        void Moved(string key, string name, double? change, string unit, bool higherIsBetter)
        {
            if (change is null or 0) return;
            insights.Add(new KpiInsight(key, change > 0 == higherIsBetter ? "positive" : "negative",
                $"{name} {(change > 0 ? higherIsBetter ? "improved" : "rose" : higherIsBetter ? "dropped" : "improved")} by {Text(Math.Abs(change.Value))}{unit} compared to the previous period."));
        }

        Moved("asset-health", "Overall asset health", cards.AssetHealth.Change, " points", higherIsBetter: true);
        Moved("maintenance-sla", "Maintenance SLA", cards.MaintenanceSla.Change, " points", higherIsBetter: true);
        Moved("mttr", "Mean time to repair", reliability.MttrChange, "%", higherIsBetter: false);
        if (year.Alerts.FirstOrDefault(a => a.Key == "savings") is { } savings) insights.Add(new KpiInsight("savings", "neutral", $"{savings.Message}."));
        if (overdueOrders + overdueInspections > 0)
        {
            insights.Add(new KpiInsight("overdue", "negative", $"Focus on {Overdue(overdueOrders, overdueInspections)}."));
        }

        return insights;
    }

    /// <summary>What to act on, the most pressing first; only what the figures call for.</summary>
    private static List<KpiFocusArea> FocusAreas(Data data, int overdueOrders, int overdueInspections, double? utilization, FinancialOverviewResponse year)
    {
        var areas = new List<(string Key, string Message)>();
        if (overdueOrders + overdueInspections > 0) areas.Add(("overdue", $"Close {Overdue(overdueOrders, overdueInspections)}"));
        if (utilization < UtilizationTarget) areas.Add(("utilization", $"Improve asset utilization from {Text(utilization.Value)}% to at least {UtilizationTarget}%"));
        if (year.Cards.MaintenanceCost.Change is > 0 and var rise) areas.Add(("maintenance-cost", $"Reduce maintenance cost: up {Text(rise)}% on the same dates last year"));

        var failing = data.Orders
            .Where(o => o.AssetId is not null && WorkOrderRules.TypeOf(o.WorkType) == "corrective" && data.Period.Contains(o.CreatedAt))
            .GroupBy(o => data.Scope.FindAsset(o.AssetId)?.Id ?? o.AssetId!, StringComparer.OrdinalIgnoreCase)
            .Count(g => g.Count() >= RepeatFailures);
        if (failing > 0) areas.Add(("repeat-failures", $"Eliminate repeat failures on {failing} {(failing == 1 ? "asset" : "assets")}"));

        return areas.Select((a, index) => new KpiFocusArea(index + 1, a.Key, a.Message)).ToList();
    }

    private static string Overdue(int orders, int inspections)
    {
        var parts = new List<string>();
        if (orders > 0) parts.Add($"{orders} overdue work {(orders == 1 ? "order" : "orders")}");
        if (inspections > 0) parts.Add($"{inspections} overdue {(inspections == 1 ? "inspection" : "inspections")}");
        return string.Join(" and ", parts);
    }

    // ------------------------------------------------------------------ maths

    private KpiRow Kpi(string key, string name, string unit, double? current, string comparison, double? defaultTarget)
    {
        var target = double.TryParse(configuration[$"Dashboard:KpiTargets:{key}"], CultureInfo.InvariantCulture, out var configured) ? configured : defaultTarget;
        return new KpiRow(key, name, unit, current, comparison, target,
            current is null || target is null ? null : (comparison == AtLeast ? current >= target : current <= target) ? "On Target" : "Off Target");
    }

    private static KpiCard Card(double? value, double? before) =>
        new(value, "%", value is null || before is null ? null : Math.Round(value.Value - before.Value, 1), "pts");

    private static double? Average(IEnumerable<double?> values) => values.OfType<double>().ToList() is { Count: > 0 } known ? Math.Round(known.Average(), 1) : null;

    private static double? Ratio(double part, double total) => total <= 0 ? null : Math.Round(100 * part / total, 1);

    private static string Text(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    private static bool Is(string? value, params string[] options) =>
        value is not null && options.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase);
}
