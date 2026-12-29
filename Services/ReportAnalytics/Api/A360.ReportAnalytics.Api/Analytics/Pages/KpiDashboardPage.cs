using A360.ReportAnalytics.Api.Contracts;
using A360.ReportAnalytics.Domain.Entities;
using A360.ReportAnalytics.Repository.Repositories;
using static A360.ReportAnalytics.Api.Analytics.Pages.AnalyticsMath;

namespace A360.ReportAnalytics.Api.Analytics.Pages;

/// <summary>A KPI as defined (catalogue entry with the tenant's own settings applied), without its value.</summary>
public sealed record KpiCatalogEntry(
    string Id, string Name, string Module, string Unit, double Target, string Direction, bool Flow, string Info, string? Owner = null, DateTime? DueDate = null, bool Custom = false,
    double? EnteredValue = null);

/// <summary>Change is in % against the period before. Status: On Track, Watch, At Risk, Over Budget or No Data (no value, or no budget set for an amount).</summary>
public sealed record KpiRow(
    string Id, string Name, string Module, string Unit, double? Value, double? PreviousValue, double? Change, double Target, string Direction, string Status, string? Owner,
    bool Flow, int? DueInDays, string Info, bool Custom);

public sealed record KpiDashboardView(IReadOnlyList<KpiRow> Kpis);

public sealed record KpiHistorySeries(string Id, IReadOnlyList<double?> Values);

public static class KpiCatalog
{
    public static readonly string[] Modules = ["Asset", "Maintenance", "Inspection", "Inventory", "Operations", "Compliance", "Financial"];
    public static readonly string[] Units = ["%", "count", "AED", "x", "hrs"];
    public static readonly string[] Directions = ["higher", "lower"];

    /// <summary>The screen's KPIs, with its default targets. An amount without a target is measured against the recorded budget, when there is one.</summary>
    public static readonly IReadOnlyList<KpiCatalogEntry> BuiltIn =
    [
        new("health", "Asset Health Score", "Asset", "%", 85, "higher", false, "Weighted condition score across monitored assets"),
        new("utilization", "Asset Utilization", "Asset", "%", 80, "higher", false, "Productive hours ÷ available hours"),
        new("availability", "Asset Availability", "Asset", "%", 95, "higher", false, "Share of time assets were available for use"),
        new("mtbf", "MTBF", "Asset", "hrs", 1200, "higher", false, "Mean time between failures"),
        new("prediction", "Prediction Accuracy", "Asset", "%", 90, "higher", false, "Predicted failures confirmed by inspection or breakdown"),
        new("missing", "Missing Assets", "Asset", "count", 40, "lower", false, "Assets not located in the last audit or scan"),
        new("pm", "Preventive Compliance", "Maintenance", "%", 90, "higher", false, "Preventive work orders completed on schedule"),
        new("openWo", "Open Work Orders", "Maintenance", "count", 100, "lower", false, "Work orders not yet closed"),
        new("overdueWo", "Overdue Work Orders", "Maintenance", "count", 15, "lower", false, "Open work orders past their due date"),
        new("mttr", "MTTR", "Maintenance", "hrs", 8, "lower", false, "Mean time to repair"),
        new("cost", "Maintenance Cost", "Maintenance", "AED", 0, "lower", true, "Maintenance spend against budget"),
        new("inspection", "Inspection Completion", "Inspection", "%", 95, "higher", false, "Completed ÷ due inspections"),
        new("openFindings", "Open Findings", "Inspection", "count", 130, "lower", false, "Inspection findings not yet closed"),
        new("criticalFindings", "Critical Findings", "Inspection", "count", 10, "lower", false, "Open findings rated critical"),
        new("turnover", "Inventory Turnover", "Inventory", "x", 6, "higher", false, "Cost of goods issued ÷ average stock value"),
        new("accuracy", "Stock Accuracy", "Inventory", "%", 98, "higher", false, "Cycle-count matches ÷ items counted"),
        new("reorder", "Items Below Reorder", "Inventory", "count", 200, "lower", false, "Stock items under their reorder point"),
        new("oee", "Overall Equipment Effectiveness", "Operations", "%", 85, "higher", false, "Availability × performance × quality"),
        new("onTime", "On-Time Production", "Operations", "%", 95, "higher", false, "Production orders completed by their due date"),
        new("telemetry", "Telemetry Availability", "Operations", "%", 97, "higher", false, "Connected assets reporting within their interval"),
        new("alerts", "Active IoT Alerts", "Operations", "count", 40, "lower", false, "IoT alerts not yet resolved"),
        new("compliance", "Compliance Score", "Compliance", "%", 90, "higher", false, "Share of completed inspections that passed"),
        new("capa", "CAPA Closure Rate", "Compliance", "%", 90, "higher", false, "Corrective actions closed ÷ raised"),
        new("overdueCapa", "Overdue CAPA Actions", "Compliance", "count", 5, "lower", false, "Corrective actions past due"),
        new("expiring", "Expiring Certifications", "Compliance", "count", 20, "lower", false, "Permits and certificates expiring within 90 days"),
        new("capex", "Capital Expenditure", "Financial", "AED", 0, "lower", true, "Capex spend against the approved budget"),
        new("opex", "Operating Expenditure", "Financial", "AED", 0, "lower", true, "Asset operating spend against budget"),
        new("inventoryValue", "Inventory Value", "Financial", "AED", 0, "lower", false, "Stock on hand at cost vs. the holding ceiling"),
        new("wip", "WIP Value", "Financial", "AED", 0, "lower", false, "Work in progress at cost vs. the ceiling")
    ];

