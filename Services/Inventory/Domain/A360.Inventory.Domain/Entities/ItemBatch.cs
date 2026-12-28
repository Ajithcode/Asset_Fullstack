using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Inventory.Domain.Entities;

/// <summary>
/// A batch / lot of an item (LOT-2026-001): its dates, supplier and PO. Quantities are the ones entered on the form
/// until the stock ledger has entries for the batch; from then on the ledger's figures are reported.
/// </summary>
public class ItemBatch : BaseEntity
{
    [BsonElement("item_id")]
    public string ItemId { get; set; } = null!;

    [BsonElement("item_code")]
    public string ItemCode { get; set; } = null!;

    [BsonElement("item_name")]
    public string? ItemName { get; set; }

    [BsonElement("batch_no")]
    public string BatchNo { get; set; } = null!;

    [BsonElement("manufacturing_date")]
    public DateTime? ManufacturingDate { get; set; }

    [BsonElement("expiry_date")]
    public DateTime? ExpiryDate { get; set; }

    [BsonElement("received_qty")]
    public double ReceivedQty { get; set; }

    [BsonElement("available_qty")]
    public double AvailableQty { get; set; }

    [BsonElement("supplier")]
    public string? Supplier { get; set; }

    [BsonElement("po_no")]
    public string? PoNo { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    // Status (BaseEntity): Active, Quarantine or Blocked; Expired / Consumed are worked out from the dates and stock.
}

/// <summary>One unit of a serial-tracked item (BB6205-001-0101), with where it is and what it is fitted to.</summary>
public class ItemSerial : BaseEntity
{
    [BsonElement("item_id")]
    public string ItemId { get; set; } = null!;

    [BsonElement("item_code")]
    public string ItemCode { get; set; } = null!;

    [BsonElement("batch_id")]
    public string BatchId { get; set; } = null!;

    [BsonElement("batch_no")]
    public string BatchNo { get; set; } = null!;

    [BsonElement("serial_number")]
    public string SerialNumber { get; set; } = null!;

    /// <summary>In Stock, Reserved, Issued, Installed, Under Repair, Returned, Scrapped (<see cref="SerialStatuses"/>).</summary>
    [BsonElement("serial_status")]
    public string SerialStatus { get; set; } = SerialStatuses.InStock;

    [BsonElement("warehouse_id")]
    public string? WarehouseId { get; set; }

    [BsonElement("warehouse_code")]
    public string? WarehouseCode { get; set; }

    [BsonElement("bin_id")]
    public string? BinId { get; set; }

    [BsonElement("bin_code")]
    public string? BinCode { get; set; }

    /// <summary>Work order, project or asset the unit went to (WO-00xxxx / PR-00xxxx).</summary>
    [BsonElement("linked_to")]
    public string? LinkedTo { get; set; }

    [BsonElement("warranty_until")]
    public DateTime? WarrantyUntil { get; set; }

    [BsonElement("history")]
    public List<SerialEvent> History { get; set; } = [];
}

public class SerialEvent
{
    [BsonElement("action")]
    public string Action { get; set; } = null!;

    [BsonElement("status")]
    public string? Status { get; set; }

    [BsonElement("location")]
    public string? Location { get; set; }

    [BsonElement("linked_to")]
    public string? LinkedTo { get; set; }

    [BsonElement("by")]
    public string? By { get; set; }

    [BsonElement("at")]
    public DateTime At { get; set; }
}

public static class SerialStatuses
{
    public const string InStock = "In Stock";
    public const string Reserved = "Reserved";
    public const string Issued = "Issued";
    public const string Installed = "Installed";
    public const string UnderRepair = "Under Repair";
    public const string Returned = "Returned";
    public const string Scrapped = "Scrapped";

    public static readonly string[] All = [InStock, Reserved, Issued, Installed, UnderRepair, Returned, Scrapped];

    /// <summary>Statuses where the unit is in a store, so it has a warehouse / bin.</summary>
    public static bool InStore(string status) => status is InStock or Reserved or Returned;

    public static string? Of(string? text) =>
        All.FirstOrDefault(s => string.Equals(new string(s.Where(char.IsLetter).ToArray()), new string((text ?? "").Where(char.IsLetter).ToArray()),
            StringComparison.OrdinalIgnoreCase));
}

public static class BatchStatuses
{
    public const string Active = "Active";
    public const string Quarantine = "Quarantine";
    public const string Blocked = "Blocked";
    public const string Expired = "Expired";
    public const string Consumed = "Consumed";

    /// <summary>Statuses that can be set; Expired and Consumed follow from the expiry date and the stock.</summary>
    public static readonly string[] Settable = [Active, Quarantine, Blocked];

    public static readonly string[] All = [Active, Quarantine, Blocked, Expired, Consumed];
}

public static class TrackingMethods
{
    public const string None = "None";
    public const string Batch = "Batch / Lot";
    public const string BatchAndSerial = "Batch / Lot / Serial";
    /// <summary>Units have serial numbers, but the ledger does not key the stock by batch.</summary>
    public const string SerialOnly = "Serial Only";

    public static readonly string[] All = [None, Batch, BatchAndSerial, SerialOnly];

    public static string Of(InventoryItem item) =>
        item.SerialTracked ? item.BatchTracked ? BatchAndSerial : SerialOnly : item.BatchTracked ? Batch : None;

    public static string? Parse(string? text)
    {
        var key = new string((text ?? "").Where(char.IsLetter).ToArray()).ToLowerInvariant();
        return key switch
        {
            "none" or "" => None,
            "batch" or "lot" or "batchlot" => Batch,
            "serial" or "batchserial" or "batchlotserial" => BatchAndSerial,
            "serialonly" => SerialOnly,
            _ => null,
        };
    }
}
