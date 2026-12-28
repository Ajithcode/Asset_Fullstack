namespace A360.Inventory.Domain.Entities;

/// <summary>Stock ledger entry types and which way each moves stock.</summary>
public static class StockTransactionTypes
{
    public const string Receipt = "Receipt";
    public const string Issue = "Issue";
    public const string Return = "Return";
    public const string Transfer = "Transfer";
    public const string AdjustmentIn = "Adjustment In";
    public const string AdjustmentOut = "Adjustment Out";
    public const string Consumption = "Consumption";
    public const string Scrap = "Scrap";
    public const string Reversal = "Reversal";

    /// <summary>Types a client may post (Reversal is made only by reversing an entry).</summary>
    public static readonly string[] Postable = [Receipt, Issue, Return, Transfer, AdjustmentIn, AdjustmentOut, Consumption, Scrap];

    public static readonly string[] All = [.. Postable, Reversal];

    /// <summary>Types that add stock to the source warehouse.</summary>
    public static bool IsInbound(string type) => type is Receipt or Return or AdjustmentIn;

    /// <summary>Types that take stock out of the source warehouse (a Transfer takes it out and puts it in the destination).</summary>
    public static bool IsOutbound(string type) => type is Issue or Consumption or Scrap or AdjustmentOut or Transfer;

    /// <summary>The canonical type for a code or screen label ("GRN", "adjustment-in", "Goods Receipt" …), or null.</summary>
    public static string? Of(string? text)
    {
        var key = new string((text ?? string.Empty).Where(char.IsLetter).ToArray()).ToLowerInvariant();
        return key switch
        {
            "receipt" or "goodsreceipt" or "grn" or "receive" or "stockin" => Receipt,
            "issue" or "materialissue" or "stockout" => Issue,
            "return" or "materialreturn" or "returntostock" => Return,
            "transfer" or "stocktransfer" or "move" => Transfer,
            "adjustmentin" or "adjustin" or "positiveadjustment" or "adjustmentincrease" => AdjustmentIn,
            "adjustmentout" or "adjustout" or "negativeadjustment" or "adjustmentdecrease" => AdjustmentOut,
            "consumption" or "consume" or "materialconsumption" => Consumption,
            "scrap" or "writeoff" => Scrap,
            "reversal" or "reverse" => Reversal,
            _ => null
        };
    }

    /// <summary>Record type name used for numbering, and the built-in prefix.</summary>
    public static (string RecordType, string Prefix) Numbering(string type) => type switch
    {
        Receipt => ("Goods Receipt", "GRN"),
        Issue => ("Material Issue", "ISS"),
        Return => ("Material Return", "RTN"),
        Transfer => ("Stock Transfer", "TRF"),
        AdjustmentIn or AdjustmentOut => ("Stock Adjustment", "ADJ"),
        Consumption => ("Material Consumption", "CON"),
        Scrap => ("Stock Scrap", "SCR"),
        _ => ("Stock Reversal", "REV")
    };
}

public static class StockTransactionStatuses
{
    public const string Posted = "Posted";
    public const string Reversed = "Reversed";
}

public static class ReservationStatuses
{
    public const string Active = "Active";
    public const string PartiallyIssued = "Partially Issued";
    public const string Issued = "Issued";
    public const string Released = "Released";

    public static bool IsOpen(string? status) => status is Active or PartiallyIssued;
}

/// <summary>How an item's total stock compares with its reorder rules.</summary>
public static class StockLevels
{
    public const string InStock = "In Stock";
    public const string LowStock = "Low Stock";
    public const string OutOfStock = "Out of Stock";
    public const string Overstock = "Overstock";

    public static readonly string[] All = [InStock, LowStock, OutOfStock, Overstock];

    public static string Of(InventoryItem item, double onHand) =>
        onHand <= 0 ? OutOfStock
        : onHand <= Math.Max(item.ReorderLevel, item.MinimumStock) ? LowStock
        : item.MaximumStock > 0 && onHand > item.MaximumStock ? Overstock
        : InStock;
}

