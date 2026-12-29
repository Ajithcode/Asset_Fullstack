using System.Globalization;
using A360.Dashboard.Api.Contracts;
using A360.Dashboard.Api.Scope;
using A360.Dashboard.Repository.Executive;
using A360.Dashboard.Repository.Scope;

namespace A360.Dashboard.Api.Executive;

/// <summary>
/// Dashboard › Executive Dashboard, worked out from the records of the other services. Read-only.
/// <list type="bullet">
/// <item>assets = the register as it is now; Total Assets compares with those registered before the period;</item>
/// <item>with issues = under maintenance or out of service;</item>
/// <item>open work orders = open at the end of the period (now), compared with those open when it started;</item>
/// <item>PM compliance = completed ÷ preventive work orders scheduled in the period, as in Reports › Maintenance Analytics;</item>
/// <item>utilization = running ÷ (running + idle) time recorded by Tracking.</item>
/// </list>
/// A figure without data is null, never 0 or an assumed value.
/// </summary>
public sealed class ExecutiveDashboardService(IExecutiveDashboardRepository repository, DashboardScopeLoader scopes)
{
    public const string High = "High";
    public const string Medium = "Medium";
    public const string Low = "Low";
    public static readonly string[] Priorities = [High, Medium, Low];

    private const string InService = "in-service";
    private const string UnderMaintenance = "under-maintenance";
    private const string OutOfService = "out-of-service";
    private const string Stored = "storage-disposed";
    private const string Other = "other";

    private const int MaintenanceDueSoonDays = 3;

    private static readonly (string Key, string Name)[] StatusGroups =
        [(InService, "In Service"), (UnderMaintenance, "Under Maintenance"), (OutOfService, "Out of Service"), (Stored, "In Storage / Disposed"), (Other, "Other")];

    /// <summary>The whole dashboard, or the errors when the chosen organization or site does not exist.</summary>
    public async Task<(ExecutiveDashboardResponse? Dashboard, Dictionary<string, string[]>? Errors)> GetAsync(
        string? clientId, DashboardFilterQuery query, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var period = query.Period(now);
        var (scope, allAssets, errors) = await scopes.LoadAsync(clientId, query, ct);
        if (errors is not null) return (null, errors);

        var ordersTask = repository.GetWorkOrdersAsync(clientId, period.Previous.From, ct);
        var utilizationTask = repository.GetUtilizationAsync(clientId, period.Previous.From, period.To, ct);
        await Task.WhenAll(ordersTask, utilizationTask);

        var assets = allAssets.Where(scope.Covers).ToList();
        var orders = ordersTask.Result.Where(o => scope.Covers(o.AssetId, o.Site)).ToList();
        var usage = utilizationTask.Result.Where(u => scope.Covers(u.AssetId, u.SiteName)).ToList();
        var alerts = await AlertsAsync(clientId, scope, orders, period, now, ct);

        var openAt = period.To < now ? period.To : now;
        var open = orders.Where(o => IsOpenAt(o, openAt)).ToList();
        var openChange = Change(open.Count, orders.Count(o => IsOpenAt(o, period.From)));

        var maintenance = Maintenance(orders, period, now);
        var utilization = Utilization(usage.Where(u => period.Contains(u.Date)));
        var utilizationChange = Points(utilization, Utilization(usage.Where(u => period.Previous.Contains(u.Date))));

        var statuses = assets.GroupBy(a => StatusOf(a.Status)).ToDictionary(g => g.Key, g => g.Count());
        var inService = statuses.GetValueOrDefault(InService);
        var withIssues = assets.Count(HasIssue);

        var response = new ExecutiveDashboardResponse(
            period.From,
            period.To,
            now,
            new ExecutiveCards(
                new ExecutiveKpi(assets.Count, "assets", null, Change(assets.Count, assets.Count(a => a.CreatedAt is null || a.CreatedAt < period.From)), "%"),
                new ExecutiveKpi(inService, "assets", Percent(inService, assets.Count)),
                new ExecutiveKpi(withIssues, "assets", Percent(withIssues, assets.Count), HigherIsBetter: false),
                new ExecutiveKpi(open.Count, "work orders", null, openChange, "%", HigherIsBetter: false),
                new ExecutiveKpi(maintenance.Compliance, "%", null, maintenance.Change, "pts"),
                new ExecutiveKpi(utilization, "%", null, utilizationChange, "pts")),
            new ExecutiveStatusWidget(assets.Count, Slices(StatusGroups, statuses, assets.Count, always: 4)),
            new ExecutiveWorkOrderWidget(open.Count, openChange,
                Slices(WorkOrderRules.Types, open.GroupBy(o => WorkOrderRules.TypeOf(o.WorkType)).ToDictionary(g => g.Key, g => g.Count()), open.Count, always: WorkOrderRules.TypesAlwaysShown)),
            maintenance,
            new ExecutiveUtilizationWidget(utilization, utilizationChange, Trend(usage, period)),
            Categories(assets),
            Sites(scope, assets, open, usage.Where(u => period.Contains(u.Date)).ToList()),
            new ExecutiveAlertsWidget(alerts.Count, Priorities.Select(p => new ExecutiveAlertCount(p, alerts.Count(a => a.Priority == p))).ToList()),
            Insights(assets.Count, withIssues, openChange, maintenance, utilization, utilizationChange));

        return (response, null);
    }

