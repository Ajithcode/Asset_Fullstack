using System.Globalization;
using MongoDB.Bson;
using A360.ReportAnalytics.Api.Contracts;
using A360.ReportAnalytics.Repository.Repositories;

namespace A360.ReportAnalytics.Api.Analytics.Pages;

/// <summary>One point on a page's trend charts: a month, or a week when the period is a month or shorter.</summary>
public sealed record AnalyticsBucket(string Label, DateTime FromUtc, DateTime ToUtc)
{
    public bool Contains(DateTime? value) => value >= FromUtc && value < ToUtc;
}

/// <summary>A headline figure; the endpoints add its previous-period value.</summary>
public sealed record AnalyticsMetric(string Key, string Label, double? Value, string Format, bool PercentChange = true);

/// <summary>A sheet of the page's Excel export.</summary>
public sealed record AnalyticsTable(string Name, IReadOnlyList<string> Headers, IEnumerable<object?[]> Rows);

/// <summary>What a page shows. Unavailable names figures no service records yet, so a client can say so instead of showing 0.</summary>
public sealed record AnalyticsPageResult(object View, IReadOnlyList<AnalyticsMetric> Metrics, IReadOnlyList<AnalyticsTable> Tables, IReadOnlyList<string> Unavailable);

public interface IAnalyticsPage
{
    /// <summary>Route and saved-view key, e.g. inventory-analytics.</summary>
    string Key { get; }

    string Title { get; }

    /// <summary>Prefix of the page's saved view ids, e.g. IAV.</summary>
    string ViewPrefix { get; }

    /// <summary>The filter bar's query names besides the date range.</summary>
    IReadOnlyList<string> FilterNames { get; }

    /// <summary>Choices for each filter in <see cref="FilterNames"/>.</summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> FilterOptionsAsync(AnalyticsPageContext context);

    /// <summary>Choices that need more than a name, e.g. which warehouse a store belongs to. Null when the page has none.</summary>
    Task<object?> LookupsAsync(AnalyticsPageContext context) => Task.FromResult<object?>(null);

    Task<AnalyticsPageResult> BuildAsync(AnalyticsPageContext context);
}

/// <summary>
/// The tenant, filter bar and period of one request. Source records are read once and shared by every period the request looks at
/// (the selected one, the previous one, Compare Periods).
/// </summary>
public sealed class AnalyticsPageContext
{
    private readonly IAnalyticsSourceRepository _source;
    private readonly Dictionary<string, Task<IReadOnlyList<BsonDocument>>> _reads;
    private readonly Dictionary<string, object> _shared;
    private readonly HashSet<string> _unconverted;

    public AnalyticsPageContext(
        IAnalyticsSourceRepository source,
        IDashboardDataRepository data,
        string? tenantId,
        string? clientId,
        IReadOnlyDictionary<string, string?> filters,
        DashboardPeriod period,
        DateTime utcNow,
        CancellationToken cancellationToken)
        : this(source, data, tenantId, clientId, filters, period, utcNow, cancellationToken, [], [], [])
    {
    }

    private AnalyticsPageContext(
        IAnalyticsSourceRepository source,
        IDashboardDataRepository data,
        string? tenantId,
        string? clientId,
        IReadOnlyDictionary<string, string?> filters,
        DashboardPeriod period,
        DateTime utcNow,
        CancellationToken cancellationToken,
        Dictionary<string, Task<IReadOnlyList<BsonDocument>>> reads,
        Dictionary<string, object> shared,
        HashSet<string> unconverted)
    {
        _source = source;
        _reads = reads;
        _shared = shared;
        _unconverted = unconverted;
        Data = data;
        TenantId = tenantId;
        ClientId = clientId;
        Filters = filters;
        Period = period;
        UtcNow = utcNow;
        CancellationToken = cancellationToken;
        // Nothing is known about the days still to come, so point-in-time figures stop at now.
        EndUtc = period.ToUtc < utcNow ? period.ToUtc : utcNow;
        Buckets = BuildBuckets(period, EndUtc);
    }

    public IDashboardDataRepository Data { get; }

    public string? TenantId { get; }

    public string? ClientId { get; }

    public IReadOnlyDictionary<string, string?> Filters { get; }

    public DashboardPeriod Period { get; }

    public DateTime UtcNow { get; }