    public static List<KpiCatalogEntry> Merge(IReadOnlyList<KpiDefinition> own) =>
    [
        .. BuiltIn.Select(entry => own.FirstOrDefault(kpi => !kpi.IsCustom && kpi.KpiId == entry.Id) is { } changed
            ? entry with { Name = changed.Name, Target = changed.Target, Direction = Directions.Contains(changed.Direction) ? changed.Direction : entry.Direction, Owner = changed.Owner, DueDate = changed.DueDate } : entry),
        .. own.Where(kpi => kpi.IsCustom).Select(kpi => new KpiCatalogEntry(
            kpi.KpiId, kpi.Name, kpi.Module, kpi.Unit, kpi.Target, kpi.Direction, false, "Entered by hand", kpi.Owner, kpi.DueDate, true, kpi.Value))
    ];

    /// <summary>The screen's own rule: within 3% (higher) or 5% (lower) of the target is Watch.</summary>
    public static string StatusOf(double? value, double target, string direction, string unit) =>
        value is not { } now || unit == "AED" && target <= 0 ? "No Data"
        : direction == "higher" ? now >= target ? "On Track" : now >= target * 0.97 ? "Watch" : "At Risk"
        : now <= target ? "On Track" : unit == "AED" ? "Over Budget" : now <= target * 1.05 ? "Watch" : "At Risk";
}

