namespace A360.Financial.Repository.Sources;

/// <summary>What to read besides the assets.</summary>
[Flags]
public enum SourceNeeds
{
    None = 0,
    WorkOrders = 1,
    Stock = 2,
    Downtime = 4,
    Meters = 8,
    Disposals = 16,
    Budgets = 32,
    All = WorkOrders | Stock | Downtime | Meters | Disposals | Budgets
}

/// <summary>An asset of the register with its purchase details and its type's financial defaults. Amounts are in Currency.</summary>
public sealed record SourceAsset(
    string Id, string RegistrationId, string? Tag, string? Name, string? Category, string? AssetClass, string? Status, string? Condition, string? Criticality,
    string? Department, string? SiteId, string? SiteName, string? Zone,
    string? PurchaseOrder, string? Invoice, string? Vendor, DateTime? PurchaseDate, DateTime? InstallationDate, decimal? Cost, string? Currency, string? Project,
    double? LifeYears, double? SalvagePercent, double? RatePercent, string? DepreciationMethod, bool Capitalize, decimal? CapitalizationThreshold,
    string? AssetGlAccount, string? DepreciationGlAccount, string? AccumulatedGlAccount, IReadOnlyList<SourceDocument>? Documents = null);

/// <summary>A purchase document kept by the Media service.</summary>
public sealed record SourceDocument(string Name, string Url);

public sealed record SourcePart(string? Number, string Name, decimal Quantity, decimal UnitCost);

public sealed record SourceLabour(string Technician, string? Role, decimal Hours, decimal Rate);

public sealed record SourceWorkOrder(
    string Id, string Number, string? AssetId, string? AssetName, string? WorkType, string? Status, string? Site, string? Vendor, string? Technician, string? Team,
    DateTime Date, IReadOnlyList<SourcePart> Parts, IReadOnlyList<SourceLabour> Labour, decimal AdditionalCost);

/// <summary>Stock issued to an asset outside work orders and jobs, which carry their own material cost. Returns have a negative quantity.</summary>
public sealed record SourceStockUse(string Id, string Number, string? AssetId, string? PartNumber, string PartName, decimal Quantity, decimal Cost, DateTime Date);

public sealed record SourceStockItem(
    string PartNumber, string? ItemCode, string Name, string? Category, decimal? UnitCost, string? Currency, decimal OnHand, decimal? ReorderLevel, string? Supplier,
    int? LeadTimeDays, IReadOnlyList<string> AssetIds);

public sealed record SourceDowntime(string Id, string? AssetId, string? AssetName, string? Cause, DateTime Start, DateTime? End);

/// <summary>A cumulative energy meter reading (kWh or litres).</summary>
public sealed record SourceMeterReading(string Id, string AssetId, string Meter, string Unit, decimal Value, DateTime ReadAt);

public sealed record SourceDisposalAsset(string RegistrationId, string? Name, decimal EstimatedValue);

public sealed record SourceDisposal(
    string Id, string Number, bool Completed, string? Method, DateTime? Date, string? Currency, decimal? Recovered, decimal? BookValue, decimal? DisposalCost,
    IReadOnlyList<SourceDisposalAsset> Assets);

public sealed record SourceBudget(string? AssetId, DateTime Date, decimal Amount);

public sealed record SourceData(
    IReadOnlyList<SourceAsset> Assets,
    IReadOnlyList<SourceWorkOrder> WorkOrders,
    IReadOnlyList<SourceStockUse> StockUses,
    IReadOnlyList<SourceStockItem> StockItems,
    IReadOnlyList<SourceDowntime> Downtime,
    IReadOnlyList<SourceMeterReading> Meters,
    IReadOnlyList<SourceDisposal> Disposals,
    IReadOnlyList<SourceBudget> Budgets);
