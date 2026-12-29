using Microsoft.AspNetCore.Mvc;

namespace A360.Dashboard.Api.Contracts;

/// <summary>
/// The filter bar of the Asset Overview dashboard. Empty or "all" means no filter. <c>asOf</c> is a day (default today): only
/// assets registered by then count, and age, health and value are those of that day. The status, location and other fields of
/// an asset are always the current ones, because their history is not kept.
/// </summary>
public sealed class AssetOverviewQuery
{
    [FromQuery(Name = "asOf")]
    public DateTime? AsOf { get; init; }

    /// <summary>A site by id, code or name; "unassigned" for assets without a site.</summary>
    [FromQuery(Name = "siteId")]
    public string? SiteId { get; init; }

    [FromQuery(Name = "category")]
    public string? Category { get; init; }

    [FromQuery(Name = "assetType")]
    public string? AssetType { get; init; }

    [FromQuery(Name = "status")]
    public string? Status { get; init; }

    public Dictionary<string, string[]> Validate() =>
        AsOf is { } day && (day.Year < 2000 || day.Date > DateTime.UtcNow.Date)
            ? new() { ["asOf"] = ["asOf must be a day between 2000-01-01 and today (UTC)."] }
            : [];

    /// <summary>The end of the chosen day, or now when that is today.</summary>
    public DateTime Moment(DateTime now) =>
        AsOf is { } day && DateTime.SpecifyKind(day.Date, DateTimeKind.Utc).AddDays(1) is var end && end < now ? end : now;

    public static string? Clean(string? value) =>
        value?.Trim() is { Length: > 0 } text && !text.Equals("all", StringComparison.OrdinalIgnoreCase) ? text : null;
}

public sealed record AssetOverviewSiteOption(string Id, string Name, string? Code, int AssetCount);

public sealed record AssetOverviewOption(string Name, int AssetCount);

public sealed record AssetOverviewTypeOption(string Name, string Category, int AssetCount);

public sealed record AssetOverviewFiltersResponse(
    IReadOnlyList<AssetOverviewSiteOption> Sites,
    IReadOnlyList<AssetOverviewOption> Categories,
    IReadOnlyList<AssetOverviewTypeOption> AssetTypes,
    IReadOnlyList<AssetOverviewOption> Statuses);

/// <param name="Percent">Share of all assets shown.</param>
/// <param name="Change">Against 30 days before; null when there is nothing to compare with.</param>
/// <param name="ChangeUnit">"%" (relative change) or "pts" (points).</param>
public sealed record AssetOverviewKpi(double? Value, double? Percent = null, double? Change = null, string? ChangeUnit = null);

/// <param name="Currency">Null when the assets carry no currency.</param>
/// <param name="Assets">How many assets have a cost in this currency.</param>
/// <param name="AssetsAtCost">Those counted at full cost: no purchase date, or no useful life on the asset or its type.</param>
public sealed record AssetOverviewValue(string? Currency, double Value, double Cost, double? Change, int Assets, int AssetsAtCost);

/// <param name="AssessedAssets">Assets with a health score; the average covers only these.</param>
public sealed record AssetOverviewCards(
    AssetOverviewKpi TotalAssets,
    AssetOverviewKpi ActiveAssets,
    AssetOverviewKpi UnderMaintenance,
    AssetOverviewKpi CriticalAssets,
    AssetOverviewKpi AverageHealthScore,
    int AssessedAssets,
    AssetOverviewValue? LifecycleValue,
    IReadOnlyList<AssetOverviewValue> LifecycleValueByCurrency);

public sealed record AssetOverviewSlice(string Name, int Count, double Percent);

/// <param name="Percent">Share of all assets; each sub-category's is its share of the category.</param>
public sealed record AssetOverviewCategory(string Name, int Count, double Percent, IReadOnlyList<AssetOverviewSlice> SubCategories);

