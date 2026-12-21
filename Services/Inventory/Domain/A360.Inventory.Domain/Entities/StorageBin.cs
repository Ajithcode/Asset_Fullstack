using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Inventory.Domain.Entities;

/// <summary>A bin / shelf position inside a warehouse, normally inside one of its stores.</summary>
public class StorageBin : BaseEntity
{
    [BsonElement("warehouse_id")]
    public string WarehouseId { get; set; } = null!;

    [BsonElement("warehouse_code")]
    public string? WarehouseCode { get; set; }

    /// <summary>The store the bin sits in; null for bins made before stores existed.</summary>
    [BsonElement("store_id")]
    public string? StoreId { get; set; }

    [BsonElement("store_code")]
    public string? StoreCode { get; set; }

    [BsonElement("code")]
    public string Code { get; set; } = null!;

    /// <summary>What the bin holds, e.g. "Mechanical", "Fast Moving".</summary>
    [BsonElement("name")]
    public string? Name { get; set; }

    [BsonElement("zone")]
    public string? Zone { get; set; }

    [BsonElement("aisle")]
    public string? Aisle { get; set; }

    [BsonElement("rack")]
    public string? Rack { get; set; }

    [BsonElement("shelf")]
    public string? Shelf { get; set; }

    /// <summary>Number of item units the bin can hold (shown as utilisation, not enforced on receipts).</summary>
    [BsonElement("capacity")]
    public double? Capacity { get; set; }

    /// <summary>Item units counted in the bin when it was set up / last counted; the ledger's on-hand figure wins once the bin has stock entries.</summary>
    [BsonElement("current_item_count")]
    public double CurrentItemCount { get; set; }

    [BsonElement("occupied_volume")]
    public double OccupiedVolume { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }
}
