using System.Globalization;
using A360.Dashboard.Api.Contracts;
using A360.Dashboard.Api.Scope;
using A360.Dashboard.Repository.FinancialOverview;

namespace A360.Dashboard.Api.FinancialOverview;

/// <summary>
/// Dashboard › Financial Overview. Read-only. Where each amount comes from: see <see cref="IFinancialOverviewRepository"/>; what an
/// asset is worth: see <see cref="Depreciation"/>. A contract's value is spread evenly over its days; an open-ended one costs its
/// value once per billing period (a year when none is given). Amounts in other currencies are reported apart. A figure without
/// data is null, never an assumed value.
/// </summary>
public sealed class FinancialOverviewService(IFinancialOverviewRepository repository, DashboardScopeLoader scopes, IConfiguration configuration)
{
    public const string OverBudget = "over-budget";
    public const string EndOfLife = "end-of-life";

    private static readonly (string Key, string Name)[] Categories =
        [(CostCategories.Maintenance, "Maintenance"), (CostCategories.Operations, "Operations"), (CostCategories.Inventory, "Inventory / Spares"),
         (CostCategories.Compliance, "Compliance & Inspection"), (CostCategories.Contracts, "Contracts / AMC"), (CostCategories.Other, "Other")];

    public static readonly string[] CostViews = ["all", .. Categories.Select(c => c.Key)];
    public static readonly string[] AssetViews = [OverBudget, EndOfLife];

    private const int Years = 5;
    private const int WidgetRows = 5;
    private const int EndOfLifeMonths = 12;
    private const double OverBudgetPercent = 10;
    private const double DaysPerYear = 365.25;

    /// <summary>Everything a request works on, narrowed to the chosen organization and site.</summary>
    private sealed record Data(
        DashboardScope Scope, DashboardPeriod Period, DashboardPeriod Previous, DateTime Now, string? Currency,
        List<(ScopeAssetRef Ref, FinancialAsset Asset)> Assets, List<FinancialCost> Costs, List<FinancialCost> ForeignCosts)
    {
        public IEnumerable<FinancialCost> In(DashboardPeriod period) => Costs.Where(c => period.Contains(c.Date));

        public bool IsOurs(string? currency) => currency is null || Currency is null || currency == Currency;

        /// <summary>The assets with a cost in the dashboard's currency.</summary>
        public IEnumerable<FinancialAsset> Valued => Assets.Select(a => a.Asset).Where(a => a.Cost is not null && IsOurs(a.Currency));
    }

    private sealed record ScopeAssetRef(string? RegistrationId, string? Tag, string? Name, string? Category, string? Site);

    public async Task<FinancialFiltersResponse> GetFiltersAsync(string? clientId, CancellationToken ct)
    {
        var filters = await scopes.GetFiltersAsync(clientId, ct);
        return new FinancialFiltersResponse(filters.Organizations, filters.Sites,
            [new(FinancialOverviewQuery.Last12Months, "Last 12 Months"), new(FinancialOverviewQuery.YearToDate, "Year to Date")], FinancialOverviewQuery.Last12Months);
    }

