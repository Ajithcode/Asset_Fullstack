namespace A360.Dashboard.Repository.AssetOverview;

// Read-only views of records other services own in the shared Asset360 database.

public sealed record OverviewAsset(
    string Id,
    string? RegistrationId,
    string? Tag,
    string? Name,
    string? Model,
    string? Manufacturer,
    string? SerialNumber,
    string? Status,
    string? Condition,
    string? Criticality,
    string? Category,
    string? SubCategory,
    string? AssetType,
    string? Description,
    string? ImageUrl,
    OverviewLocation Location,
    string? Custodian,
    string? CustodianDepartment,
    DateTime? PurchaseDate,
    DateTime? InstallationDate,
    double? Cost,
    string? Currency,
    string? Supplier,
    DateTime? WarrantyEndDate,
    double? LifespanYears,
    DateTime? LastMaintenanceDate,
    DateTime? NextMaintenanceDate,
    IReadOnlyList<OverviewDocument> Documents,
    DateTime? CreatedAt,
    DateTime? UpdatedAt);

public sealed record OverviewLocation(
    string? SiteId, string? SiteName, string? Building, string? Floor, string? Zone, string? Room, string? Path, double? Latitude, double? Longitude);

public sealed record OverviewDocument(string? Name, string? Type, string? Url, DateTime? UploadedAt);

public sealed record OverviewSite(string Id, string Name, string? Code);

/// <summary>How a Master Data asset type loses value. Life is in years; the percentages are 0-100.</summary>
public sealed record OverviewAssetType(string Name, string? DepreciationMethod, double? Life, double? SalvagePercent, double? RatePercent);

public sealed record OverviewAssessment(string AssetId, DateTime Date, double? Score, string? Condition);

/// <param name="Due">due_date, else the scheduled or planned start date.</param>
public sealed record OverviewWorkOrder(string Id, string? WorkOrderId, string AssetId, string? Title, string? WorkType, string? Priority, string? Status, DateTime? Due);

/// <summary>A tag linked to an asset in Tag Management; AssetId is a registration id or an asset tag.</summary>
public sealed record OverviewTag(string? TagId, string? Value, string? AssetId);

/// <summary>The newest network reading of a tag.</summary>
public sealed record OverviewTagReading(string TagId, DateTime LastSeenAt, string? Status);
