using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Inventory.Domain.Entities;

/// <summary>
/// Quantity of one item in one warehouse / bin / batch. Written only by the stock ledger (posting a transaction or a
/// reservation), never by a client directly.
/// </summary>
public class StockBalance : BaseEntity
{
    [BsonElement("item_id")]
    public string ItemId { get; set; } = null!;

    [BsonElement("item_code")]
    public string? ItemCode { get; set; }

    [BsonElement("item_name")]
    public string? ItemName { get; set; }

    [BsonElement("uom")]
    public string? Uom { get; set; }

    [BsonElement("warehouse_id")]
    public string WarehouseId { get; set; } = null!;

    [BsonElement("warehouse_code")]
    public string? WarehouseCode { get; set; }

    /// <summary>Empty string when the stock is not in a bin (kept non-null so the unique key works).</summary>
    [BsonElement("bin_id")]
    public string BinId { get; set; } = string.Empty;

    [BsonElement("bin_code")]
    public string? BinCode { get; set; }

    /// <summary>Empty string when the item is not batch tracked.</summary>
    [BsonElement("batch_no")]
    public string BatchNo { get; set; } = string.Empty;

    [BsonElement("quantity_on_hand")]
    public double QuantityOnHand { get; set; }

    [BsonElement("quantity_reserved")]
    public double QuantityReserved { get; set; }

    /// <summary>Moving average cost of the stock in this balance.</summary>
    [BsonElement("average_cost")]
    public double AverageCost { get; set; }

    [BsonElement("last_movement_at")]
    public DateTime? LastMovementAt { get; set; }

    [BsonIgnore]
    public double QuantityAvailable => QuantityOnHand - QuantityReserved;
}