    public async Task<(FinancialOverviewResponse? Overview, Dictionary<string, string[]>? Errors)> GetAsync(string? clientId, FinancialOverviewQuery query, CancellationToken ct)
    {
        var (data, errors) = await LoadAsync(clientId, query, ct);
        if (data is null) return (null, errors);

        var (scope, period, previous, now) = (data.Scope, data.Period, data.Previous, data.Now);
        var budgetsTask = BudgetsAsync(clientId, data, ct);
        var usageTask = repository.GetUsageAsync(clientId, previous.From, period.To, ct);
        var disposalsTask = DisposalsAsync(clientId, data, ct);
        await Task.WhenAll(budgetsTask, usageTask, disposalsTask);

        var costs = data.In(period).ToList();
        var before = data.In(previous).ToList();
        var maintenance = costs.Where(IsMaintenance).ToList();
        var (total, totalBefore) = (Sum(costs), Sum(before));
        var maintenanceTotal = Sum(maintenance);

        var valued = data.Valued.ToList();
        var end = period.To < now ? period.To : now;
        double? Worth(Func<FinancialAsset, double> of) => valued.Count == 0 ? null : Math.Round(valued.Sum(of), 2);

        var budgets = budgetsTask.Result;
        var budget = new FinancialBudgetWidget(
            Math.Round(budgets.Sum(b => b.Budget), 2), Math.Round(budgets.Sum(b => b.Actual), 2), Ratio(budgets.Sum(b => b.Actual), budgets.Sum(b => b.Budget)));

        var usage = usageTask.Result.Where(u => scope.Covers(u.AssetKey, u.SiteName)).ToList();
        var utilization = Utilization(usage.Where(u => period.Contains(u.Date)));
        var utilizationBefore = Utilization(usage.Where(u => previous.Contains(u.Date)));

        var perAsset = PerAsset(total, data.Assets.Count(a => OwnedBy(a.Asset, end)));
        var perAssetBefore = PerAsset(totalBefore, data.Assets.Count(a => OwnedBy(a.Asset, previous.To)));

        return (new FinancialOverviewResponse(
            period.From,
            period.To,
            now,
            data.Currency,
            new FinancialCards(
                Money(Worth(a => a.Cost!.Value)),
                Money(Worth(a => ValueAt(a, now))),
                Money(Worth(a => ValueAt(a, period.From) - ValueAt(a, end)), higherIsBetter: false),
                Money(maintenanceTotal, Change(maintenanceTotal, Sum(before.Where(IsMaintenance))), higherIsBetter: false),
                Money(total, Change(total, totalBefore), higherIsBetter: false),
                new FinancialKpi(budget.Utilization, "%", HigherIsBetter: false)),
            new FinancialBreakdown(total, Categories.Select(c =>
            {
                var amount = Sum(costs.Where(x => x.Category == c.Key));
                return new FinancialAmount(c.Key, c.Name, amount, Ratio(amount, total) ?? 0);
            }).ToList()),
            Months(period).Select(m => new FinancialMonth(
                m.From.ToString("yyyy-MM", CultureInfo.InvariantCulture), m.From.ToString("MMM", CultureInfo.InvariantCulture),
                Sum(costs.Where(c => m.Contains(c.Date))), Sum(maintenance.Where(c => m.Contains(c.Date))))).ToList(),
            budget,
            Enumerable.Range(now.Year - Years + 1, Years).Select(year => YearOf(valued, year, now)).ToList(),
            Group(costs, total, c => SiteOf(data, c), "No site"),
            Group(costs, total, c => scope.FindAsset(c.AssetKey)?.Category, "Not linked to an asset"),
            new FinancialPerformance(
                new FinancialKpi(null, "%", null, "pts"),
                new FinancialKpi(utilization, "%", utilization is null || utilizationBefore is null ? null : Math.Round(utilization.Value - utilizationBefore.Value, 1), "pts"),
                Money(perAsset, perAsset is null || perAssetBefore is null ? null : Change(perAsset.Value, perAssetBefore.Value), higherIsBetter: false)),
            Drivers(data, maintenance, maintenanceTotal),
            Alerts(data, budgets, disposalsTask.Result.Count),
            valued.Count(a => Value(a, now).AtCost),
            data.Assets.Count(a => a.Asset.Cost is null),
            OtherCurrencies(data)), null);
    }