/// <param name="Percent">Share of the assets with a purchase date.</param>
public sealed record AssetOverviewAgeBand(string Name, string Label, int Count, double Percent);

public sealed record AssetOverviewAging(IReadOnlyList<AssetOverviewAgeBand> Bands, int WithoutPurchaseDate);

/// <param name="Id">Null for assets without a site.</param>
/// <param name="Online">Assets whose tag is online now.</param>
/// <param name="Latitude">Average position of the site's assets that have coordinates; null when none has.</param>
public sealed record AssetOverviewSite(string? Id, string Name, int Assets, int Online, double OnlinePercent, double? Latitude, double? Longitude);

public sealed record AssetOverviewInsights(int CriticalAssets, int DueForMaintenance, int DueDays, int WithoutCustodian, int WithoutDocuments);

/// <param name="Health">Healthy, Warning, Critical or Unknown.</param>
/// <param name="MaintenanceDue">Its next maintenance or open work order date, whichever is first.</param>
public sealed record AssetOverviewRow(
    string Id, string? AssetRegistrationId, string? AssetTag, string? AssetName, string Category, string? SubCategory, string? AssetType, string? Site,
    string? Criticality, string Status, string Health, double? HealthScore, string? Custodian, int Documents, DateTime? MaintenanceDue);

/// <param name="AsOf">The day the figures are for (UTC).</param>
public sealed record AssetOverviewResponse(
    DateTime AsOf,
    DateTime GeneratedAt,
    AssetOverviewCards Cards,
    IReadOnlyList<AssetOverviewCategory> Categories,
    IReadOnlyList<AssetOverviewSlice> Health,
    IReadOnlyList<AssetOverviewSlice> Statuses,
    AssetOverviewInsights Insights,
    IReadOnlyList<AssetOverviewSite> Sites,
    AssetOverviewAging Aging,
    IReadOnlyList<AssetOverviewRow> CriticalAssets);

public sealed record AssetOverviewPage(IReadOnlyList<AssetOverviewRow> Items, int Page, int PageSize, int Total);

// ---- Asset Quick View ----

/// <param name="Connectivity">Online, Idle, Offline, Unknown (linked tag not heard in 24 h) or Not connected.</param>
public sealed record AssetQuickOverview(
    string? AssetType, string? Site, string? Manufacturer, DateTime? Commissioned, string? Model, string Connectivity, DateTime? LastSeenAt, string? SerialNumber, DateTime? LastUpdate);

public sealed record AssetQuickLocation(
    string? Site, string? Building, string? Floor, string? Zone, string? Room, string? Path, double? Latitude, double? Longitude, string? Custodian, string? Department);

public sealed record AssetQuickWorkOrder(string Id, string? WorkOrderId, string? Title, string? WorkType, string? Priority, string? Status, DateTime? Due);

public sealed record AssetQuickMaintenance(
    string Health, double? HealthScore, string? Condition, DateTime? LastMaintenance, DateTime? NextMaintenance, IReadOnlyList<AssetQuickWorkOrder> OpenWorkOrders);

public sealed record AssetQuickFinancial(DateTime? PurchaseDate, double? Cost, double? CurrentValue, string? Currency, string? Supplier, DateTime? WarrantyEnd);

public sealed record AssetQuickDocument(string? Name, string? Type, string? Url, DateTime? UploadedAt);

public sealed record AssetQuickDetail(
    string Id, string? AssetRegistrationId, string? AssetTag, string? AssetName, string Status, string? Criticality, string? ImageUrl,
    AssetQuickOverview Overview, AssetQuickLocation Location, AssetQuickMaintenance Maintenance, AssetQuickFinancial Financial, IReadOnlyList<AssetQuickDocument> Documents);

/// <summary>One asset and its place in the filtered list ("1 / 60"); index 0 and no asset when the list is empty.</summary>
public sealed record AssetQuickViewResponse(int Index, int Total, AssetQuickDetail? Asset);
