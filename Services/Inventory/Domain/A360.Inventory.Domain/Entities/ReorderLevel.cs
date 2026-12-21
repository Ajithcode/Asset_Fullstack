using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Inventory.Domain.Entities;

/// <summary>
/// An item's minimum / reorder / maximum level in one warehouse (one row per item and warehouse; the bin is where it
/// is kept). The current stock typed on the form is used until the stock ledger holds the item in that warehouse.
/// </summary>
public class ReorderLevel : BaseEntity
{
    [BsonElement("item_id")]
    public string ItemId { get; set; } = null!;

    [BsonElement("item_code")]
    public string ItemCode { get; set; } = null!;

    [BsonElement("item_name")]
    public string? ItemName { get; set; }

    [BsonElement("warehouse_id")]
    public string WarehouseId { get; set; } = null!;

    [BsonElement("warehouse_code")]
    public string? WarehouseCode { get; set; }

    [BsonElement("bin_id")]
    public string? BinId { get; set; }

    [BsonElement("bin_code")]
    public string? BinCode { get; set; }

    [BsonElement("current_stock")]
    public double CurrentStock { get; set; }

    [BsonElement("minimum_level")]
    public double MinimumLevel { get; set; }

    [BsonElement("reorder_level")]
    public double ReorderPoint { get; set; }

    [BsonElement("maximum_level")]
    public double? MaximumLevel { get; set; }

    [BsonElement("reorder_quantity")]
    public double ReorderQuantity { get; set; }

    [BsonElement("lead_time_days")]
    public int LeadTimeDays { get; set; }

    /// <summary>By Quantity, Up to Maximum or By Consumption (<see cref="ReorderMethods"/>).</summary>
    [BsonElement("reorder_method")]
    public string ReorderMethod { get; set; } = ReorderMethods.ByQuantity;

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    /// <summary>The open purchase request raised for this row, so it is not suggested twice.</summary>
    [BsonElement("open_request_id")]
    public string? OpenRequestId { get; set; }

    [BsonElement("open_request_number")]
    public string? OpenRequestNumber { get; set; }

    [BsonElement("open_request_qty")]
    public double OpenRequestQty { get; set; }
}

/// <summary>Reorder Settings, one per client.</summary>
public class ReorderSettings : BaseEntity
{
    [BsonElement("default_lead_time_days")]
    public int DefaultLeadTimeDays { get; set; } = 7;

    [BsonElement("default_reorder_method")]
    public string DefaultReorderMethod { get; set; } = ReorderMethods.ByQuantity;

    [BsonElement("rows_per_page")]
    public int RowsPerPage { get; set; } = 5;

    /// <summary>Days of usage looked at by By Consumption.</summary>
    [BsonElement("consumption_window_days")]
    public int ConsumptionWindowDays { get; set; } = 90;

    /// <summary>Days of cover By Consumption orders on top of the lead time.</summary>
    [BsonElement("cover_days")]
    public int CoverDays { get; set; } = 30;
}

/// <summary>A purchase request raised from Reorder Suggestions (PR-000001).</summary>
public class InventoryPurchaseRequest : BaseEntity
{
    [BsonElement("request_number")]
    public string RequestNumber { get; set; } = null!;

    [BsonElement("request_status")]
    public string RequestStatus { get; set; } = PurchaseRequestStatuses.Requested;

    [BsonElement("required_by")]
    public DateTime? RequiredBy { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    [BsonElement("lines")]
    public List<PurchaseRequestLine> Lines { get; set; } = [];

    [BsonElement("total_cost")]
    public double TotalCost { get; set; }

    /// <summary>When it was set Received (on-time delivery is measured against RequiredBy).</summary>
    [BsonElement("received_at")]
    public DateTime? ReceivedAt { get; set; }
}

public class PurchaseRequestLine
{
    [BsonElement("reorder_level_id")]
    public string ReorderLevelId { get; set; } = null!;

    [BsonElement("item_id")]
    public string ItemId { get; set; } = null!;

    [BsonElement("item_code")]
    public string ItemCode { get; set; } = null!;

    [BsonElement("item_name")]
    public string? ItemName { get; set; }

    [BsonElement("warehouse_id")]
    public string WarehouseId { get; set; } = null!;

    [BsonElement("warehouse_code")]
    public string? WarehouseCode { get; set; }

    [BsonElement("current_stock")]
    public double CurrentStock { get; set; }

    [BsonElement("quantity")]
    public double Quantity { get; set; }

    [BsonElement("uom")]
    public string? Uom { get; set; }

    [BsonElement("unit_cost")]
    public double UnitCost { get; set; }

    [BsonElement("supplier")]
    public string? Supplier { get; set; }
}

public static class ReorderMethods
{
    public const string ByQuantity = "By Quantity";
    public const string UpToMaximum = "Up to Maximum";
    public const string ByConsumption = "By Consumption";

    public static readonly string[] All = [ByQuantity, UpToMaximum, ByConsumption];

    public static string? Of(string? text)
    {
        var key = new string((text ?? "").Where(char.IsLetter).ToArray()).ToLowerInvariant();
        return key switch
        {
            "byquantity" or "quantity" or "fixed" or "fixedquantity" => ByQuantity,
            "uptomaximum" or "maximum" or "max" or "minmax" => UpToMaximum,
            "byconsumption" or "consumption" or "usage" => ByConsumption,
            _ => null,
        };
    }
}

public static class ReorderStatuses
{
    public const string BelowMinimum = "Below Minimum";
    public const string AtReorderLevel = "At Reorder Level";
    public const string Adequate = "Adequate";
    public const string Overstock = "Overstock";

    public static readonly string[] All = [BelowMinimum, AtReorderLevel, Adequate, Overstock];

    public static string Of(double stock, ReorderLevel r) =>
        stock < r.MinimumLevel || stock <= 0 ? BelowMinimum
        : stock <= r.ReorderPoint ? AtReorderLevel
        : r.MaximumLevel is > 0 && stock > r.MaximumLevel ? Overstock
        : Adequate;
}

public static class PurchaseRequestStatuses
{
    public const string Requested = "Requested";
    public const string Cancelled = "Cancelled";
    public const string Ordered = "Ordered";
    public const string Received = "Received";

    public static readonly string[] All = [Requested, Ordered, Received, Cancelled];

    public static bool IsOpen(string status) => status is Requested or Ordered;
}