    /// <summary>The costs of the period, newest first; "all" or one category.</summary>
    public async Task<(List<FinancialCostRow>? Rows, Dictionary<string, string[]>? Errors)> GetCostsAsync(
        string? clientId, FinancialOverviewQuery query, string view, CancellationToken ct)
    {
        var (data, errors) = await LoadAsync(clientId, query, ct);
        if (data is null) return (null, errors);

        return (data.In(data.Period).Where(c => view == "all" || c.Category == view).OrderByDescending(c => c.Date).ThenBy(c => c.Reference, StringComparer.OrdinalIgnoreCase)
            .Select(c =>
            {
                var asset = data.Scope.FindAsset(c.AssetKey);
                return new FinancialCostRow(
                    c.Category, c.Id, c.Reference, c.Title, c.Date, Math.Round(c.Amount, 2), asset?.RegistrationId ?? c.AssetKey, asset?.Tag, asset?.Name ?? c.AssetName, SiteOf(data, c));
            }).ToList(), null);
    }

    public async Task<(List<FinancialAssetRow>? Rows, Dictionary<string, string[]>? Errors)> GetAssetsAsync(
        string? clientId, FinancialOverviewQuery query, string view, CancellationToken ct)
    {
        var (data, errors) = await LoadAsync(clientId, query, ct);
        if (data is null) return (null, errors);

        return (view == EndOfLife ? AtEndOfLife(data) : Overspent(data, await BudgetsAsync(clientId, data, ct)), null);
    }

    public async Task<(List<FinancialDisposalRow>? Rows, Dictionary<string, string[]>? Errors)> GetDisposalsAsync(
        string? clientId, FinancialOverviewQuery query, CancellationToken ct)
    {
        var (data, errors) = await LoadAsync(clientId, query, ct);
        return data is null ? (null, errors) : (await DisposalsAsync(clientId, data, ct), null);
    }

    // ------------------------------------------------------------------ loading

