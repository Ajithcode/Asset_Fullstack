using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Api.Contracts;

/// <summary>The Settings drawers. Send only the screens and fields that change; everything left out keeps its value.</summary>
public sealed record SaveInventorySettingsRequest(
    ItemMasterSettingsRequest? ItemMaster = null,
    SparePartSettingsRequest? SpareParts = null,
    ItemCategorySettingsRequest? ItemCategory = null,
    SupplierSettingsRequest? Supplier = null,
    StockTransferSettingsRequest? StockTransfer = null,
    StockAdjustmentSettingsRequest? StockAdjustment = null,
    ReservationSettingsRequest? Reservation = null,
    BatchSerialSettingsRequest? BatchSerial = null,
    WarehouseSettingsRequest? Warehouse = null,
    UnitCostSettingsRequest? UnitCost = null,
    WoWipSettingsRequest? WoWip = null);

/// <param name="LowStockRule">at-or-below (default) or below the reorder level.</param>
public sealed record ItemMasterSettingsRequest(int? RowsPerPage = null, string? LowStockRule = null);

/// <param name="PrQtyMode">reorder (the reorder quantity) or gap (what brings stock to twice the reorder level, if more).</param>
public sealed record SparePartSettingsRequest(int? RowsPerPage = null, string? PrQtyMode = null);

public sealed record ItemCategorySettingsRequest(int? RowsPerPage = null, string? CodePrefix = null, bool? RequireDescription = null);

public sealed record SupplierSettingsRequest(int? ExpiryWindowDays = null, string? DefaultPaymentTerms = null, string? DefaultCurrency = null);

public sealed record StockTransferSettingsRequest(bool? RequireApproval = null, bool? ShowAvailableTo = null, string? DefaultType = null);

public sealed record StockAdjustmentSettingsRequest(bool? RequireApproval = null, bool? RequireLineRemarks = null);

public sealed record ReservationSettingsRequest(bool? RequireApproval = null, int? DefaultDays = null);

public sealed record BatchSerialSettingsRequest(int? NearExpiryMonths = null);

public sealed record WarehouseSettingsRequest(int? HealthyPercent = null, int? NearFullPercent = null);

public sealed record UnitCostSettingsRequest(string? DefaultValuationMethod = null);

public sealed record WoWipSettingsRequest(bool? AutoUpdates = null);

public sealed record InventorySettingsResponse(ItemMasterPreferences ItemMaster, SparePartPreferences SpareParts, ItemCategoryPreferences ItemCategory,
    SupplierPreferences Supplier, StockTransferPreferences StockTransfer, StockAdjustmentPreferences StockAdjustment, ReservationPreferences Reservation,
    BatchSerialPreferences BatchSerial, WarehousePreferences Warehouse, UnitCostPreferences UnitCost, WoWipPreferences WoWip, string? UpdatedBy, DateTime? UpdatedAt)
{
    public static InventorySettingsResponse From(InventorySettings s) => new(s.ItemMaster, s.SpareParts, s.ItemCategory, s.Supplier, s.StockTransfer, s.StockAdjustment,
        s.Reservation, s.BatchSerial, s.Warehouse, s.UnitCost, s.WoWip, s.UpdatedBy, s.UpdatedAt);
}
