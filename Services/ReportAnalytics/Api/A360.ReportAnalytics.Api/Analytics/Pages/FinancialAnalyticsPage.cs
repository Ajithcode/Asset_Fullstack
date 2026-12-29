using MongoDB.Bson;
using A360.ReportAnalytics.Repository.Repositories;
using static A360.ReportAnalytics.Api.Analytics.Pages.AnalyticsMath;

namespace A360.ReportAnalytics.Api.Analytics.Pages;

public sealed record CostCenterRow(string Code, string Name, double Budget, double Actual, double Variance, double? Utilization, string Status);

public sealed record SiteMaintenanceRow(string Site, double Labour, double Parts, double Contractor, double Total);

/// <summary>PlannedTco is the purchase cost plus the maintenance budget to date; null without a budget.</summary>
public sealed record AssetCostRow(
    string Id, string Name, string? Category, string? Site, double Acquisition, double Maintenance, double Depreciation, double Tco, double? Hours, double? CostPerHour,
    double? PlannedTco, double? LifecyclePct);

public sealed record CategoryCostRow(string Name, double Value);

public sealed record DisposalCandidateRow(string Id, string Name, string? Category, string? Site, double? Utilization, double Recoverable, string Request, string? Status);

/// <summary>
/// All amounts in AED. Tco has one row per component in TcoComponents. Depreciation spreads the purchase cost, so it is shown on its own
/// row but left out of TcoCumulative and TcoTotal, which would otherwise count the purchase twice.
/// </summary>
public sealed record FinancialAnalyticsView(
    IReadOnlyList<string> Labels,
    bool HasScope,
    double TotalAssetValue,
    double Maintenance,
    double Capex,
    double? Opex,
    double NetBookValue,
    IReadOnlyList<string> TcoComponents,
    IReadOnlyList<IReadOnlyList<double>> Tco,
    IReadOnlyList<double> TcoCumulative,
    double TcoTotal,
    IReadOnlyList<CategoryCostRow> CategoryCosts,
    IReadOnlyList<double> Depreciation,
    IReadOnlyList<double> Accumulated,
    IReadOnlyList<CostCenterRow> CostCenters,
    double Budget,
    double Spend,
    IReadOnlyList<SiteMaintenanceRow> SiteMaintenance,
    IReadOnlyList<AssetCostRow> Assets,
    int AssetsTotal,
    IReadOnlyList<object> CapexRequests,
    IReadOnlyList<DisposalCandidateRow> Disposals);

/// <summary>
/// Financial Analytics from purchase details on the asset register (Asset service), maintenance cost records (Maintenance), cost centres
/// (Contracts) and disposal requests. Depreciation is straight line over the asset's useful life.
/// </summary>
public sealed class FinancialAnalyticsPage : IAnalyticsPage
{
    private const int MaxAssetRows = 500;
    private const string NoCenter = "Unassigned";
    private static readonly string[] Components = ["Acquisition", "Maintenance", "Operating & Energy", "Depreciation", "Downtime", "Disposal"];

    public string Key => "financial-analytics";

    public string Title => "Financial Analytics";

    public string ViewPrefix => "FAV";

    public IReadOnlyList<string> FilterNames { get; } = ["organization", "location", "category", "costCenter"];

    private sealed record Holding(DashboardAsset Asset, double Cost, DateTime? Purchased, double? LifeDays, string? CostCenter, DateTime? Disposed)
    {
        public double DepreciationUpTo(DateTime at)
        {
            var end = Disposed < at ? Disposed.Value : at;
            return Purchased is null || LifeDays is not > 0 || end <= Purchased ? 0 : Cost * Math.Min(1, (end - Purchased.Value).TotalDays / LifeDays.Value);
        }

        public bool HeldAt(DateTime at) => (Purchased is null || Purchased < at) && (Disposed is null || Disposed >= at);
    }

    private sealed record Spend(Holding Holding, DateTime At, double Total, double Labour, double Parts, double Budget);