    private async Task<(Data? Data, Dictionary<string, string[]>? Errors)> LoadAsync(string? clientId, FinancialOverviewQuery query, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var filter = query.Filter(now);
        var period = filter.Period(now);
        var previous = query.Previous(period);

        var scopeTask = scopes.LoadAsync(clientId, filter, ct);
        var assetsTask = repository.GetAssetsAsync(clientId, ct);
        var costsTask = repository.GetCostsAsync(clientId, previous.From, ct);
        var contractsTask = repository.GetContractsAsync(clientId, previous.From, ct);
        await Task.WhenAll(scopeTask, assetsTask, costsTask, contractsTask);

        var (scope, scopeAssets, errors) = scopeTask.Result;
        if (errors is not null) return (null, errors);

        var held = assetsTask.Result.Where(a => !Is(a.Status, "Disposed", "Retired", "Scrapped")).ToList();
        var costs = costsTask.Result.Concat(contractsTask.Result.SelectMany(c => Spread(c, [previous, period]))).ToList();

        // Chosen before the filters, so it does not change from site to site.
        var currency = configuration["Dashboard:Currency"]?.Trim().ToUpperInvariant() is { Length: > 0 } configured
            ? configured
            : MostUsed(held.Where(a => a.Cost is not null).Select(a => a.Currency)) ?? MostUsed(costs.Select(c => c.Currency));

        var references = scopeAssets.Where(scope.Covers)
            .ToDictionary(a => a.Id, a => new ScopeAssetRef(a.RegistrationId, a.Tag, a.Name, a.Category, scope.SiteOf(a)?.Name));
        var covered = costs.Where(c => scope.Covers(c.AssetKey, [.. c.SiteKeys])).ToLookup(c => c.Currency is null || currency is null || c.Currency == currency);

        return (new Data(scope, period, previous, now, currency,
            held.Where(a => references.ContainsKey(a.Id)).Select(a => (references[a.Id], a)).ToList(), covered[true].ToList(), covered[false].ToList()), null);

        static string? MostUsed(IEnumerable<string?> currencies) =>
            currencies.OfType<string>().GroupBy(c => c).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).FirstOrDefault()?.Key;
    }

    /// <summary>The contract's cost in each month of the periods, shared equally by its assets.</summary>
    private static IEnumerable<FinancialCost> Spread(FinancialContract contract, DashboardPeriod[] periods)
    {
        var perDay = contract.PlannedEnd is { } planned
            ? contract.Value / Math.Max(1, (planned.Date - contract.Start.Date).TotalDays + 1)
            : contract.Value / BillingDays(contract.BillingFrequency);
        var last = contract.End?.Date.AddDays(1) ?? DateTime.MaxValue;
        string?[] assets = contract.AssetKeys.Count == 0 ? [null] : [.. contract.AssetKeys];

        return from period in periods
               from month in Months(period)
               let start = month.From > contract.Start.Date ? month.From : contract.Start.Date
               let end = month.To < last ? month.To : last
               where end > start
               from asset in assets
               select new FinancialCost(
                   CostCategories.Contracts, contract.Id, contract.Number, contract.Title, start, perDay * (end - start).TotalDays / assets.Length, contract.Currency,
                   asset, null, [.. contract.SiteKeys]);
    }

    private static double BillingDays(string? frequency)
    {
        var text = frequency?.Trim().ToLowerInvariant().Replace("-", " ") ?? string.Empty;
        return text switch
        {
            "daily" => 1,
            "weekly" => 7,
            "fortnightly" or "biweekly" => 14,
            "monthly" => DaysPerYear / 12,
            "quarterly" => DaysPerYear / 4,
            "half yearly" or "semi annually" or "semi annual" => DaysPerYear / 2,
            _ => DaysPerYear
        };
    }

    private async Task<List<FinancialBudget>> BudgetsAsync(string? clientId, Data data, CancellationToken ct) =>
        (await repository.GetBudgetsAsync(clientId, data.Period.From, data.Period.To, ct)).Where(b => data.Scope.Covers(b.AssetKey)).ToList();

    private async Task<List<FinancialDisposalRow>> DisposalsAsync(string? clientId, Data data, CancellationToken ct) =>
        (await repository.GetOpenDisposalsAsync(clientId, ct))
            .Where(d => data.Scope.IsEverything || d.AssetKeys.Any(a => data.Scope.Covers(a)) || (d.AssetKeys.Count == 0 && d.Locations.Any(l => data.Scope.Covers((string?)null, l))))
            .OrderBy(d => d.RequestedAt)
            .Select(d => new FinancialDisposalRow(d.Id, d.Number, d.Title, d.Status, d.RequestedAt, d.ExpectedAt, d.AssetKeys.Count, d.Cost, d.BookValue, d.Currency)).ToList();

    // ------------------------------------------------------------------ asset value

    private static (double Value, bool AtCost) Value(FinancialAsset a, DateTime at) =>
        Depreciation.ValueAt(a.Cost!.Value, a.PurchaseDate, a.LifeYears, a.SalvagePercent, a.RatePercent, a.DepreciationMethod, at);

    private static double ValueAt(FinancialAsset asset, DateTime at) => Value(asset, at).Value;

    private static bool OwnedBy(FinancialAsset asset, DateTime at) => (asset.PurchaseDate ?? asset.CreatedAt ?? DateTime.MinValue) < at;

    private static FinancialYear YearOf(List<FinancialAsset> assets, int year, DateTime now)
    {
        var start = new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var end = year == now.Year ? now : start.AddYears(1);
        var owned = assets.Where(a => OwnedBy(a, end)).ToList();
        return new FinancialYear(year, Math.Round(owned.Sum(a => ValueAt(a, end)), 2), Math.Round(owned.Sum(a => ValueAt(a, start) - ValueAt(a, end)), 2));
    }

    // ------------------------------------------------------------------ costs

    private static bool IsMaintenance(FinancialCost cost) => cost.Category == CostCategories.Maintenance;

    private static string? SiteOf(Data data, FinancialCost cost) =>
        data.Scope.SiteOf(cost.AssetKey, [.. cost.SiteKeys])?.Name ?? cost.SiteKeys.LastOrDefault(s => s is not null);

    private static List<FinancialAmount> Group(List<FinancialCost> costs, double total, Func<FinancialCost, string?> by, string none) => costs
        .GroupBy(c => by(c) ?? none, StringComparer.OrdinalIgnoreCase)
        .Select(g => new FinancialAmount(g.Key.ToLowerInvariant().Replace(' ', '-'), g.Key, Sum(g), Ratio(Sum(g), total) ?? 0))
        .OrderByDescending(a => a.Amount).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
        .ToList();

    private static List<FinancialCostDriver> Drivers(Data data, List<FinancialCost> maintenance, double total) => maintenance
        .Where(c => c.AssetKey is not null)
        .GroupBy(c => data.Scope.FindAsset(c.AssetKey)?.Id ?? c.AssetKey!, StringComparer.OrdinalIgnoreCase)
        .Select(g => (First: g.First(), Amount: Sum(g)))
        .OrderByDescending(x => x.Amount).ThenBy(x => x.First.AssetKey, StringComparer.OrdinalIgnoreCase)
        .Take(WidgetRows)
        .Select((x, index) =>
        {
            var asset = data.Scope.FindAsset(x.First.AssetKey);
            return new FinancialCostDriver(
                index + 1, asset?.RegistrationId ?? x.First.AssetKey, asset?.Tag, asset?.Name ?? x.First.AssetName, asset?.Category, x.Amount, Ratio(x.Amount, total) ?? 0);
        }).ToList();

    private static List<FinancialOtherCurrency> OtherCurrencies(Data data)
    {
        var assets = data.Assets.Select(a => a.Asset).Where(a => a.Cost is not null && !data.IsOurs(a.Currency)).ToLookup(a => a.Currency!);
        var costs = data.ForeignCosts.Where(c => data.Period.Contains(c.Date)).ToLookup(c => c.Currency!);
        return assets.Select(g => g.Key).Union(costs.Select(g => g.Key)).Order(StringComparer.Ordinal)
            .Select(c => new FinancialOtherCurrency(c, assets[c].Count(), Math.Round(assets[c].Sum(a => a.Cost!.Value), 2), Sum(costs[c]))).ToList();
    }

    /// <summary>The calendar months of a period, the first and last cut to it.</summary>
    private static IEnumerable<DashboardPeriod> Months(DashboardPeriod period)
    {
        for (var from = period.From; from < period.To;)
        {
            var next = new DateTime(from.Year, from.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1);
            yield return new DashboardPeriod(from, next < period.To ? next : period.To);
            from = next;
        }
    }

    // ------------------------------------------------------------------ alerts

    /// <summary>Assets that cost over 10% more than their budget in the period, the most overspent first.</summary>
    private static List<FinancialAssetRow> Overspent(Data data, List<FinancialBudget> budgets) => budgets
        .Where(b => b.AssetKey is not null)
        .GroupBy(b => data.Scope.FindAsset(b.AssetKey)?.Id ?? b.AssetKey!, StringComparer.OrdinalIgnoreCase)
        .Select(g => (First: g.First(), Budget: g.Sum(b => b.Budget), Actual: g.Sum(b => b.Actual)))
        .Where(x => x.Budget > 0 && x.Actual > x.Budget * (1 + OverBudgetPercent / 100))
        .OrderByDescending(x => x.Actual - x.Budget)
        .Select(x =>
        {
            var asset = data.Scope.FindAsset(x.First.AssetKey);
            return new FinancialAssetRow(
                asset?.RegistrationId ?? x.First.AssetKey, asset?.Tag, asset?.Name ?? x.First.AssetName, asset?.Category, asset is null ? null : data.Scope.SiteOf(asset)?.Name,
                Math.Round(x.Budget, 2), Math.Round(x.Actual, 2), Change(x.Actual, x.Budget), null, null, null, null);
        }).ToList();

    /// <summary>Assets whose useful life has ended or ends within 12 months, the oldest end first.</summary>
    private static List<FinancialAssetRow> AtEndOfLife(Data data) => data.Assets
        .Where(a => a.Asset is { PurchaseDate: not null, LifeYears: > 0 and < 1000 })
        .Select(a => (a.Ref, a.Asset, End: a.Asset.PurchaseDate!.Value.AddDays(a.Asset.LifeYears!.Value * DaysPerYear)))
        .Where(a => a.End <= data.Now.AddMonths(EndOfLifeMonths))
        .OrderBy(a => a.End)
        .Select(a => new FinancialAssetRow(
            a.Ref.RegistrationId, a.Ref.Tag, a.Ref.Name, a.Ref.Category, a.Ref.Site, null, null, null, a.Asset.PurchaseDate, Math.Round(a.Asset.LifeYears!.Value, 1), a.End.Date,
            a.Asset.Cost is null || !data.IsOurs(a.Asset.Currency) ? null : Math.Round(ValueAt(a.Asset, data.Now), 2)))
        .ToList();

    /// <summary>Only those with something to act on.</summary>
    private static List<FinancialAlert> Alerts(Data data, List<FinancialBudget> budgets, int disposals)
    {
        var alerts = new List<FinancialAlert>();
        void Add(string key, string severity, int count, string one, string many)
        {
            if (count > 0) alerts.Add(new FinancialAlert(key, severity, count, null, $"{count} {(count == 1 ? one : many)}"));
        }

        var overspent = Overspent(data, budgets);
        Add(OverBudget, "Critical", overspent.Count,
            $"high-cost asset is above budget by > {OverBudgetPercent}%", $"high-cost assets are above budget by > {OverBudgetPercent}%");
        Add(EndOfLife, "Warning", AtEndOfLife(data).Count,
            $"asset past or within {EndOfLifeMonths} months of the end of its useful life", $"assets past or within {EndOfLifeMonths} months of the end of their useful life");
        Add("disposals", "Info", disposals, "disposal request awaiting approval or execution", "disposal requests awaiting approval or execution");

        var excess = Math.Round(overspent.Sum(a => a.Actual!.Value - a.Budget!.Value), 2);
        if (excess > 0)
        {
            var amount = string.Create(CultureInfo.InvariantCulture, $"{(data.Currency is null ? "" : data.Currency + " ")}{excess:#,0.##}");
            alerts.Add(new FinancialAlert("savings", "Success", null, excess, string.Create(CultureInfo.InvariantCulture,
                $"Opportunity to reduce cost by {amount} ({Ratio(excess, budgets.Sum(b => b.Actual)):0.#}%) by bringing these assets back to budget")));
        }

        return alerts;
    }

    // ------------------------------------------------------------------ maths

    private static FinancialKpi Money(double? value, double? change = null, bool higherIsBetter = true) => new(value, "currency", change, change is null ? null : "%", higherIsBetter);

    private static double Sum(IEnumerable<FinancialCost> costs) => Math.Round(costs.Sum(c => c.Amount), 2);

    private static double? PerAsset(double total, int assets) => assets == 0 ? null : Math.Round(total / assets, 2);

    private static double? Ratio(double part, double total) => total <= 0 ? null : Math.Round(100 * part / total, 1);

    private static double? Change(double current, double before) => before <= 0 ? null : Math.Round(100 * (current - before) / before, 1);

    /// <summary>As on the Executive Dashboard.</summary>
    private static double? Utilization(IEnumerable<FinancialUsage> usage)
    {
        var days = usage.ToList();
        return Ratio(days.Sum(d => d.RunningMinutes), days.Sum(d => d.RunningMinutes + d.IdleMinutes));
    }

    private static bool Is(string? value, params string[] options) =>
        value is not null && options.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase);
}