    /// <summary>The alerts counted by the Alerts &amp; Notifications widget, newest first.</summary>
    public async Task<(List<ExecutiveAlert>? Alerts, Dictionary<string, string[]>? Errors)> GetAlertsAsync(
        string? clientId, DashboardFilterQuery query, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var (scope, _, errors) = await scopes.LoadAsync(clientId, query, ct);
        if (errors is not null) return (null, errors);

        var orders = (await repository.GetWorkOrdersAsync(clientId, now, ct)).Where(o => scope.Covers(o.AssetId, o.Site)).ToList();
        return (await AlertsAsync(clientId, scope, orders, query.Period(now), now, ct), null);
    }

    // ------------------------------------------------------------------ assets

    private static string StatusOf(string? status) => status?.Trim().ToLowerInvariant() switch
    {
        "active" or "in service" or "operational" or "in use" or "installed" or "commissioned" or "standby" => InService,
        "under maintenance" or "in repair" or "under repair" or "maintenance" => UnderMaintenance,
        "out of service" or "inactive" or "faulty" or "lost" => OutOfService,
        "in storage" or "idle" or "disposed" or "retired" or "scrapped" => Stored,
        _ => Other
    };

    private static bool HasIssue(ScopeAsset asset) => StatusOf(asset.Status) is UnderMaintenance or OutOfService;

