using MongoDB.Bson.Serialization.Attributes;

namespace A360.MasterDataManagement.Domain.ValueObjects;

// Tabs of the Inventory masters (Master Data > Inventory).

/// <summary>Item form, Inventory tab (current stock and reorder level stay on the item itself).</summary>
public class ItemInventory
{
    // Where the item is normally kept; the store must be in the warehouse and the bin in the store.
    [BsonElement("default_warehouse")]
    public MasterDataReference? DefaultWarehouse { get; set; }

    [BsonElement("default_store")]
    public MasterDataReference? DefaultStore { get; set; }

    [BsonElement("default_bin")]
    public MasterDataReference? DefaultBin { get; set; }

    // At or below this the item is in "Reorder" state.
    [BsonElement("minimum_stock")]
    public double? MinimumStock { get; set; }

    [BsonElement("maximum_stock")]
    public double? MaximumStock { get; set; }

    [BsonElement("safety_stock")]
    public double? SafetyStock { get; set; }

    // How much to order when it is reordered.
    [BsonElement("reorder_quantity")]
    public double? ReorderQuantity { get; set; }

    [BsonElement("lead_time_days")]
    public int? LeadTimeDays { get; set; }

    // None, Batch or Serial.
    [BsonElement("tracking")]
    public string Tracking { get; set; } = "None";
}

/// <summary>Item form, Financial tab.</summary>
public class ItemFinancial
{
    [BsonElement("unit_cost")]
    public decimal? UnitCost { get; set; }

    [BsonElement("currency")]
    public string? Currency { get; set; }

    // FIFO, Weighted Average or Standard Cost.
    [BsonElement("valuation_method")]
    public string? ValuationMethod { get; set; }

    [BsonElement("last_purchase_price")]
    public decimal? LastPurchasePrice { get; set; }

    [BsonElement("tax_rate_percent")]
    public double? TaxRatePercent { get; set; }

    // Points at a supplier in this service.
    [BsonElement("preferred_supplier")]
    public MasterDataReference? PreferredSupplier { get; set; }

    [BsonElement("gl_account")]
    public string? GlAccount { get; set; }

    [BsonElement("cost_center")]
    public string? CostCenter { get; set; }
}

/// <summary>A name / value pair, e.g. "Voltage" = "12 V".</summary>
public class ItemSpecification
{
    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("value")]
    public string? Value { get; set; }
}

/// <summary>Item form, Additional tab.</summary>
public class ItemAdditional
{
    // Points at a manufacturer in this service.
    [BsonElement("manufacturer")]
    public MasterDataReference? Manufacturer { get; set; }

    [BsonElement("brand")]
    public string? Brand { get; set; }

    [BsonElement("model_number")]
    public string? ModelNumber { get; set; }

    [BsonElement("barcode")]
    public string? Barcode { get; set; }

    [BsonElement("specifications")]
    public List<ItemSpecification> Specifications { get; set; } = [];

    [BsonElement("weight_kg")]
    public double? WeightKg { get; set; }

    // e.g. "30 x 20 x 10 cm".
    [BsonElement("dimensions")]
    public string? Dimensions { get; set; }

    [BsonElement("shelf_life_days")]
    public int? ShelfLifeDays { get; set; }

    [BsonElement("storage_conditions")]
    public string? StorageConditions { get; set; }

    [BsonElement("is_hazardous")]
    public bool IsHazardous { get; set; }

    // Asset types in this service the item fits.
    [BsonElement("compatible_asset_types")]
    public List<MasterDataReference> CompatibleAssetTypes { get; set; } = [];

    // Other items that can be used instead.
    [BsonElement("alternate_items")]
    public List<MasterDataReference> AlternateItems { get; set; } = [];
}

/// <summary>Item form, Settings tab.</summary>
public class ItemSettings
{
    [BsonElement("is_stockable")]
    public bool IsStockable { get; set; } = true;

    [BsonElement("is_purchasable")]
    public bool IsPurchasable { get; set; } = true;

    [BsonElement("is_issuable")]
    public bool IsIssuable { get; set; } = true;

    // A critical spare: shortages are flagged first.
    [BsonElement("is_critical")]
    public bool IsCritical { get; set; }

    [BsonElement("requires_issue_approval")]
    public bool RequiresIssueApproval { get; set; }

    [BsonElement("allow_negative_stock")]
    public bool AllowNegativeStock { get; set; }

    [BsonElement("track_expiry")]
    public bool TrackExpiry { get; set; }

    // Raise a purchase request when stock reaches the reorder level.
    [BsonElement("auto_reorder")]
    public bool AutoReorder { get; set; }

    [BsonElement("notes")]
    public string? Notes { get; set; }
}

/// <summary>Item Category form, Hierarchy tab (the parent itself stays on the category).</summary>
public class ItemCategoryHierarchy
{
    [BsonElement("display_order")]
    public int? DisplayOrder { get; set; }

    [BsonElement("allow_sub_categories")]
    public bool AllowSubCategories { get; set; } = true;

