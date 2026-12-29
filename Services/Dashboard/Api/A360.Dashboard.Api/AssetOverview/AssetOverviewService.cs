using A360.Dashboard.Api.Contracts;
using A360.Dashboard.Repository.AssetOverview;

namespace A360.Dashboard.Api.AssetOverview;

/// <summary>
/// Dashboard › Asset Overview, worked out from the asset register and the records linked to it. Read-only. The rules match
/// the Asset service's own widgets (critical, aging, due for maintenance, custodian, documents, online). A figure without
/// data is null, never 0 or an assumed value.
/// </summary>
public sealed class AssetOverviewService(IAssetOverviewRepository repository)
{
    public const int CompareDays = 30;
    public const int DueDays = 30;
    public const string Unassigned = "unassigned";

    public const string Critical = "critical";
    public const string DueMaintenance = "due-maintenance";
    public const string WithoutCustodian = "without-custodian";
    public const string WithoutDocuments = "without-documents";

    /// <summary>The Quick Insights cards; each opens the assets it counts.</summary>
    public static readonly string[] Insights = [Critical, DueMaintenance, WithoutCustodian, WithoutDocuments];

    private const int CriticalRows = 5;
    private const string NoStatus = "No Status";
    private const string Uncategorized = "Uncategorized";

    /// <summary>Always listed, in the widget's order; any other status found on assets follows.</summary>
    private static readonly string[] Statuses =
        ["Active", "Idle", "In Transit", "Under Maintenance", "Retired", "Disposed", "In Repair", "Checked Out", "In Storage"];

    private static readonly string[] HealthBands =
        [AssetOverviewSnapshot.Healthy, AssetOverviewSnapshot.Warning, AssetOverviewSnapshot.CriticalHealth, AssetOverviewSnapshot.Unknown];

    private static readonly (string Name, string Label, int Min, int Max)[] AgeBands =
        [("New", "0-2 years", 0, 2), ("Mature", "3-5 years", 3, 5), ("Aging", "6-10 years", 6, 10), ("End of Life", "10+ years", 11, int.MaxValue)];

