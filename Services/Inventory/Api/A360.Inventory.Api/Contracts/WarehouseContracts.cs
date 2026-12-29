using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Api.Contracts;

// ---------------------------------------------------------------- warehouses

/// <summary>
/// The Add / Edit Warehouse form. A blank Warehouse Code gets the next WH-01, WH-02 …; Location is the form's
/// "City, Country"; In-Charge and Contact are the person running it.
/// </summary>
public sealed record SaveWarehouseRequest(
    string? Code,
    string? Name,
    string? Location,
    string? WarehouseType,
    string? InCharge,
    string? Contact,
    double? CapacityVolume,
    double? CapacityItems,
    string? Description = null,
    string? ImageUrl = null,
    string? Site = null,
    string? LocationId = null,
    string? Address = null,
    string? Status = null,
    string? ClientId = null)
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = Text.Errors();
        if (Text.Clean(Code) is { Length: > 30 }) errors[nameof(Code)] = ["Code must be at most 30 characters."];
        errors.Require(nameof(Name), Name);
        errors.Require(nameof(Location), Location, 200);
        errors.Require(nameof(InCharge), InCharge, 100);
        Capacity(errors, nameof(CapacityVolume), CapacityVolume);
        Capacity(errors, nameof(CapacityItems), CapacityItems);
        if (Text.Clean(Contact) is { Length: > 30 }) errors[nameof(Contact)] = ["Contact must be at most 30 characters."];
        return errors;
    }

    internal static void Capacity(Dictionary<string, string[]> errors, string field, double? value)
    {
        if (value is null) errors[field] = [$"{field} is required."];
        else if (value <= 0) errors[field] = [$"{field} must be greater than zero."];
    }

    public void ApplyTo(Warehouse warehouse)
    {
        warehouse.Name = Name!.Trim();
        warehouse.LocationName = Text.Clean(Location);
        warehouse.WarehouseType = Text.Clean(WarehouseType) ?? warehouse.WarehouseType ?? "Central Warehouse";
        warehouse.ManagerName = Text.Clean(InCharge);
        warehouse.ContactPhone = Text.Clean(Contact);
        warehouse.CapacityVolume = CapacityVolume;
        warehouse.CapacityItems = CapacityItems;
        warehouse.Description = Text.Clean(Description);
        warehouse.ImageUrl = Text.Clean(ImageUrl) ?? warehouse.ImageUrl;
        warehouse.Site = Text.Clean(Site) ?? warehouse.Site;
        warehouse.LocationId = Text.Clean(LocationId) ?? warehouse.LocationId;
        warehouse.Address = Text.Clean(Address) ?? warehouse.Address;
        if (Status is not null || warehouse.Status is null) warehouse.Status = RecordStatuses.Of(Status);
    }
}

/// <summary>Mark Active / Mark Inactive in the warehouse menu.</summary>
public sealed record WarehouseStatusRequest(string? Status);

/// <summary>Stock held in a warehouse / store / bin, from the ledger's balances.</summary>
public sealed record StockFigures(double TotalQuantity, double InStock, double Reserved, int DistinctItems, int LowStockItems, int OutOfStockItems, double StockValue)
{
    public static readonly StockFigures None = new(0, 0, 0, 0, 0, 0, 0);
}

/// <summary>How full a place is: items against its item capacity, and volume against its volume capacity.</summary>
public sealed record Utilization(double? CapacityItems, double ItemsStored, double? ItemUtilizationPercent, double? CapacityVolume, double OccupiedVolume,
    double? VolumeUtilizationPercent, string Status)
{
    /// <param name="nearFull">Percent from which a place is Near Full (Settings).</param>
    public static Utilization Of(double? capacityItems, double stored, double? capacityVolume, double occupied, double nearFull = 90)
    {
        double? itemPercent = capacityItems is > 0 ? Math.Round(stored / capacityItems.Value * 100, 1) : null;
        double? volumePercent = capacityVolume is > 0 ? Math.Round(occupied / capacityVolume.Value * 100, 1) : null;
        var peak = Math.Max(itemPercent ?? 0, volumePercent ?? 0);
        var status = itemPercent is null && volumePercent is null ? "Not Set"
            : peak >= 100 ? "Full"
            : peak >= nearFull ? "Near Full"
            : stored <= 0 && occupied <= 0 ? "Empty"
            : "Available";
        return new(capacityItems, stored, itemPercent, capacityVolume, Math.Round(occupied, 3), volumePercent, status);
    }
}