    public DateTime EndUtc { get; }

    public CancellationToken CancellationToken { get; }

    public IReadOnlyList<AnalyticsBucket> Buckets { get; }

    public IReadOnlyList<string> Labels => Buckets.Select(bucket => bucket.Label).ToList();

    /// <summary>Currencies met on records that have no fixed rate to AED; those amounts are left out of the totals.</summary>
    public IReadOnlyCollection<string> UnconvertedCurrencies => _unconverted;

    public string? Filter(string name) => Filters.TryGetValue(name, out var value) ? value : null;

    public DashboardDataScope Scope => new(
        TenantId, ClientId, Filter("organization"), Filter("location"), Filter("category"), Filter("assetType"), Filter("businessUnit"));

    public AnalyticsPageContext For(DashboardPeriod period) =>
        new(_source, Data, TenantId, ClientId, Filters, period, UtcNow, CancellationToken, _reads, _shared, _unconverted);

    public AnalyticsPageContext Previous()
    {
        var days = Period.To.DayNumber - Period.From.DayNumber + 1;
        return For(DashboardPeriods.Resolve(
            InteractiveDashboardOptions.CustomDatePreset, Period.From.AddDays(-days), Period.From.AddDays(-1), Period.Zone, Period.TimeZone, UtcNow));
    }

    public Task<IReadOnlyList<BsonDocument>> ReadAsync(string collection, BsonDocument? filter = null, params string[] fields)
    {
        var key = $"{collection}|{filter?.ToJson()}|{string.Join(',', fields)}";
        return _reads.TryGetValue(key, out var read)
            ? read
            : _reads[key] = _source.ReadAsync(collection, TenantId, ClientId, filter, fields, null, CancellationToken);
    }

    public Task<IReadOnlyList<BsonDocument>> AggregateAsync(string collection, BsonDocument? filter, params BsonDocument[] stages)
    {
        var key = $"{collection}|{filter?.ToJson()}|{string.Join(',', stages.Select(stage => stage.ToJson()))}";
        return _reads.TryGetValue(key, out var read)
            ? read
            : _reads[key] = _source.AggregateAsync(collection, TenantId, ClientId, filter, stages, CancellationToken);
    }

    /// <summary>Works something out once per request, whatever the period.</summary>
    public async Task<T> SharedAsync<T>(string key, Func<Task<T>> build) where T : class
    {
        if (_shared.TryGetValue(key, out var value))
        {
            return (T)value;
        }

        var built = await build();
        _shared[key] = built;
        return built;
    }

    public Task<AssetIndex> AssetsAsync() => SharedAsync("assets", async () => new AssetIndex(await Data.GetAssetsAsync(Scope, CancellationToken), Scope.FiltersAssets));

    /// <summary>Names, ids and codes of the sites the Organization and Location filters leave; null means every site.</summary>
    public async Task<SiteScope> SitesAsync() => await SharedAsync("sites", async () =>
    {
        var location = Filter("location");
        var organization = Filter("organization");
        if (location is null && organization is null)
        {
            return new SiteScope(null);
        }

        var sites = await ReadAsync("master_sites", null, "site_name", "code", "organization");
        HashSet<string>? allowed = null;
        if (organization is not null)
        {
            allowed = new(StringComparer.OrdinalIgnoreCase);
            var owners = (await ReadAsync(DashboardDataRepository.OrganizationCollection, null, "organization_name", "sites"))
                .Where(document => Same(document.Key(), organization) || Same(document.Text("organization_name"), organization)).ToList();
            foreach (var reference in owners.SelectMany(owner => owner.Items("sites")))
            {
                Add(allowed, reference.Text("id"), reference.Text("name"));
            }

            foreach (var site in sites.Where(site => Same(site.Text("organization.name"), organization) || Same(site.Text("organization.id"), organization)
                         || owners.Any(owner => Same(site.Text("organization.id"), owner.Key()))
                         || allowed.Contains(site.Key()) || allowed.Contains(site.Text("site_name") ?? string.Empty)))
            {
                Add(allowed, site.Key(), site.Text("site_name"), site.Text("code"));
            }
        }

        if (location is null)
        {
            return new SiteScope(allowed);
        }

        var picked = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { location };
        foreach (var site in sites.Where(site => Same(site.Text("site_name"), location) || Same(site.Text("code"), location) || Same(site.Key(), location)))
        {
            Add(picked, site.Key(), site.Text("site_name"), site.Text("code"));
        }

        if (allowed is not null)
        {
            picked.IntersectWith(allowed);
        }

        return new SiteScope(picked);
    });