    public async Task<AssetOverviewFiltersResponse> GetFiltersAsync(string? clientId, CancellationToken ct)
    {
        var data = await LoadAsync(clientId, new AssetOverviewQuery(), ct);

        return new AssetOverviewFiltersResponse(
            data.Assets.GroupBy(data.SiteOf).Select(g => new AssetOverviewSiteOption(g.Key?.Id ?? Unassigned, g.Key?.Name ?? "Unassigned", g.Key?.Code, g.Count()))
                .OrderBy(s => s.Id == Unassigned).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            Options(data.Assets, CategoryOf),
            data.Assets.Where(a => a.AssetType is not null).GroupBy(a => (Type: a.AssetType!.ToLowerInvariant(), Category: CategoryOf(a).ToLowerInvariant()))
                .Select(g => new AssetOverviewTypeOption(g.First().AssetType!, CategoryOf(g.First()), g.Count()))
                .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            Options(data.Assets, StatusOf));

        static List<AssetOverviewOption> Options(IEnumerable<OverviewAsset> assets, Func<OverviewAsset, string> by) => assets
            .GroupBy(by, StringComparer.OrdinalIgnoreCase).Select(g => new AssetOverviewOption(g.Key, g.Count())).OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<(AssetOverviewResponse? Overview, Dictionary<string, string[]>? Errors)> GetAsync(string? clientId, AssetOverviewQuery query, CancellationToken ct)
    {
        var data = await LoadAsync(clientId, query, ct);
        var (assets, errors) = Filter(data, query);
        return errors is not null ? (null, errors) : (Build(data, assets), null);
    }

    /// <summary>The filtered assets, or those one Quick Insights card counts; due for maintenance is soonest first, the rest by tag.</summary>
    public async Task<(List<AssetOverviewRow>? Rows, Dictionary<string, string[]>? Errors)> GetAssetsAsync(
        string? clientId, AssetOverviewQuery query, string? insight, CancellationToken ct)
    {
        var data = await LoadAsync(clientId, query, ct);
        var (assets, errors) = Filter(data, query);
        if (errors is not null) return (null, errors);

        var rows = Pick(data, assets, insight).Select(a => Row(data, a));
        return ((insight == DueMaintenance ? rows.OrderBy(r => r.MaintenanceDue) : rows).ToList(), null);
    }

    /// <summary>Everything the Export Report file holds.</summary>
    public async Task<(AssetOverviewResponse? Overview, List<AssetOverviewRow>? Rows, Dictionary<string, string[]>? Errors)> GetReportAsync(
        string? clientId, AssetOverviewQuery query, CancellationToken ct)
    {
        var data = await LoadAsync(clientId, query, ct);
        var (assets, errors) = Filter(data, query);
        return errors is not null ? (null, null, errors) : (Build(data, assets), assets.Select(a => Row(data, a)).ToList(), null);
    }

    /// <summary>
    /// The asset at <paramref name="index"/> (from 1, held within the list), or the one with <paramref name="assetId"/>
    /// (registration id, tag or id). A null view means that asset is not in the filtered list.
    /// </summary>
    public async Task<(AssetQuickViewResponse? View, Dictionary<string, string[]>? Errors)> GetQuickViewAsync(
        string? clientId, AssetOverviewQuery query, int index, string? assetId, CancellationToken ct)
    {
        var data = await LoadAsync(clientId, query, ct);
        var (assets, errors) = Filter(data, query);
        if (errors is not null) return (null, errors);

        var position = Math.Clamp(index, 1, Math.Max(1, assets.Count)) - 1;
        if (assetId is not null)
        {
            position = assets.FindIndex(a => Same(a.RegistrationId, assetId) || Same(a.Id, assetId));
            if (position < 0) position = assets.FindIndex(a => Same(a.Tag, assetId));
            if (position < 0) return (null, null);
        }

        return assets.Count == 0
            ? (new AssetQuickViewResponse(0, 0, null), null)
            : (new AssetQuickViewResponse(position + 1, assets.Count, await DetailAsync(clientId, data, assets[position], ct)), null);
    }

    // ------------------------------------------------------------------ data

    private async Task<AssetOverviewSnapshot> LoadAsync(string? clientId, AssetOverviewQuery query, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var asOf = query.Moment(now);

        var assets = repository.GetAssetsAsync(clientId, ct);
        var sites = repository.GetSitesAsync(clientId, ct);
        var types = repository.GetAssetTypesAsync(clientId, ct);
        var assessments = repository.GetAssessmentsAsync(clientId, asOf, ct);
        var orders = repository.GetOpenWorkOrdersAsync(clientId, ct);
        var documents = repository.CountDocumentsAsync(clientId, ct);
        var tags = repository.GetTagsAsync(clientId, ct);
        var readings = repository.GetTagReadingsAsync(now.AddHours(-AssetOverviewSnapshot.ReadingWindowHours), ct);
        await Task.WhenAll(assets, sites, types, assessments, orders, documents, tags, readings);

        return new AssetOverviewSnapshot(
            now, asOf, assets.Result, sites.Result, types.Result, assessments.Result, orders.Result, documents.Result, tags.Result, readings.Result);
    }

    /// <summary>The assets registered by the chosen day that match the filter bar, by tag; or the error when the site does not exist.</summary>
    private static (List<OverviewAsset> Assets, Dictionary<string, string[]>? Errors) Filter(AssetOverviewSnapshot data, AssetOverviewQuery query)
    {
        var siteId = AssetOverviewQuery.Clean(query.SiteId);
        var category = AssetOverviewQuery.Clean(query.Category);
        var type = AssetOverviewQuery.Clean(query.AssetType);
        var status = AssetOverviewQuery.Clean(query.Status);

        var noSite = Same(siteId, Unassigned);
        var site = noSite ? null : data.FindSite(siteId);
        if (siteId is not null && !noSite && site is null) return ([], new() { ["siteId"] = ["Site not found."] });

        return (data.Assets
            .Where(a => a.CreatedAt is null || a.CreatedAt < data.AsOf)
            .Where(a => siteId is null || data.SiteOf(a)?.Id == site?.Id)
            .Where(a => category is null || Same(CategoryOf(a), category))
            .Where(a => type is null || Same(a.AssetType, type))
            .Where(a => status is null || Same(StatusOf(a), status))
            .OrderBy(a => a.Tag ?? a.RegistrationId, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.Id, StringComparer.Ordinal)
            .ToList(), null);
    }

    private static IEnumerable<OverviewAsset> Pick(AssetOverviewSnapshot data, List<OverviewAsset> assets, string? insight) => insight switch
    {
        Critical => assets.Where(IsCritical),
        DueMaintenance => assets.Where(a => data.MaintenanceDue(a) < data.Day.AddDays(DueDays + 1)),
        WithoutCustodian => assets.Where(a => a.Custodian is null),
        WithoutDocuments => assets.Where(a => data.DocumentCount(a) == 0),
        _ => assets
    };

    // ------------------------------------------------------------------ widgets

    private static AssetOverviewResponse Build(AssetOverviewSnapshot data, List<OverviewAsset> assets)
    {
        var before = data.AsOf.AddDays(-CompareDays);
        var earlier = assets.Where(a => a.CreatedAt is null || a.CreatedAt < before).ToList();
        AssetOverviewKpi Share(int count) => new(count, Percent(count, assets.Count));

        var scores = assets.Select(a => data.HealthScore(a, data.AsOf)).OfType<double>().ToList();
        var health = Average(scores);
        var healthBefore = Average(earlier.Select(a => data.HealthScore(a, before)).OfType<double>().ToList());
        var values = Values(data, assets, earlier, before);
        var critical = assets.Where(IsCritical).ToList();

        return new AssetOverviewResponse(
            data.Day,
            DateTime.UtcNow,
            new AssetOverviewCards(
                new AssetOverviewKpi(assets.Count, null, Change(assets.Count, earlier.Count), "%"),
                Share(assets.Count(a => Same(StatusOf(a), "Active"))),
                Share(assets.Count(a => Same(StatusOf(a), "Under Maintenance"))),
                Share(critical.Count),
                new AssetOverviewKpi(health, null, health is null || healthBefore is null ? null : Math.Round(health.Value - healthBefore.Value, 1), "pts"),
                scores.Count,
                values.FirstOrDefault(),
                values),
            assets.GroupBy(CategoryOf, StringComparer.OrdinalIgnoreCase)
                .Select(g => new AssetOverviewCategory(g.Key, g.Count(), Percent(g.Count(), assets.Count),
                    g.GroupBy(a => a.SubCategory ?? Uncategorized, StringComparer.OrdinalIgnoreCase)
                        .Select(s => new AssetOverviewSlice(s.Key, s.Count(), Percent(s.Count(), g.Count())))
                        .OrderByDescending(s => s.Count).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList()))
                .OrderByDescending(c => c.Count).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            Slices(HealthBands, assets.Select(data.HealthOf).ToList()),
            Slices(Statuses, assets.Select(StatusOf).ToList()),
            new AssetOverviewInsights(
                critical.Count,
                Pick(data, assets, DueMaintenance).Count(),
                DueDays,
                Pick(data, assets, WithoutCustodian).Count(),
                Pick(data, assets, WithoutDocuments).Count()),
            assets.GroupBy(data.SiteOf).Select(g => Site(data, g.Key, g.ToList()))
                .OrderBy(s => s.Id is null).ThenByDescending(s => s.Assets).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            Aging(data, assets),
            critical.Take(CriticalRows).Select(a => Row(data, a)).ToList());
    }

    /// <summary>
    /// Value per currency (amounts in different currencies are never added up), the currency of most assets first.
    /// Retired and disposed assets have none. The change is against the value 30 days before of the assets held then.
    /// </summary>
    private static List<AssetOverviewValue> Values(AssetOverviewSnapshot data, List<OverviewAsset> assets, List<OverviewAsset> earlier, DateTime before)
    {
        static bool Held(OverviewAsset asset) => asset.Cost is not null && !Same(asset.Status, "Disposed") && !Same(asset.Status, "Retired") && !Same(asset.Status, "Scrapped");

        var valuesBefore = earlier.Where(Held).GroupBy(a => a.Currency ?? string.Empty).ToDictionary(g => g.Key, g => g.Sum(a => data.ValueOf(a, before)!.Value.Value));
        return assets.Where(Held)
            .GroupBy(a => a.Currency ?? string.Empty)
            .Select(g =>
            {
                var values = g.Select(a => data.ValueOf(a, data.AsOf)!.Value).ToList();
                var total = values.Sum(v => v.Value);
                return new AssetOverviewValue(
                    g.Key.Length == 0 ? null : g.Key, Math.Round(total, 2), Math.Round(g.Sum(a => a.Cost!.Value), 2),
                    Change(total, valuesBefore.GetValueOrDefault(g.Key)), values.Count, values.Count(v => v.AtCost));
            })
            .OrderByDescending(v => v.Assets).ThenBy(v => v.Currency, StringComparer.Ordinal)
            .ToList();
    }

    private static AssetOverviewSite Site(AssetOverviewSnapshot data, OverviewSite? site, List<OverviewAsset> assets)
    {
        var located = assets.Select(a => a.Location).Where(l => l.Latitude is not null && l.Longitude is not null).ToList();
        var online = assets.Count(a => data.Connectivity(a).State == AssetOverviewSnapshot.Online);
        return new AssetOverviewSite(
            site?.Id, site?.Name ?? "Unassigned", assets.Count, online, Percent(online, assets.Count),
            located.Count == 0 ? null : Math.Round(located.Average(l => l.Latitude!.Value), 6),
            located.Count == 0 ? null : Math.Round(located.Average(l => l.Longitude!.Value), 6));
    }

    /// <summary>By completed years since purchase.</summary>
    private static AssetOverviewAging Aging(AssetOverviewSnapshot data, List<OverviewAsset> assets)
    {
        var ages = assets.Where(a => a.PurchaseDate is not null).Select(a => (int)Math.Max(0, (data.AsOf - a.PurchaseDate!.Value).TotalDays / 365.25)).ToList();
        return new AssetOverviewAging(
            AgeBands.Select(b => (b.Name, b.Label, Count: ages.Count(age => age >= b.Min && age <= b.Max)))
                .Select(b => new AssetOverviewAgeBand(b.Name, b.Label, b.Count, Percent(b.Count, ages.Count))).ToList(),
            assets.Count - ages.Count);
    }

    private static AssetOverviewRow Row(AssetOverviewSnapshot data, OverviewAsset a) => new(
        a.Id, a.RegistrationId, a.Tag, a.Name, CategoryOf(a), a.SubCategory, a.AssetType, data.SiteOf(a)?.Name, a.Criticality, StatusOf(a),
        data.HealthOf(a), data.HealthScore(a, data.AsOf), a.Custodian, data.DocumentCount(a), data.MaintenanceDue(a));

    private async Task<AssetQuickDetail> DetailAsync(string? clientId, AssetOverviewSnapshot data, OverviewAsset a, CancellationToken ct)
    {
        var image = a.RegistrationId is null ? null : await repository.GetImageUrlAsync(clientId, a.RegistrationId, ct);
        var documents = a.RegistrationId is null ? [] : await repository.GetDocumentsAsync(clientId, a.RegistrationId, ct);
        var (state, lastSeen) = data.Connectivity(a);
        var site = data.SiteOf(a)?.Name;
        var value = data.ValueOf(a, data.AsOf);

        return new AssetQuickDetail(
            a.Id, a.RegistrationId, a.Tag, a.Name, StatusOf(a), a.Criticality, image ?? a.ImageUrl,
            new AssetQuickOverview(a.AssetType, site, a.Manufacturer, a.InstallationDate, a.Model, state, lastSeen, a.SerialNumber, a.UpdatedAt ?? a.CreatedAt),
            new AssetQuickLocation(site, a.Location.Building, a.Location.Floor, a.Location.Zone, a.Location.Room, a.Location.Path,
                a.Location.Latitude, a.Location.Longitude, a.Custodian, a.CustodianDepartment),
            new AssetQuickMaintenance(data.HealthOf(a), data.HealthScore(a, data.AsOf), a.Condition, a.LastMaintenanceDate, a.NextMaintenanceDate,
                data.OpenOrders(a).Select(o => new AssetQuickWorkOrder(o.Id, o.WorkOrderId, o.Title, o.WorkType, o.Priority, o.Status, o.Due)).ToList()),
            new AssetQuickFinancial(a.PurchaseDate, a.Cost, value is null ? null : Math.Round(value.Value.Value, 2), a.Currency, a.Supplier, a.WarrantyEndDate),
            documents.Concat(a.Documents).Select(d => new AssetQuickDocument(d.Name, d.Type, d.Url, d.UploadedAt)).ToList());
    }

    // ------------------------------------------------------------------ helpers

    internal static string StatusOf(OverviewAsset asset) => asset.Status ?? NoStatus;

    private static string CategoryOf(OverviewAsset asset) => asset.Category ?? Uncategorized;

    private static bool IsCritical(OverviewAsset asset) => Same(asset.Criticality, "Critical");

    /// <summary>The standard names in their order, 0 when unused, then any other value found, most first.</summary>
    private static List<AssetOverviewSlice> Slices(string[] standard, List<string> values)
    {
        var counts = values.GroupBy(v => v, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        return standard.Concat(counts.OrderByDescending(c => c.Value).Select(c => c.Key).Where(name => !standard.Contains(name, StringComparer.OrdinalIgnoreCase)))
            .Select(name => new AssetOverviewSlice(name, counts.GetValueOrDefault(name), Percent(counts.GetValueOrDefault(name), values.Count))).ToList();
    }

    private static double? Average(List<double> values) => values.Count == 0 ? null : Math.Round(values.Average(), 1);

    private static double Percent(double part, double total) => total <= 0 ? 0 : Math.Round(100 * part / total, 1);

    private static double? Change(double current, double before) => before <= 0 ? null : Math.Round(100 * (current - before) / before, 1);

    private static bool Same(string? a, string? b) => a is not null && a.Equals(b, StringComparison.OrdinalIgnoreCase);
}