public sealed record WarehouseResponse(
    string Id,
    string Code,
    string Name,
    string Label,
    string? Location,
    string? WarehouseType,
    string? InCharge,
    string? Contact,
    double? CapacityVolume,
    double? CapacityItems,
    string? Description,
    string? ImageUrl,
    string? Site,
    string? LocationId,
    string? Address,
    string Status,
    int StoreCount,
    int BinCount,
    StockFigures Stock,
    Utilization Utilization,
    string? ClientId,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt)
{
    public static WarehouseResponse From(Warehouse w, int storeCount = 0, int binCount = 0, StockFigures? stock = null, double occupiedVolume = 0, double nearFull = 90)
    {
        stock ??= StockFigures.None;
        return new(w.Id, w.Code, w.Name, $"{w.Code} – {w.Name}", w.LocationName, w.WarehouseType, w.ManagerName, w.ContactPhone, w.CapacityVolume, w.CapacityItems,
            w.Description, w.ImageUrl, w.Site, w.LocationId, w.Address, w.Status ?? RecordStatuses.Active, storeCount, binCount, stock,
            Utilization.Of(w.CapacityItems, stock.TotalQuantity, w.CapacityVolume, occupiedVolume, nearFull), w.ClientId, w.CreatedBy, w.CreatedAt, w.UpdatedBy, w.UpdatedAt);
    }
}

/// <summary>The Warehouse Details panel: the warehouse with its Stores and Bins tabs.</summary>
public sealed record WarehouseDetailResponse(WarehouseResponse Warehouse, IReadOnlyList<StoreResponse> Stores, IReadOnlyList<BinResponse> Bins);

public sealed record WarehouseSummary(int Total, int Active, int Inactive, int Stores, int Bins, double TotalQuantity, double StockValue);

/// <summary>
/// Dropdowns and suggested codes for the three Add forms. NextStoreCode needs nothing; NextBinCode and Stores follow
/// the chosen warehouse / store.
/// </summary>
public sealed record WarehouseFormOptions(
    string NextWarehouseCode,
    string NextStoreCode,
    string? NextBinCode,
    IReadOnlyList<string> WarehouseTypes,
    IReadOnlyList<string> StoreTypes,
    IReadOnlyList<Option> Warehouses,
    IReadOnlyList<Option> Stores,
    IReadOnlyList<string> Statuses);

// ---------------------------------------------------------------- stores

/// <summary>The Add / Edit Store form. A blank code gets the next ST-01, ST-02 ….</summary>
public sealed record SaveStoreRequest(
    string? WarehouseId,
    string? Name,
    string? StoreType,
    string? InCharge,
    string? Code = null,
    string? Description = null,
    string? Status = null)
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = Text.Errors();
        errors.Require(nameof(WarehouseId), WarehouseId);
        errors.Require(nameof(Name), Name);
        if (Text.Clean(Code) is { Length: > 30 }) errors[nameof(Code)] = ["Code must be at most 30 characters."];
        if (Text.Clean(InCharge) is { Length: > 100 }) errors[nameof(InCharge)] = ["InCharge must be at most 100 characters."];
        return errors;
    }

    public void ApplyTo(InventoryStore store)
    {
        store.Name = Name!.Trim();
        store.StoreType = Text.Clean(StoreType) ?? store.StoreType ?? "General Store";
        store.InCharge = Text.Clean(InCharge);
        store.Description = Text.Clean(Description);
        if (Status is not null || store.Status is null) store.Status = RecordStatuses.Of(Status);
    }
}

public sealed record StoreResponse(
    string Id,
    string WarehouseId,
    string? WarehouseCode,
    string? WarehouseName,
    string Code,
    string Name,
    string Label,
    string? StoreType,
    string? InCharge,
    string? Description,
    string Status,
    int BinCount,
    StockFigures Stock,
    Utilization Utilization,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt)
{
    /// <param name="bins">The store's bins, already with their effective item counts.</param>
    public static StoreResponse From(InventoryStore s, Warehouse? warehouse, IReadOnlyList<BinResponse> bins, StockFigures? stock = null, double nearFull = 90) =>
        new(s.Id, s.WarehouseId, s.WarehouseCode, warehouse?.Name, s.Code, s.Name, $"{s.Code} – {s.Name}", s.StoreType, s.InCharge, s.Description,
            s.Status ?? RecordStatuses.Active, bins.Count, stock ?? StockFigures.None,
            Utilization.Of(bins.Any(b => b.Capacity is > 0) ? bins.Sum(b => b.Capacity ?? 0) : null, bins.Sum(b => b.CurrentItemCount), null,
                bins.Sum(b => b.OccupiedVolume), nearFull),
            s.CreatedBy, s.CreatedAt, s.UpdatedBy, s.UpdatedAt);
}