/// <summary>The Item Master list's status badge: Inactive, Out of Stock, Low Stock or Active.</summary>
public static class ItemDisplayStatuses
{
    public const string Active = "Active";
    public const string LowStock = "Low Stock";
    public const string OutOfStock = "Out of Stock";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, LowStock, OutOfStock, Inactive];

    /// <param name="lowOnlyBelow">The Item Master setting "below": an item exactly at its reorder level is not low yet.</param>
    public static string Of(InventoryItem item, double onHand, bool lowOnlyBelow = false) =>
        item.Status == RecordStatuses.Inactive ? Inactive
        : lowOnlyBelow && onHand > 0 && onHand >= Math.Max(item.ReorderLevel, item.MinimumStock) ? Active
        : StockLevels.Of(item, onHand) switch
        {
            StockLevels.OutOfStock => OutOfStock,
            StockLevels.LowStock => LowStock,
            _ => Active
        };

    /// <summary>Icon key for the list's first column, by category.</summary>
    public static string IconOf(string? category)
    {
        var key = (category ?? string.Empty).Trim().ToLowerInvariant();
        (string Word, string Icon)[] icons =
        [
            ("mechanic", "settings"), ("electric", "zap"), ("hvac", "fan"), ("ppe", "hard-hat"), ("safety", "hard-hat"), ("clean", "spray-can"),
            ("utilit", "droplet"), ("lubric", "droplet"), ("consumable", "flask"), ("chemical", "flask"), ("hydraulic", "gauge"), ("pneumatic", "gauge"),
            ("tool", "wrench"), ("filter", "filter"),
        ];
        return icons.FirstOrDefault(i => key.Contains(i.Word)).Icon ?? "package";
    }
}

public static class RecordStatuses
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static string Of(string? text) =>
        string.Equals(text?.Trim(), Inactive, StringComparison.OrdinalIgnoreCase) ? Inactive : Active;
}

/// <summary>Dropdown values the screens offer (free text is still accepted).</summary>
public static class InventoryLists
{
    public static readonly string[] WarehouseTypes =
        ["Central Warehouse", "Regional Warehouse", "Main Store", "Site Store", "Satellite Store", "Satellite Warehouse", "Cold Store", "Transit", "Quarantine"];

    public static readonly string[] StoreTypes =
        ["General Store", "Spare Parts Store", "Consumables Store", "Chemical Store", "Tool Crib", "Hazardous Store", "Cold Store", "Quarantine Store"];
    public static readonly string[] ItemTypes = ["Spare Part", "Consumable", "Tool", "Raw Material", "Finished Good"];
    public static readonly string[] Units = ["Nos", "Ltr", "Kg", "Box", "Set", "Pair", "Mtr", "Roll", "Pkt", "Can", "Drum"];
    public static readonly string[] ReferenceTypes = ["Work Order", "Job Order", "Purchase Order", "Asset", "Stock Count", "Other"];
    public static readonly string[] AdjustmentReasons = ["Stock Count Variance", "Damaged", "Expired", "Found", "Data Correction", "Other"];
}

/// <summary>The Spare Parts &amp; Consumables screen's two item types, and their code prefixes (SP-000213, CS-000321).</summary>
public static class SparePartTypes
{
    public const string SparePart = "Spare Part";
    public const string Consumable = "Consumable";

    public static readonly string[] All = [SparePart, Consumable];

    /// <summary>The canonical type for a code or label ("spare-part", "SP", "consumables" …), or null.</summary>
    public static string? Of(string? text) =>
        new string((text ?? string.Empty).Where(char.IsLetter).ToArray()).ToLowerInvariant() switch
        {
            "sparepart" or "spareparts" or "spare" or "sp" or "part" => SparePart,
            "consumable" or "consumables" or "cs" => Consumable,
            _ => null
        };

    /// <summary>
    /// A type for an item saved without one (Item Master has no type field): consumable-like categories make a
    /// Consumable, anything else a Spare Part.
    /// </summary>
    public static string Infer(string? category)
    {
        var key = (category ?? string.Empty).ToLowerInvariant();
        string[] consumables = ["consumable", "lubricant", "chemical", "ppe", "safety", "cleaning", "utilit", "oil", "coolant", "stationery"];
        return consumables.Any(key.Contains) ? Consumable : SparePart;
    }

    public static string Prefix(string type) => type == Consumable ? "CS" : "SP";
}