    /// <summary>The fixed AED rates the Financial Analytics screen uses. Null when the currency has none.</summary>
    public double? ToAed(double amount, string? currency)
    {
        switch (currency?.Trim().ToUpperInvariant())
        {
            case null or "" or "AED":
                return amount;
            case "USD":
                return amount * 3.6725;
            case "SAR":
                return amount * 0.979;
            case var other:
                _unconverted.Add(other);
                return null;
        }
    }

    public IReadOnlyList<string> Notes(params string[] unavailable) => _unconverted.Count == 0
        ? unavailable
        : [.. unavailable, $"Amounts in {string.Join(", ", _unconverted.Order())} (no AED rate is configured)"];

    public static bool Same(string? left, string? right) =>
        !string.IsNullOrWhiteSpace(left) && string.Equals(left.Trim(), right?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static void Add(HashSet<string> set, params string?[] values)
    {
        foreach (var value in values.Where(value => !string.IsNullOrWhiteSpace(value)))
        {
            set.Add(value!);
        }
    }

    private static List<AnalyticsBucket> BuildBuckets(DashboardPeriod period, DateTime endUtc)
    {
        var buckets = new List<AnalyticsBucket>();
        var weekly = period.To.DayNumber - period.From.DayNumber < 31;
        for (var start = period.From; start <= period.To;)
        {
            var next = weekly ? start.AddDays(7) : new DateOnly(start.Year, start.Month, 1).AddMonths(1);
            var from = DashboardPeriods.StartOfDayUtc(start, period.Zone);
            if (from >= endUtc)
            {
                break;
            }

            var to = next > period.To ? period.ToUtc : DashboardPeriods.StartOfDayUtc(next, period.Zone);
            buckets.Add(new AnalyticsBucket(
                start.ToString(weekly ? "dd MMM" : "MMM yyyy", CultureInfo.InvariantCulture), from, to < endUtc ? to : endUtc));
            start = next;
        }

        return buckets;
    }
}

/// <summary>The sites in scope. A record without a site is only in scope when no site filter is applied.</summary>
public sealed record SiteScope(IReadOnlySet<string>? Allowed)
{
    public bool Contains(params string?[] siteNamesOrIds) =>
        Allowed is null || siteNamesOrIds.Any(site => site is not null && Allowed.Contains(site.Trim()));
}

/// <summary>The assets in scope, found by either id other services store (business id or Mongo _id).</summary>
public sealed class AssetIndex
{
    private readonly Dictionary<string, DashboardAsset> _byKey = new(StringComparer.OrdinalIgnoreCase);

    public AssetIndex(IReadOnlyList<DashboardAsset> assets, bool filtered)
    {
        All = assets;
        Filtered = filtered;
        foreach (var asset in assets)
        {
            foreach (var key in asset.Keys())
            {
                _byKey.TryAdd(key, asset);
            }
        }
    }

    public IReadOnlyList<DashboardAsset> All { get; }

    public bool Filtered { get; }

    public DashboardAsset? Find(params string?[] ids) =>
        ids.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => _byKey.GetValueOrDefault(id!.Trim())).FirstOrDefault(asset => asset is not null);
}

internal static class AnalyticsMath
{
    public static double Round(double value, int digits = 2) => Math.Round(value, digits, MidpointRounding.AwayFromZero);

    public static double? Percent(double part, double whole, int digits = 1) => whole == 0 ? null : Round(part / whole * 100, digits);

    public static double? Average(IEnumerable<double?> values, int digits = 1)
    {
        var known = values.Where(value => value is not null).Select(value => value!.Value).ToList();
        return known.Count == 0 ? null : Round(known.Average(), digits);
    }

    public static int DaysUntil(DateTime date, DateTime now) => (int)Math.Floor((date.Date - now.Date).TotalDays);

    public static bool Has(string? text, params string[] words) => text is not null && words.Any(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));

    public static BsonDocument Between(string field, DateTime fromUtc, DateTime toUtc) => new(field, new BsonDocument { { "$gte", fromUtc }, { "$lt", toUtc } });
}