    // Items can be placed directly in this category (off = only in its sub-categories).
    [BsonElement("allow_items")]
    public bool AllowItems { get; set; } = true;
}

/// <summary>Item Category form, Settings tab: defaults for new items in the category.</summary>
public class ItemCategorySettings
{
    // Points at a UOM in this service.
    [BsonElement("default_uom")]
    public MasterDataReference? DefaultUom { get; set; }

    [BsonElement("valuation_method")]
    public string? ValuationMethod { get; set; }

    [BsonElement("tracking")]
    public string? Tracking { get; set; }

    [BsonElement("is_stockable")]
    public bool IsStockable { get; set; } = true;

    [BsonElement("requires_issue_approval")]
    public bool RequiresIssueApproval { get; set; }

    [BsonElement("gl_account")]
    public string? GlAccount { get; set; }

    [BsonElement("notes")]
    public string? Notes { get; set; }
}

/// <summary>One extra conversion: 1 of this UOM = Factor of the other UOM.</summary>
public class UomConversion
{
    [BsonElement("to_uom")]
    public MasterDataReference ToUom { get; set; } = null!;

    [BsonElement("factor")]
    public double Factor { get; set; }
}

/// <summary>UOM form, Conversion tab (the factor to the base UOM stays on the UOM itself).</summary>
public class UomConversionSettings
{
    // This UOM is the base of its type (its factor is 1).
    [BsonElement("is_base_unit")]
    public bool IsBaseUnit { get; set; }

    // Points at the base UOM of the same type; ConversionFactor says how many base units one of this is.
    [BsonElement("base_uom")]
    public MasterDataReference? BaseUom { get; set; }

    [BsonElement("conversions")]
    public List<UomConversion> Conversions { get; set; } = [];
}

/// <summary>UOM form, Settings tab.</summary>
public class UomSettings
{
    [BsonElement("decimal_places")]
    public int DecimalPlaces { get; set; }

    [BsonElement("allow_fractions")]
    public bool AllowFractions { get; set; }

    // Nearest, Up or Down.
    [BsonElement("rounding")]
    public string Rounding { get; set; } = "Nearest";

    [BsonElement("notes")]
    public string? Notes { get; set; }
}

/// <summary>Warehouse form, Settings tab.</summary>
public class WarehouseSettings
{
    // Main, Spare Parts, Maintenance, Project Site, Transit, Quarantine.
    [BsonElement("warehouse_type")]
    public string? WarehouseType { get; set; }

    // Points at a site in this service.
    [BsonElement("site")]
    public MasterDataReference? Site { get; set; }

    // Points at a stock status in this service given to stock received here.
    [BsonElement("default_stock_status")]
    public MasterDataReference? DefaultStockStatus { get; set; }

    [BsonElement("capacity")]
    public double? Capacity { get; set; }

    // e.g. "sq m", "pallets".
    [BsonElement("capacity_unit")]
    public string? CapacityUnit { get; set; }

    [BsonElement("operating_hours")]
    public string? OperatingHours { get; set; }

    [BsonElement("allow_negative_stock")]
    public bool AllowNegativeStock { get; set; }

    [BsonElement("requires_issue_approval")]
    public bool RequiresIssueApproval { get; set; }

    [BsonElement("requires_transfer_approval")]
    public bool RequiresTransferApproval { get; set; }

    // Pre-selected on stock transactions; at most one per client.
    [BsonElement("is_default")]
    public bool IsDefault { get; set; }

    [BsonElement("notes")]
    public string? Notes { get; set; }
}

/// <summary>Stock Status form, Usage &amp; Rules tab (the Usage text stays on the status itself).</summary>
public class StockStatusRules
{
    [BsonElement("allow_issue")]
    public bool AllowIssue { get; set; } = true;

    [BsonElement("allow_transfer")]
    public bool AllowTransfer { get; set; } = true;

    [BsonElement("allow_reservation")]
    public bool AllowReservation { get; set; } = true;

    // Stock in this status counts towards the available quantity.
    [BsonElement("counts_as_available")]
    public bool CountsAsAvailable { get; set; } = true;

    [BsonElement("triggers_reorder")]
    public bool TriggersReorder { get; set; }

    // Moving stock into this status needs approval.
    [BsonElement("requires_approval")]
    public bool RequiresApproval { get; set; }

    // Applied automatically: Manual, Stock Is Zero, At Or Below Minimum, Below Reorder Level.
    [BsonElement("auto_apply_when")]
    public string AutoApplyWhen { get; set; } = "Manual";
}

/// <summary>Stock Status form, Settings tab.</summary>
public class StockStatusSettings
{
    [BsonElement("display_order")]
    public int? DisplayOrder { get; set; }

    [BsonElement("notify_on_change")]
    public bool NotifyOnChange { get; set; }

    // Built-in statuses cannot be deleted.
    [BsonElement("is_locked")]
    public bool IsLocked { get; set; }

    [BsonElement("notes")]
    public string? Notes { get; set; }
}
