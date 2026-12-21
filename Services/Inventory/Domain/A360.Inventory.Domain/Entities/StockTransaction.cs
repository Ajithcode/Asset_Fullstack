using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Inventory.Domain.Entities;

/// <summary>
/// One posted entry of the stock ledger. Entries are never edited or deleted: a mistake is undone by a Reversal
/// entry (<see cref="ReversalOfId"/>), which marks the original Reversed.
/// </summary>
public class StockTransaction : BaseEntity
{
    [BsonElement("transaction_number")]
    public string TransactionNumber { get; set; } = null!;

    /// <summary>See <c>StockTransactionTypes</c>: Receipt, Issue, Return, Transfer, Adjustment In, Adjustment Out, Consumption, Scrap, Reversal.</summary>
    [BsonElement("transaction_type")]
    public string TransactionType { get; set; } = null!;

    [BsonElement("transaction_date")]
    public DateTime TransactionDate { get; set; }

    [BsonElement("item_id")]
    public string ItemId { get; set; } = null!;

    [BsonElement("item_code")]
    public string? ItemCode { get; set; }

    [BsonElement("item_name")]
    public string? ItemName { get; set; }

    [BsonElement("uom")]
    public string? Uom { get; set; }

    /// <summary>Always positive; the type says which way stock moves.</summary>
    [BsonElement("quantity")]
    public double Quantity { get; set; }

    [BsonElement("unit_cost")]
    public double UnitCost { get; set; }

    [BsonElement("total_cost")]
    public double TotalCost { get; set; }

    [BsonElement("warehouse_id")]
    public string WarehouseId { get; set; } = null!;

    [BsonElement("warehouse_code")]
    public string? WarehouseCode { get; set; }

    [BsonElement("bin_id")]
    public string? BinId { get; set; }

    [BsonElement("bin_code")]
    public string? BinCode { get; set; }

    /// <summary>Destination of a Transfer.</summary>
    [BsonElement("to_warehouse_id")]
    public string? ToWarehouseId { get; set; }

    [BsonElement("to_warehouse_code")]
    public string? ToWarehouseCode { get; set; }

    [BsonElement("to_bin_id")]
    public string? ToBinId { get; set; }

    [BsonElement("to_bin_code")]
    public string? ToBinCode { get; set; }

    [BsonElement("batch_no")]
    public string? BatchNo { get; set; }

    /// <summary>What the movement is for: Work Order, Job Order, Purchase Order, Asset, Stock Count …</summary>
    [BsonElement("reference_type")]
    public string? ReferenceType { get; set; }

    [BsonElement("reference_id")]
    public string? ReferenceId { get; set; }

    [BsonElement("reference_number")]
    public string? ReferenceNumber { get; set; }

    /// <summary>The module that sent the posting (Inventory, Maintenance, WIP / Operations, ERP …).</summary>
    [BsonElement("source_module")]
    public string? SourceModule { get; set; }

    /// <summary>The sender's own id for the posting; the same source module + external reference posts only once.</summary>
    [BsonElement("external_reference")]
    public string? ExternalReference { get; set; }

    [BsonElement("reservation_id")]
    public string? ReservationId { get; set; }

    [BsonElement("supplier")]
    public string? Supplier { get; set; }

    [BsonElement("reason")]
    public string? Reason { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    /// <summary>Who used or took the material: a technician, or a WIP work cell (e.g. "Line 3 – Assembly").</summary>
    [BsonElement("posted_by")]
    public string? PostedBy { get; set; }

    /// <summary>On-hand quantity of the source balance right after posting.</summary>
    [BsonElement("balance_after")]
    public double? BalanceAfter { get; set; }

    [BsonElement("reversal_of_id")]
    public string? ReversalOfId { get; set; }

    [BsonElement("reversed_by_id")]
    public string? ReversedById { get; set; }

    [BsonElement("reversed_at")]
    public DateTime? ReversedAt { get; set; }

    [BsonElement("reversed_by")]
    public string? ReversedBy { get; set; }
}
