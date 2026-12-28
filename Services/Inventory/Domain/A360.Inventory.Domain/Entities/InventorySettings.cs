using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Inventory.Domain.Entities;

/// <summary>
/// The Settings drawers of the Inventory screens, one record per client. Expiry Management and Minimum / Reorder Level
/// keep theirs in <see cref="ExpirySettings"/> and <see cref="ReorderSettings"/>.
/// </summary>
public class InventorySettings : BaseEntity
{
    [BsonElement("item_master")]
    public ItemMasterPreferences ItemMaster { get; set; } = new();

    [BsonElement("spare_parts")]
    public SparePartPreferences SpareParts { get; set; } = new();

    [BsonElement("item_category")]
    public ItemCategoryPreferences ItemCategory { get; set; } = new();

    [BsonElement("supplier")]
    public SupplierPreferences Supplier { get; set; } = new();

    [BsonElement("stock_transfer")]
    public StockTransferPreferences StockTransfer { get; set; } = new();

    [BsonElement("stock_adjustment")]
    public StockAdjustmentPreferences StockAdjustment { get; set; } = new();

    [BsonElement("reservation")]
    public ReservationPreferences Reservation { get; set; } = new();

    [BsonElement("batch_serial")]
    public BatchSerialPreferences BatchSerial { get; set; } = new();

    [BsonElement("warehouse")]
    public WarehousePreferences Warehouse { get; set; } = new();

    [BsonElement("unit_cost")]
    public UnitCostPreferences UnitCost { get; set; } = new();

    [BsonElement("wo_wip")]
    public WoWipPreferences WoWip { get; set; } = new();
}

public class ItemMasterPreferences
{
    public const string AtOrBelow = "at-or-below";
    public const string Below = "below";

    [BsonElement("rows_per_page")]
    public int RowsPerPage { get; set; } = 9;

    /// <summary>When an item counts as low: at-or-below its reorder level, or only below it.</summary>
    [BsonElement("low_stock_rule")]
    public string LowStockRule { get; set; } = AtOrBelow;
}

public class SparePartPreferences
{
    public const string ReorderQuantity = "reorder";
    public const string Gap = "gap";

    [BsonElement("rows_per_page")]
    public int RowsPerPage { get; set; } = 8;

    /// <summary>Purchase request quantity: reorder (the reorder quantity), or gap (what brings stock to twice the reorder level, if more).</summary>
    [BsonElement("pr_qty_mode")]
    public string PrQtyMode { get; set; } = ReorderQuantity;
}

public class ItemCategoryPreferences
{
    [BsonElement("rows_per_page")]
    public int RowsPerPage { get; set; } = 8;

    [BsonElement("code_prefix")]
    public string CodePrefix { get; set; } = "CAT-";

    [BsonElement("require_description")]
    public bool RequireDescription { get; set; }
}

public class SupplierPreferences
{
    /// <summary>A contract ending within this many days is Expiring Soon.</summary>
    [BsonElement("expiry_window_days")]
    public int ExpiryWindowDays { get; set; } = 90;

    [BsonElement("default_payment_terms")]
    public string DefaultPaymentTerms { get; set; } = "30 Days";

    [BsonElement("default_currency")]
    public string DefaultCurrency { get; set; } = "INR";
}

public class StockTransferPreferences
{
    /// <summary>Off: submitting a transfer approves and posts it at once.</summary>
    [BsonElement("require_approval")]
    public bool RequireApproval { get; set; } = true;

    [BsonElement("show_available_to")]
    public bool ShowAvailableTo { get; set; } = true;

    [BsonElement("default_type")]
    public string DefaultType { get; set; } = "Internal Transfer";
}

public class StockAdjustmentPreferences
{
    /// <summary>Off: submitting an adjustment approves and posts it at once.</summary>
    [BsonElement("require_approval")]
    public bool RequireApproval { get; set; } = true;

    /// <summary>On: an adjustment is submitted only when every line has a remark.</summary>
    [BsonElement("require_line_remarks")]
    public bool RequireLineRemarks { get; set; }
}

public class ReservationPreferences
{
    /// <summary>Off: submitting a reservation approves it and holds the stock at once.</summary>
    [BsonElement("require_approval")]
    public bool RequireApproval { get; set; } = true;

    /// <summary>Length of the period a new reservation starts with.</summary>
    [BsonElement("default_days")]
    public int DefaultDays { get; set; } = 10;
}

public class BatchSerialPreferences
{
    /// <summary>A batch expiring within this many months is Expiring Soon (the screen's Near Expiry).</summary>
    [BsonElement("near_expiry_months")]
    public int NearExpiryMonths { get; set; } = 12;
}

/// <summary>Utilization: Healthy up to the first percentage, Near Full from the second.</summary>
public class WarehousePreferences
{
    [BsonElement("healthy_percent")]
    public int HealthyPercent { get; set; } = 60;

    [BsonElement("near_full_percent")]
    public int NearFullPercent { get; set; } = 90;
}

public class UnitCostPreferences
{
    [BsonElement("default_valuation_method")]
    public string DefaultValuationMethod { get; set; } = ValuationMethods.WeightedAverage;
}

public class WoWipPreferences
{
    /// <summary>Off: WO / WIP postings and approved requests wait as Pending until they are completed.</summary>
    [BsonElement("auto_updates")]
    public bool AutoUpdates { get; set; } = true;
}