    private static List<ExecutiveSlice> Categories(List<ScopeAsset> assets) => assets
        .GroupBy(a => a.Category ?? "Uncategorized", StringComparer.OrdinalIgnoreCase)
        .Select(g => new ExecutiveSlice(g.Key, g.Key, g.Count(), Percent(g.Count(), assets.Count) ?? 0))
        .OrderByDescending(s => s.Count).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// <summary>Every site with assets, most first; assets without a site come last as "Unassigned".</summary>
    private static List<ExecutiveSiteRow> Sites(DashboardScope scope, List<ScopeAsset> assets, List<ExecutiveWorkOrder> open, List<ExecutiveUtilization> usage)
    {
        var ordersBySite = open.ToLookup(o => scope.SiteOf(o.AssetId, o.Site)?.Id);
        var usageBySite = usage.ToLookup(u => scope.SiteOf(u.AssetId, u.SiteName)?.Id);

        return assets
            .GroupBy(a => scope.SiteOf(a)?.Id)
            .Select(g =>
            {
                var located = g.Where(a => a.Latitude is not null && a.Longitude is not null).ToList();
                return new ExecutiveSiteRow(
                    g.Key,
                    scope.SiteOf(g.First())?.Name ?? "Unassigned",
                    g.Count(),
                    g.Count(a => StatusOf(a.Status) == InService),
                    g.Count(HasIssue),
                    ordersBySite[g.Key].Count(),
                    Utilization(usageBySite[g.Key]),
                    located.Count == 0 ? null : Math.Round(located.Average(a => a.Latitude!.Value), 6),
                    located.Count == 0 ? null : Math.Round(located.Average(a => a.Longitude!.Value), 6));
            })
            .OrderBy(s => s.Id is null).ThenByDescending(s => s.TotalAssets).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    // ------------------------------------------------------------------ work orders

    private static bool IsCompleted(ExecutiveWorkOrder order) => WorkOrderRules.IsCompleted(order.Status);

    private static bool IsFinished(ExecutiveWorkOrder order) => WorkOrderRules.IsFinished(order.Status);

    private static bool IsOpenAt(ExecutiveWorkOrder order, DateTime at) =>
        (order.CreatedAt is null || order.CreatedAt <= at)
        && (!IsFinished(order) || (order.ActualEndDate ?? order.UpdatedAt ?? order.CreatedAt) > at);

    private static bool IsOverdue(ExecutiveWorkOrder order, DateTime now) => !IsFinished(order) && (order.DueDate ?? order.ScheduledDate) < now;

    private static ExecutiveMaintenanceWidget Maintenance(List<ExecutiveWorkOrder> orders, DashboardPeriod period, DateTime now)
    {
        List<ExecutiveWorkOrder> ScheduledIn(DashboardPeriod p) => orders
            .Where(o => WorkOrderRules.TypeOf(o.WorkType) == WorkOrderRules.Preventive && (IsCompleted(o) || !IsFinished(o)) && p.Contains(o.ScheduledDate ?? o.CreatedAt))
            .ToList();
        static double? Compliance(List<ExecutiveWorkOrder> scheduled) => Percent(scheduled.Count(IsCompleted), scheduled.Count);

        var scheduled = ScheduledIn(period);
        var compliance = Compliance(scheduled);
        return new ExecutiveMaintenanceWidget(
            compliance, Points(compliance, Compliance(ScheduledIn(period.Previous))), scheduled.Count(IsCompleted), scheduled.Count, scheduled.Count(o => IsOverdue(o, now)));
    }

    // ------------------------------------------------------------------ utilization

    private static double? Utilization(IEnumerable<ExecutiveUtilization> usage)
    {
        double running = 0, total = 0;
        foreach (var day in usage)
        {
            running += day.RunningMinutes;
            total += day.RunningMinutes + day.IdleMinutes;
        }

        return Percent(running, total);
    }

    private static List<ExecutiveTrendPoint> Trend(List<ExecutiveUtilization> usage, DashboardPeriod period) => period.Intervals()
        .Select(i => new ExecutiveTrendPoint(i.Label, i.From, i.To, Utilization(usage.Where(u => u.Date >= i.From && u.Date < i.To))))
        .ToList();

    // ------------------------------------------------------------------ alerts and insights

    /// <summary>
    /// What needs attention, with the mobile feed's sources and severities: unresolved IoT alerts and failed inspections of the
    /// period, plus work orders overdue, maintenance due within 3 days and spare parts low on stock now. Spare parts have no
    /// site, so they are left out when an organization or site is chosen.
    /// </summary>
    private async Task<List<ExecutiveAlert>> AlertsAsync(
        string? clientId, DashboardScope scope, List<ExecutiveWorkOrder> orders, DashboardPeriod period, DateTime now, CancellationToken ct)
    {
        var iotTask = repository.GetUnresolvedIoTAlertsAsync(clientId, period.From, period.To, ct);
        var inspectionsTask = repository.GetFailedInspectionsAsync(clientId, period.From, period.To, ct);
        var pmTask = repository.GetPmSchedulesDueAsync(clientId, now, now.AddDays(MaintenanceDueSoonDays), ct);
        var partsTask = scope.IsEverything ? repository.GetLowStockPartsAsync(clientId, ct) : Task.FromResult<IReadOnlyList<ExecutiveLowStockPart>>([]);
        await Task.WhenAll(iotTask, inspectionsTask, pmTask, partsTask);

        var alerts = new List<ExecutiveAlert>();

        alerts.AddRange(iotTask.Result.Where(a => scope.Covers(a.AssetId, a.SiteId, a.SiteName)).Select(a => new ExecutiveAlert(
            a.Id, "IoT", PriorityOf(a.Severity), a.EventType ?? "Alert", a.Message, a.AssetId, a.AssetName ?? scope.FindAsset(a.AssetId)?.Name, a.RaisedAt)));

        alerts.AddRange(orders.Where(o => !IsFinished(o) && o.DueDate < now).Select(o => new ExecutiveAlert(
            o.Id, "WorkOrder", Is(o.Priority, "Critical", "Emergency", "Urgent") ? High : Medium, "Work order overdue", o.WorkOrderId,
            o.AssetId, o.AssetName ?? scope.FindAsset(o.AssetId)?.Name, o.DueDate!.Value)));

        alerts.AddRange(inspectionsTask.Result.Where(i => scope.Covers(i.AssetId, i.SiteName)).Select(i => new ExecutiveAlert(
            i.Id, "Inspection", High, "Inspection failed", i.Title ?? i.Code, i.AssetId, i.AssetName ?? scope.FindAsset(i.AssetId)?.Name, i.At)));

        alerts.AddRange(partsTask.Result.Select(p => new ExecutiveAlert(
            p.Id, "SparePart", p.InStock <= 0 ? High : Medium, "Spare part low on stock",
            string.Create(CultureInfo.InvariantCulture, $"{p.Name ?? p.PartId}: {p.InStock} in stock (minimum {p.Minimum})"), null, null, p.UpdatedAt ?? now)));

        alerts.AddRange(pmTask.Result.Where(s => scope.Covers(s.AssetId, s.Location)).Select(s => new ExecutiveAlert(
            s.Id, "Maintenance", Medium, "Maintenance due soon", string.Create(CultureInfo.InvariantCulture, $"Due {s.NextDueDate:d MMM yyyy}"),
            s.AssetId, s.AssetName ?? scope.FindAsset(s.AssetId)?.Name, s.NextDueDate.AddDays(-MaintenanceDueSoonDays))));

        return alerts.OrderByDescending(a => a.OccurredAt).ThenBy(a => a.Id, StringComparer.Ordinal).ToList();
    }

    private static string PriorityOf(string? severity) =>
        Is(severity, "Critical", "High", "Emergency", "Major") ? High : Is(severity, "Warning", "Medium", "Minor") ? Medium : Low;

    /// <summary>One sentence per figure that has data.</summary>
    private static List<ExecutiveInsight> Insights(
        int total, int withIssues, double? openChange, ExecutiveMaintenanceWidget maintenance, double? utilization, double? utilizationChange)
    {
        static string Tone(double? change, bool higherIsBetter = true) =>
            change is null or 0 ? "neutral" : change > 0 == higherIsBetter ? "positive" : "negative";
        static string N(double? value) => Math.Abs(value ?? 0).ToString("0.#", CultureInfo.InvariantCulture);

        var insights = new List<ExecutiveInsight>();

        if (utilization is not null)
        {
            insights.Add(new("utilization", Tone(utilizationChange), utilizationChange switch
            {
                > 0 => $"Asset utilization improved by {N(utilizationChange)} points",
                < 0 => $"Asset utilization dropped by {N(utilizationChange)} points",
                _ => $"Asset utilization at {N(utilization)}%"
            }));
        }

        if (maintenance.Compliance is { } compliance)
        {
            var arrow = maintenance.Change switch { > 0 => $" (↑ {N(maintenance.Change)} points)", < 0 => $" (↓ {N(maintenance.Change)} points)", _ => string.Empty };
            insights.Add(new("pm-compliance", Tone(maintenance.Change), $"PM compliance at {N(compliance)}%{arrow}"));
        }

        if (openChange is not null)
        {
            insights.Add(new("work-orders", Tone(openChange, higherIsBetter: false), openChange switch
            {
                > 0 => $"Open work orders increased by {N(openChange)}%",
                < 0 => $"Open work orders decreased by {N(openChange)}%",
                _ => "Open work orders unchanged"
            }));
        }

        if (total > 0)
        {
            insights.Add(new("attention", withIssues > 0 ? "negative" : "positive", withIssues switch
            {
                0 => "No assets need attention",
                1 => $"1 asset needs attention ({N(Percent(1, total))}% of total)",
                _ => $"{withIssues} assets need attention ({N(Percent(withIssues, total))}% of total)"
            }));
        }

        return insights;
    }

    // ------------------------------------------------------------------ maths

    /// <summary>The groups in display order: the first <paramref name="always"/> ones always, the others only when they have a count.</summary>
    private static List<ExecutiveSlice> Slices((string Key, string Name)[] groups, Dictionary<string, int> counts, int total, int always) => groups
        .Select((g, index) => (g.Key, g.Name, Count: counts.GetValueOrDefault(g.Key), Keep: index < always))
        .Where(g => g.Keep || g.Count > 0)
        .Select(g => new ExecutiveSlice(g.Key, g.Name, g.Count, Percent(g.Count, total) ?? 0))
        .ToList();

    private static double? Percent(double part, double total) => total <= 0 ? null : Math.Round(100 * part / total, 1);

    private static double? Change(double current, double before) => before <= 0 ? null : Math.Round(100 * (current - before) / before, 1);

    private static double? Points(double? current, double? before) => current is null || before is null ? null : Math.Round(current.Value - before.Value, 1);

    private static bool Is(string? value, params string[] options) =>
        value is not null && options.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase);
}