/// <summary>
/// KPI Dashboard: every value comes from the analytics page that owns it, so the two always agree. Stock, inspection and compliance
/// records name no business unit; with that filter on, their KPIs have no value instead of the whole company's.
/// </summary>
public sealed class KpiDashboardPage(
    InventoryAnalyticsPage inventory, FinancialAnalyticsPage financial, ComplianceAnalyticsPage compliance, IoTUtilizationAnalyticsPage iot, PredictiveAnalyticsPage predictive) : IAnalyticsPage
{
    public string Key => "kpi-dashboard";

    public string Title => "KPI Dashboard";

    public string ViewPrefix => "KAV";

    public IReadOnlyList<string> FilterNames { get; } = ["organization", "location", "businessUnit"];

    /// <summary>Loaded per request; set by the endpoints because definitions belong to the tenant.</summary>
    public const string DefinitionsCollection = "KpiDefinition";

    private sealed record Values(IReadOnlyDictionary<string, double?> ByKpi, double MaintenanceBudget);

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> FilterOptionsAsync(AnalyticsPageContext context)
    {
        var options = await context.Data.GetFilterOptionsAsync(context.TenantId, context.ClientId, context.CancellationToken);
        var units = (await context.ReadAsync(DashboardDataRepository.AssetCollection, null, "classification.business_unit")).Select(asset => asset.Text("classification.business_unit"));
        return new Dictionary<string, IReadOnlyList<string>>
        {
            ["organization"] = options.Organizations.Select(option => option.Label).ToList(),
            ["location"] = options.Locations.Select(option => option.Label).ToList(),
            ["businessUnit"] = units.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList()
        };
    }

    public async Task<AnalyticsPageResult> BuildAsync(AnalyticsPageContext context)
    {
        var current = await ValuesAsync(context);
        var previous = await ValuesAsync(context.Previous());
        var rows = (await DefinitionsAsync(context)).Select(entry =>
        {
            var value = entry.Custom ? entry.EnteredValue : current.ByKpi.GetValueOrDefault(entry.Id);
            var before = entry.Custom ? null : previous.ByKpi.GetValueOrDefault(entry.Id);
            var target = entry is { Id: "cost", Target: <= 0 } ? current.MaintenanceBudget : entry.Target;
            return new KpiRow(entry.Id, entry.Name, entry.Module, entry.Unit, value, before, value is null || before is null or 0 ? null : Round((value.Value - before.Value) / Math.Abs(before.Value) * 100, 1),
                target, entry.Direction, KpiCatalog.StatusOf(value, target, entry.Direction, entry.Unit), entry.Owner, entry.Flow,
                entry.DueDate is null ? null : DaysUntil(entry.DueDate.Value, context.UtcNow), entry.Info, entry.Custom);
        }).ToList();

        return new AnalyticsPageResult(
            new KpiDashboardView(rows),
            rows.Select(row => new AnalyticsMetric(row.Id, row.Name, row.Value, row.Unit switch { "%" => "percent", "AED" => "currency", "hrs" => "hours", _ => "number" }, row.Unit != "%")).ToList(),
            [new("KPIs", ["KPI", "Module", "Value", "Unit", "Target", "Status", "Change (%)", "Owner"],
                rows.Select(row => (object?[])[row.Name, row.Module, row.Value, row.Unit, row.Target, row.Status, row.Change, row.Owner]))],
            context.Notes([
                "Operating expenditure",
                .. context.Filter("businessUnit") is null ? Array.Empty<string>() : ["Inventory, inspection and compliance KPIs per business unit"]
            ]));
    }

    public static Task<List<KpiCatalogEntry>> DefinitionsAsync(AnalyticsPageContext context) => context.SharedAsync("kpi.definitions", async () =>
        KpiCatalog.Merge((await context.ReadAsync(DefinitionsCollection)).Where(row => row.Text("tenant_id") == context.TenantId && row.Text("client_id") == context.ClientId)
            .Select(row => MongoDB.Bson.Serialization.BsonSerializer.Deserialize<KpiDefinition>(row)).ToList()));

    /// <summary>
    /// Values for each of the last months (the current one so far included), for the tiles' small trend lines. MonthsBack ends the range that
    /// many months earlier, for the period before.
    /// </summary>
    public async Task<(IReadOnlyList<string> Labels, IReadOnlyList<KpiHistorySeries> Series)> HistoryAsync(AnalyticsPageContext context, int months, int monthsBack = 0)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(context.UtcNow, context.Period.Zone));
        var first = new DateOnly(today.Year, today.Month, 1).AddMonths(1 - months - monthsBack);
        var labels = new List<string>();
        var values = new List<Values>();
        for (var i = 0; i < months; i++)
        {
            var month = first.AddMonths(i);
            labels.Add(month.ToString("MMM yyyy", System.Globalization.CultureInfo.InvariantCulture));
            values.Add(await ValuesAsync(context.For(DashboardPeriods.Resolve(
                InteractiveDashboardOptions.CustomDatePreset, month, month.AddMonths(1).AddDays(-1), context.Period.Zone, context.Period.TimeZone, context.UtcNow))));
        }

        return (labels, KpiCatalog.BuiltIn.Select(entry => new KpiHistorySeries(entry.Id, values.Select(value => value.ByKpi.GetValueOrDefault(entry.Id)).ToList())).ToList());
    }

    private Task<Values> ValuesAsync(AnalyticsPageContext context) => context.SharedAsync($"kpi.values.{context.Period.From:yyyyMMdd}-{context.Period.To:yyyyMMdd}", async () =>
    {
        var (scope, period, now, stop) = (context.Scope, context.Period, context.UtcNow, context.CancellationToken);
        var values = new Dictionary<string, double?>();

        var assets = AssetPerformanceCalculator.LoadAsync(context.Data, scope, period, new AssetPerformanceThresholds(AssetPerformanceOptions.DefaultHealthThreshold, AssetPerformanceOptions.DefaultUtilizationTarget), now, stop);
        var maintenance = MaintenanceAnalyticsCalculator.LoadAsync(context.Data, scope, period,
            new MaintenanceAnalyticsSettings(null, MaintenanceAnalyticsOptions.DefaultComplianceTarget, null, MaintenanceAnalyticsOptions.DefaultFailureHealthThreshold), now, stop);
        var production = ProductionAnalyticsCalculator.LoadAsync(context.Data, scope, period,
            new ProductionAnalyticsSettings(null, null, null, null, ProductionAnalyticsOptions.DefaultUtilizationTarget, null, ProductionAnalyticsOptions.DefaultAtRiskGap), now, stop);
        await Task.WhenAll(assets, maintenance, production);

        var asset = (await assets).Summary();
        values["health"] = asset.AverageHealthScore.Value;
        values["utilization"] = asset.UtilizationRate.Value;
        values["availability"] = asset.Availability.Value;
        values["mtbf"] = asset.Mtbf.Value;
        var work = (await maintenance).Summary();
        values["pm"] = work.PreventiveCompliance.Value;
        values["openWo"] = work.OpenWorkOrders.Value;
        values["mttr"] = work.Mttr.Value;
        values["cost"] = work.MaintenanceCost.Value;
        var orders = (await production).Summary();
        values["oee"] = orders.Oee.Value;
        values["onTime"] = orders.OnTimeCompletion.Value;
        values["wip"] = orders.WipValue.Value;

        var index = await context.AssetsAsync();
        var end = context.EndUtc;
        values["overdueWo"] = (await context.ReadAsync(DashboardDataRepository.WorkOrderCollection, null, "asset_id", "status", "due_date", "created_at", "actual_end_date", "updated_at"))
            .Where(order => (!index.Filtered || index.Find(order.Text("asset_id")) is not null) && !Has(order.Text("status"), "cancel"))
            .Count(order => order.Date("due_date") < end && !(order.Date("created_at") >= end)
                && (!Has(order.Text("status"), "complete", "closed") || (order.Date("actual_end_date") ?? order.Date("updated_at")) >= end));
        values["missing"] = (await context.ReadAsync("asset_audit_results", null, "asset_registration_id", "result", "verified_at"))
            .Where(result => result.Date("verified_at") < end && index.Find(result.Text("asset_registration_id")) is not null)
            .GroupBy(result => index.Find(result.Text("asset_registration_id"))!.MongoId)
            .Count(group => Has(group.MaxBy(result => result.Date("verified_at"))!.Text("result"), "missing", "not found"));

        async Task Take(IAnalyticsPage page, params (string Kpi, string Metric)[] wanted)
        {
            var metrics = (await page.BuildAsync(context)).Metrics;
            foreach (var (kpi, metric) in wanted)
            {
                values[kpi] = metrics.First(row => row.Key == metric).Value;
            }
        }

        var money = await financial.BuildAsync(context);
        values["capex"] = money.Metrics.First(row => row.Key == "capex").Value;
        await Take(predictive, ("prediction", "accuracy"));
        await Take(iot, ("telemetry", "availability"), ("alerts", "alerts"));
        if (context.Filter("businessUnit") is null)
        {
            await Take(inventory, ("turnover", "turnover"), ("accuracy", "stock-accuracy"), ("reorder", "below-reorder"), ("inventoryValue", "inventory-value"));
            await Take(compliance, ("compliance", "compliance-score"), ("capa", "capa-rate"), ("overdueCapa", "overdue-capa"), ("expiring", "expiring"),
                ("openFindings", "open-findings"), ("criticalFindings", "critical-findings"), ("inspection", "inspection-completion"));
        }

        return new Values(values, ((FinancialAnalyticsView)money.View).Budget);
    });
}