    private sealed record Ledger(IReadOnlyList<Holding> Holdings, IReadOnlyList<Spend> Costs, IReadOnlyDictionary<string, string> CenterNames, IReadOnlyList<BsonDocument> Disposals, AssetIndex Index);

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> FilterOptionsAsync(AnalyticsPageContext context)
    {
        var options = await context.Data.GetFilterOptionsAsync(context.TenantId, context.ClientId, context.CancellationToken);
        return new Dictionary<string, IReadOnlyList<string>>
        {
            ["organization"] = options.Organizations.Select(option => option.Label).ToList(),
            ["location"] = options.Locations.Select(option => option.Label).ToList(),
            ["category"] = options.AssetCategories.Select(option => option.Label).ToList(),
            ["costCenter"] = (await context.ReadAsync("cost_centers")).Select(center => $"{center.Text("code")} {center.Text("name")}".Trim()).Order().ToList()
        };
    }

    public async Task<AnalyticsPageResult> BuildAsync(AnalyticsPageContext context)
    {
        var ledger = await context.SharedAsync("financial.ledger", () => LoadAsync(context));
        var end = context.EndUtc;
        var from = context.Period.FromUtc;
        var buckets = context.Buckets;
        var held = ledger.Holdings.Where(holding => holding.HeldAt(end)).ToList();
        var costs = ledger.Costs.Where(cost => cost.At >= from && cost.At < end).ToList();

        double Acquired(DateTime start, DateTime stop, Func<Holding, bool>? where = null) =>
            ledger.Holdings.Where(holding => holding.Purchased >= start && holding.Purchased < stop && (where is null || where(holding))).Sum(holding => holding.Cost);
        double Depreciated(DateTime start, DateTime stop) => ledger.Holdings.Sum(holding => holding.DepreciationUpTo(stop) - holding.DepreciationUpTo(start));
        double Disposal(DateTime start, DateTime stop) => ledger.Disposals
            .Where(request => request.Date("completion.actual_disposal_date") is { } date && date >= start && date < stop)
            .Sum(request => context.ToAed(request.Number("disposal_cost") ?? 0, request.Text("currency")) ?? 0);

        var acquisition = buckets.Select(bucket => Round(Acquired(bucket.FromUtc, bucket.ToUtc))).ToList();
        var maintenance = buckets.Select(bucket => Round(costs.Where(cost => bucket.Contains(cost.At)).Sum(cost => cost.Total))).ToList();
        var depreciation = buckets.Select(bucket => Round(Depreciated(bucket.FromUtc, bucket.ToUtc))).ToList();
        var disposal = buckets.Select(bucket => Round(Disposal(bucket.FromUtc, bucket.ToUtc))).ToList();
        var zeros = buckets.Select(_ => 0d).ToList();
        IReadOnlyList<IReadOnlyList<double>> tco = [acquisition, maintenance, zeros, depreciation, zeros, disposal];

        var running = 0d;
        var cumulative = buckets.Select((_, i) => running = Round(running + acquisition[i] + maintenance[i] + disposal[i])).ToList();
        var accumulated = buckets.Select(bucket => Round(held.Sum(holding => holding.DepreciationUpTo(bucket.ToUtc)))).ToList();

        var categoryCosts = ledger.Holdings.GroupBy(holding => holding.Asset.Category ?? "Uncategorised", StringComparer.OrdinalIgnoreCase)
            .Select(group => new CategoryCostRow(group.Key, Round(
                group.Where(holding => holding.Purchased >= from && holding.Purchased < end).Sum(holding => holding.Cost)
                + costs.Where(cost => group.Contains(cost.Holding)).Sum(cost => cost.Total))))
            .Where(row => row.Value > 0).OrderByDescending(row => row.Value).ToList();

        var centers = costs.GroupBy(cost => cost.Holding.CostCenter ?? NoCenter, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                double budget = Round(group.Sum(cost => cost.Budget)), actual = Round(group.Sum(cost => cost.Total));
                var used = Percent(actual, budget);
                return new CostCenterRow(group.Key, ledger.CenterNames.GetValueOrDefault(group.Key) ?? group.Key, budget, actual, Round(actual - budget), used,
                    budget == 0 ? "No Budget" : used > 105 ? "Over Budget" : used > 100 ? "At Risk" : "On Track");
            })
            .OrderByDescending(row => row.Actual).ToList();

