using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Inventory.Domain.Entities;

/// <summary>A WO / WIP posting received while automatic stock updates were off. It becomes a ledger entry when completed.</summary>
public class HeldPosting : BaseEntity
{
    /// <summary>WO or WIP.</summary>
    [BsonElement("source")]
    public string Source { get; set; } = null!;

    /// <summary>Issue, Consumption or Return.</summary>
    [BsonElement("transaction_type")]
    public string TransactionType { get; set; } = null!;

    [BsonElement("reference_number")]
    public string ReferenceNumber { get; set; } = null!;

    [BsonElement("reference_id")]
    public string? ReferenceId { get; set; }

    [BsonElement("item_id")]
    public string ItemId { get; set; } = null!;

    [BsonElement("item_code")]
    public string? ItemCode { get; set; }

    [BsonElement("item_name")]
    public string? ItemName { get; set; }

    [BsonElement("uom")]
    public string? Uom { get; set; }

    [BsonElement("quantity")]
    public double Quantity { get; set; }

    /// <summary>The item's cost when received; the ledger sets the real one on completion.</summary>
    [BsonElement("unit_cost")]
    public double UnitCost { get; set; }

    [BsonElement("warehouse_id")]
    public string? WarehouseId { get; set; }

    [BsonElement("bin_id")]
    public string? BinId { get; set; }

    [BsonElement("batch_no")]
    public string? BatchNo { get; set; }

    [BsonElement("transaction_date")]
    public DateTime? TransactionDate { get; set; }

    [BsonElement("posted_by")]
    public string? PostedBy { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    [BsonElement("external_reference")]
    public string? ExternalReference { get; set; }
}