// ---------------------------------------------------------------- bins

/// <summary>
/// The Add / Edit Bin form. Bin Code is suggested by form-options (BIN-A11, BIN-A12 … in ST-01). Current Item Count is
/// what was counted when the bin was set up; once stock is posted to the bin the ledger's figure is used.
/// </summary>
public sealed record SaveBinRequest(
    string? WarehouseId,
    string? StoreId,
    string? Code,
    string? Name,
    double? Capacity,
    double? CurrentItemCount = null,
    double? OccupiedVolume = null,
    string? Zone = null,
    string? Aisle = null,
    string? Rack = null,
    string? Shelf = null,
    string? Description = null,
    string? Status = null)
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = Text.Errors();
        errors.Require(nameof(WarehouseId), WarehouseId);
        errors.Require(nameof(StoreId), StoreId);
        errors.Require(nameof(Code), Code, 40);
        errors.Require(nameof(Name), Name);
        SaveWarehouseRequest.Capacity(errors, nameof(Capacity), Capacity);
        errors.NotNegative(nameof(CurrentItemCount), CurrentItemCount);
        errors.NotNegative(nameof(OccupiedVolume), OccupiedVolume);
        return errors;
    }

    public void ApplyTo(StorageBin bin)
    {
        bin.Code = Code!.Trim().ToUpperInvariant();
        bin.Name = Text.Clean(Name);
        bin.Capacity = Capacity;
        bin.CurrentItemCount = CurrentItemCount ?? bin.CurrentItemCount;
        bin.OccupiedVolume = OccupiedVolume ?? bin.OccupiedVolume;
        bin.Zone = Text.Clean(Zone);
        bin.Aisle = Text.Clean(Aisle);
        bin.Rack = Text.Clean(Rack);
        bin.Shelf = Text.Clean(Shelf);
        bin.Description = Text.Clean(Description);
        if (Status is not null || bin.Status is null) bin.Status = RecordStatuses.Of(Status);
    }
}

/// <param name="CurrentItemCount">Item units in the bin: the ledger's on hand once the bin has stock entries, else the counted figure.</param>
/// <param name="QuantityOnHand">The ledger's on hand for the bin.</param>
public sealed record BinResponse(
    string Id,
    string WarehouseId,
    string? WarehouseCode,
    string? StoreId,
    string? StoreCode,
    string Code,
    string? Name,
    string Label,
    double? Capacity,
    double CurrentItemCount,
    double OccupiedVolume,
    double QuantityOnHand,
    bool FromLedger,
    double? AvailableCapacity,
    Utilization Utilization,
    string? Zone,
    string? Aisle,
    string? Rack,
    string? Shelf,
    string? Description,
    string Status,
    DateTime? CreatedAt,
    DateTime? UpdatedAt)
{
    public static BinResponse From(StorageBin b, double onHand = 0, bool hasLedger = false, double nearFull = 90)
    {
        var count = hasLedger ? onHand : b.CurrentItemCount;
        return new(b.Id, b.WarehouseId, b.WarehouseCode, b.StoreId, b.StoreCode, b.Code, b.Name, b.Name is null ? b.Code : $"{b.Code} – {b.Name}", b.Capacity,
            count, b.OccupiedVolume, onHand, hasLedger, b.Capacity is > 0 ? Math.Max(0, b.Capacity.Value - count) : null,
            Utilization.Of(b.Capacity, count, null, b.OccupiedVolume, nearFull), b.Zone, b.Aisle, b.Rack, b.Shelf, b.Description, b.Status ?? RecordStatuses.Active,
            b.CreatedAt, b.UpdatedAt);
    }
}

// ---------------------------------------------------------------- hierarchy and capacity

/// <summary>One node of the Location Hierarchy tree (Warehouse › Store › Bin).</summary>
public sealed record HierarchyNode(string Type, string Id, string Code, string Name, string Label, string Status, double ItemsStored, Utilization Utilization,
    IReadOnlyList<HierarchyNode> Children);

/// <summary>A row of the Capacity &amp; Utilization tab.</summary>
public sealed record CapacityRow(string Level, string Id, string Code, string Name, string? Parent, Utilization Utilization);

public sealed record CapacityReport(Utilization Overall, int Full, int NearFull, int Empty, IReadOnlyList<CapacityRow> Rows);
