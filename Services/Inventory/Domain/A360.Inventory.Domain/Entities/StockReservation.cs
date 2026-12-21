using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Inventory.Domain.Entities;

/// <summary>Stock held for a work order / job order so nobody else issues it.</summary>
public class StockReservation : BaseEntity
{
    [BsonElement("reservation_number")]
    public string ReservationNumber { get; set; } = null!;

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

    [BsonElement("bin_id")]
    public string? BinId { get; set; }

    [BsonElement("bin_code")]
    public string? BinCode { get; set; }

    [BsonElement("batch_no")]
    public string? BatchNo { get; set; }

    [BsonElement("quantity")]
    public double Quantity { get; set; }

    [BsonElement("quantity_issued")]
    public double QuantityIssued { get; set; }

    [BsonElement("quantity_released")]
    public double QuantityReleased { get; set; }

    [BsonElement("reference_type")]
    public string? ReferenceType { get; set; }

    [BsonElement("reference_id")]
    public string? ReferenceId { get; set; }

    [BsonElement("reference_number")]
    public string? ReferenceNumber { get; set; }

    [BsonElement("source_module")]
    public string? SourceModule { get; set; }

    [BsonElement("external_reference")]
    public string? ExternalReference { get; set; }

    [BsonElement("required_by")]
    public DateTime? RequiredBy { get; set; }

    [BsonElement("requested_by")]
    public string? RequestedBy { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    [BsonElement("closed_at")]
    public DateTime? ClosedAt { get; set; }

    [BsonIgnore]
    public double QuantityOpen => Math.Max(0, Quantity - QuantityIssued - QuantityReleased);
}
