using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Inventory.Domain.Entities;

/// <summary>
/// A stock-keeping item: spare part, consumable, tool or raw material. The item catalogue of Master Data Management
/// (items) may be linked through <see cref="MasterItemId"/>; stock levels, reorder rules and cost belong here.
/// </summary>
public class InventoryItem : BaseEntity
{
    [BsonElement("item_code")]
    public string ItemCode { get; set; } = null!;

    [BsonElement("item_name")]
    public string ItemName { get; set; } = null!;

    /// <summary>Id of the Master Data Management item this stock item is for, when linked.</summary>
    [BsonElement("master_item_id")]
    public string? MasterItemId { get; set; }

    [BsonElement("part_number")]
    public string? PartNumber { get; set; }

    [BsonElement("category")]
    public string? Category { get; set; }

    [BsonElement("item_group")]
    public string? ItemGroup { get; set; }

    [BsonElement("brand")]
    public string? Brand { get; set; }

    [BsonElement("model")]
    public string? Model { get; set; }

    /// <summary>Spare Part, Consumable, Tool, Raw Material, Finished Good.</summary>
    [BsonElement("item_type")]
    public string? ItemType { get; set; }

    [BsonElement("uom")]
    public string Uom { get; set; } = "Nos";

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("barcode")]
    public string? Barcode { get; set; }

    [BsonElement("image_url")]
    public string? ImageUrl { get; set; }

    /// <summary>Standard / last purchase cost, used when a receipt gives no cost.</summary>
    [BsonElement("unit_cost")]
    public double UnitCost { get; set; }

    [BsonElement("currency")]
    public string? Currency { get; set; }

    /// <summary>Weighted Average, FIFO or LIFO (<see cref="ValuationMethods"/>); null means Weighted Average.</summary>
    [BsonElement("valuation_method")]
    public string? ValuationMethod { get; set; }

    /// <summary>When the unit cost was last set on the Unit Cost screen.</summary>
    [BsonElement("cost_updated_at")]
    public DateTime? CostUpdatedAt { get; set; }

    /// <summary>Total stock (all warehouses) at or below which the item should be reordered.</summary>
    [BsonElement("reorder_level")]
    public double ReorderLevel { get; set; }

    [BsonElement("reorder_quantity")]
    public double ReorderQuantity { get; set; }

    [BsonElement("minimum_stock")]
    public double MinimumStock { get; set; }

    /// <summary>0 means no maximum.</summary>
    [BsonElement("maximum_stock")]
    public double MaximumStock { get; set; }

    [BsonElement("lead_time_days")]
    public int? LeadTimeDays { get; set; }

    [BsonElement("preferred_supplier")]
    public string? PreferredSupplier { get; set; }

    [BsonElement("is_critical")]
    public bool IsCritical { get; set; }

    [BsonElement("batch_tracked")]
    public bool BatchTracked { get; set; }

    /// <summary>Every unit has its own serial number (implies <see cref="BatchTracked"/>).</summary>
    [BsonElement("serial_tracked")]
    public bool SerialTracked { get; set; }

    /// <summary>Prefix of generated serial numbers, e.g. "BB6205" → BB6205-001-0101.</summary>
    [BsonElement("serial_prefix")]
    public string? SerialPrefix { get; set; }

    [BsonElement("default_warehouse_id")]
    public string? DefaultWarehouseId { get; set; }

    /// <summary>Assets the part fits (Asset service ids).</summary>
    [BsonElement("compatible_asset_ids")]
    public List<string> CompatibleAssetIds { get; set; } = [];

    /// <summary>Free-form specifications from the Item Master's Attributes section (size, rating, material …).</summary>
    [BsonElement("attributes")]
    public List<ItemAttribute> Attributes { get; set; } = [];

    /// <summary>The Item Master's Attributes tags (names without a value, e.g. "Rotating", "Sealed").</summary>
    [BsonElement("attribute_tags")]
    public List<string> AttributeTags { get; set; } = [];

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    /// <summary>Documents tab: datasheets, manuals and other attachments.</summary>
    [BsonElement("documents")]
    public List<ItemDocument> Documents { get; set; } = [];
}

public class ItemDocument
{
    [BsonElement("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    /// <summary>Datasheet, Manual, Certificate, Attachment ….</summary>
    [BsonElement("type")]
    public string Type { get; set; } = "Attachment";

    /// <summary>Where the file is kept (normally a Media service URL).</summary>
    [BsonElement("url")]
    public string? Url { get; set; }

    [BsonElement("size_bytes")]
    public long? SizeBytes { get; set; }

    [BsonElement("added_by")]
    public string? AddedBy { get; set; }

    [BsonElement("added_at")]
    public DateTime AddedAt { get; set; }
}

public class ItemAttribute
{
    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("value")]
    public string? Value { get; set; }
}