        var sites = costs.GroupBy(cost => cost.Holding.Asset.Location ?? "Unassigned", StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                double total = group.Sum(cost => cost.Total), labour = group.Sum(cost => cost.Labour), parts = group.Sum(cost => cost.Parts);
                return new SiteMaintenanceRow(group.Key, Round(labour), Round(parts), Round(Math.Max(0, total - labour - parts)), Round(total));
            })
            .OrderByDescending(row => row.Total).ToList();

        var usage = await UsageAsync(context, ledger.Index);
        var spentToDate = ledger.Costs.Where(cost => cost.At < end).ToLookup(cost => cost.Holding);
        var assets = held.Select(holding =>
            {
                var spent = spentToDate[holding].Sum(cost => cost.Total);
                var budget = spentToDate[holding].Sum(cost => cost.Budget);
                var total = holding.Cost + spent;
                double? hours = usage.TryGetValue(holding.Asset.MongoId, out var used) && used.Running > 0 ? Round(used.Running / 60, 1) : null;
                double? planned = budget > 0 ? Round(holding.Cost + budget) : null;
                return new AssetCostRow(holding.Asset.AssetId ?? holding.Asset.MongoId, holding.Asset.AssetName ?? holding.Asset.AssetId ?? "Asset", holding.Asset.Category,
                    holding.Asset.Location, Round(holding.Cost), Round(spent), Round(holding.DepreciationUpTo(end)), Round(total), hours, hours is null ? null : Round(total / hours.Value),
                    planned, planned is null ? null : Percent(total, planned.Value));
            })
            .Where(row => row.Tco > 0).OrderByDescending(row => row.Tco).ToList();

        var disposals = ledger.Disposals
            .Where(request => request.Date("completion.actual_disposal_date") is null && request.Date("completion.completed_at") is null
                              && !Has(request.Text("status"), "cancel", "reject", "complete", "draft", "dispos"))
            .SelectMany(request => request.Items("assets").Select(line => (Request: request, Line: line, Asset: ledger.Index.Find(line.Text("asset_registration_id")))))
            .Where(row => row.Asset is not null)
            .Select(row => new DisposalCandidateRow(
                row.Asset!.AssetId ?? row.Asset.MongoId, row.Asset.AssetName ?? row.Line.Text("asset_name") ?? "Asset", row.Asset.Category, row.Asset.Location,
                usage.TryGetValue(row.Asset.MongoId, out var used) ? Percent(used.Running, used.Running + used.Idle) : null,
                Round(context.ToAed(row.Line.Number("estimated_value") ?? 0, row.Request.Text("currency")) ?? 0),
                row.Request.Text("request_number") ?? row.Request.Key(), row.Request.Text("status")))
            .OrderByDescending(row => row.Recoverable).ToList();

        var assetValue = Round(held.Sum(holding => holding.Cost));
        var netBook = Round(held.Sum(holding => holding.Cost - holding.DepreciationUpTo(end)));
        double maintenanceTotal = Round(costs.Sum(cost => cost.Total)), capex = Round(Acquired(from, end));

        var notes = new List<string> { "Operating & energy cost", "Operating expenditure (opex)", "Downtime cost", "Capital requests (capexRequests)" };
        if (held.Count(holding => holding.Cost > 0 && (holding.Purchased is null || holding.LifeDays is not > 0)) is > 0 and var undepreciated)
        {
            notes.Add($"Depreciation of {undepreciated} asset(s) without a purchase date or useful life");
        }

        var view = new FinancialAnalyticsView(
            context.Labels, ledger.Holdings.Count > 0, assetValue, maintenanceTotal, capex, null, netBook, Components, tco, cumulative, cumulative.LastOrDefault(), categoryCosts,
            depreciation, accumulated, centers, Round(centers.Sum(row => row.Budget)), Round(centers.Sum(row => row.Actual)), sites, assets.Take(MaxAssetRows).ToList(), assets.Count, [], disposals);

        return new AnalyticsPageResult(
            view,
            [
                new("asset-value", "Total Asset Value", assetValue, "currency"), new("maintenance", "Maintenance Cost", maintenanceTotal, "currency"),
                new("capex", "Capital Expenditure", capex, "currency"), new("opex", "Operating Expenditure", null, "currency"), new("nbv", "Net Book Value", netBook, "currency")
            ],
            [
                new("Total Cost of Ownership", ["Period", .. Components, "Cumulative"], buckets.Select((bucket, i) => (object?[])[bucket.Label, .. tco.Select(row => (object?)row[i]), cumulative[i]])),
                new("Cost Centers", ["Code", "Name", "Budget", "Actual", "Variance", "Used (%)", "Status"],
                    centers.Select(row => (object?[])[row.Code, row.Name, row.Budget, row.Actual, row.Variance, row.Utilization, row.Status])),
                new("Maintenance by Site", ["Site", "Labour", "Parts", "Contractor / Other", "Total"], sites.Select(row => (object?[])[row.Site, row.Labour, row.Parts, row.Contractor, row.Total])),
                new("Asset Costs", ["Asset", "Name", "Category", "Site", "Acquisition", "Maintenance", "Depreciation", "Total Cost", "Hours", "Cost / Hour", "Planned", "Lifecycle (%)"],
                    assets.Select(row => (object?[])[row.Id, row.Name, row.Category, row.Site, row.Acquisition, row.Maintenance, row.Depreciation, row.Tco, row.Hours, row.CostPerHour, row.PlannedTco, row.LifecyclePct])),
                new("Disposals", ["Asset", "Name", "Category", "Site", "Utilization (%)", "Recoverable", "Request", "Status"],
                    disposals.Select(row => (object?[])[row.Id, row.Name, row.Category, row.Site, row.Utilization, row.Recoverable, row.Request, row.Status]))
            ],
            context.Notes([.. notes]));
    }

    /// <summary>Purchase cost, depreciation and cost centre of each asset held today, for the Financial export dataset.</summary>
    internal static async Task<Dictionary<string, (double Cost, double Depreciation, string? CostCenter)>> ValuationsAsync(AnalyticsPageContext context) =>
        (await context.SharedAsync("financial.ledger", () => LoadAsync(context))).Holdings.Where(holding => holding.HeldAt(context.UtcNow))
        .ToDictionary(holding => holding.Asset.MongoId, holding => (holding.Cost, Round(holding.DepreciationUpTo(context.UtcNow)), holding.CostCenter));

    private static async Task<Ledger> LoadAsync(AnalyticsPageContext context)
    {
        var index = await context.AssetsAsync();
        var disposals = await context.ReadAsync("AssetDisposalRequest");
        var disposed = disposals.Where(request => request.Date("completion.actual_disposal_date") is not null)
            .SelectMany(request => request.Items("assets").Select(line => (Asset: index.Find(line.Text("asset_registration_id")), At: request.Date("completion.actual_disposal_date"))))
            .Where(row => row.Asset is not null).GroupBy(row => row.Asset!.MongoId).ToDictionary(group => group.Key, group => group.Min(row => row.At));

        var profiles = (await context.ReadAsync("asset_financial_profiles")).Where(profile => profile.Text("cost_center_code") is not null)
            .Select(profile => (Asset: index.Find(profile.Text("asset_id")), Code: profile.Text("cost_center_code"))).Where(row => row.Asset is not null)
            .GroupBy(row => row.Asset!.MongoId).ToDictionary(group => group.Key, group => group.First().Code);
        var names = (await context.ReadAsync("cost_centers")).Where(center => center.Text("code") is not null)
            .GroupBy(center => center.Text("code")!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Text("name") ?? group.Key, StringComparer.OrdinalIgnoreCase);

        var documents = await context.ReadAsync(DashboardDataRepository.AssetCollection, null,
            "purchase_warranty.purchase", "classification.useful_life_years", "classification.cost_center", "location_assignment.assignment.cost_center",
            "additional_information.technical.expected_lifespan", "additional_information.technical.expected_lifespan_unit");
        var holdings = new Dictionary<string, Holding>();
        foreach (var document in documents)
        {
            if (index.Find(document.Key()) is not { } asset)
            {
                continue;
            }

            var center = profiles.GetValueOrDefault(asset.MongoId) ?? document.Text("location_assignment.assignment.cost_center") ?? document.Text("classification.cost_center");
            if (context.Filter("costCenter") is { } wanted && !Matches(center, center is null ? null : names.GetValueOrDefault(center), wanted))
            {
                continue;
            }

            var cost = context.ToAed(document.Number("purchase_warranty.purchase.total_cost") ?? document.Number("purchase_warranty.purchase.purchase_cost") ?? 0,
                document.Text("purchase_warranty.purchase.currency")) ?? 0;
            holdings[asset.MongoId] = new Holding(asset, cost, document.Date("purchase_warranty.purchase.purchase_date"), LifeDays(document), center, disposed.GetValueOrDefault(asset.MongoId));
        }

        var costs = (await context.ReadAsync(DashboardDataRepository.CostCollection))
            .Select(record => (Record: record, Holding: index.Find(record.Text("asset_id")) is { } asset ? holdings.GetValueOrDefault(asset.MongoId) : null))
            .Where(row => row.Holding is not null && row.Record.Date("created_at") is not null)
            .Select(row => new Spend(row.Holding!, row.Record.Date("created_at")!.Value, row.Record.Number("total_maintenance_cost") ?? 0,
                row.Record.Number("labor_cost") ?? 0, row.Record.Number("spare_parts_cost") ?? 0, row.Record.Number("budget_allocation") ?? 0))
            .ToList();

        // A request counts when one of its assets is in scope.
        var scoped = disposals.Where(request => request.Items("assets").Any(line => index.Find(line.Text("asset_registration_id")) is { } asset && holdings.ContainsKey(asset.MongoId))).ToList();
        return new Ledger(holdings.Values.ToList(), costs, names, scoped, new AssetIndex(holdings.Values.Select(holding => holding.Asset).ToList(), true));
    }

    /// <summary>Running and idle minutes recorded by the Tracking service, by asset.</summary>
    internal static async Task<Dictionary<string, (double Running, double Idle)>> UsageAsync(AnalyticsPageContext context, AssetIndex index) =>
        (await context.AggregateAsync("AssetUtilization", new BsonDocument("date", new BsonDocument("$lt", context.EndUtc)),
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", "$asset_registration_id" }, { "running", new BsonDocument("$sum", "$running_minutes") }, { "idle", new BsonDocument("$sum", "$idle_minutes") }
            })))
        .Select(row => (Asset: index.Find(row.Text("_id")), Running: row.Number("running") ?? 0, Idle: row.Number("idle") ?? 0))
        .Where(row => row.Asset is not null)
        .GroupBy(row => row.Asset!.MongoId)
        .ToDictionary(group => group.Key, group => (group.Sum(row => row.Running), group.Sum(row => row.Idle)));

    private static double? LifeDays(BsonDocument document)
    {
        if (document.Number("classification.useful_life_years") is > 0 and var years)
        {
            return years * 365.25;
        }

        var span = document.Number("additional_information.technical.expected_lifespan");
        var unit = document.Text("additional_information.technical.expected_lifespan_unit");
        return span is not > 0 ? null : Has(unit, "month") ? span * 30.4375 : Has(unit, "day") ? span : Has(unit, "hour") ? null : span * 365.25;
    }

    /// <summary>The screen's option is "CODE Name"; the code or the name alone also match.</summary>
    private static bool Matches(string? code, string? name, string wanted) =>
        AnalyticsPageContext.Same(code, wanted) || AnalyticsPageContext.Same(name, wanted) || AnalyticsPageContext.Same($"{code} {name}", wanted);
}
