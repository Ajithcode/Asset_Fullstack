using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Inventory.Domain.Entities;

/// <summary>
/// A unit cost set on the Unit Cost screen (Manual Update), or a change of valuation method. Purchase (GRN) costs
/// are not copied here: they are read from the stock ledger's receipts.
/// </summary>
public class UnitCostEntry : BaseEntity
{
    [BsonElement("item_id")]
    public string ItemId { get; set; } = null!;

    [BsonElement("item_code")]
    public string ItemCode { get; set; } = null!;

    [BsonElement("unit_cost")]
    public double UnitCost { get; set; }

    [BsonElement("previous_unit_cost")]
    public double PreviousUnitCost { get; set; }

    /// <summary>A calendar day (UTC midnight). A future day is Scheduled until it comes.</summary>
    [BsonElement("effective_date")]
    public DateTime EffectiveDate { get; set; }

    [BsonElement("valuation_method")]
    public string ValuationMethod { get; set; } = ValuationMethods.WeightedAverage;

    [BsonElement("previous_valuation_method")]
    public string? PreviousValuationMethod { get; set; }

    /// <summary>Manual Update or Method Change (<see cref="UnitCostSources"/>).</summary>
    [BsonElement("source")]
    public string Source { get; set; } = UnitCostSources.Manual;

    [BsonElement("remarks")]
    public string? Remarks { get; set; }
}

public static class ValuationMethods
{
    public const string WeightedAverage = "Weighted Average";
    public const string Fifo = "FIFO";
    public const string Lifo = "LIFO";

    public static readonly string[] All = [WeightedAverage, Fifo, Lifo];

    public static string Of(InventoryItem item) => Parse(item.ValuationMethod) ?? WeightedAverage;

    /// <summary>The list badge: Weighted Avg, FIFO, LIFO.</summary>
    public static string Short(string method) => method == WeightedAverage ? "Weighted Avg" : method;

    public static string? Parse(string? text)
    {
        var key = new string((text ?? "").Where(char.IsLetter).ToArray()).ToLowerInvariant();
        return key switch
        {
            "weightedaverage" or "weightedavg" or "average" or "avg" or "wac" or "movingaverage" => WeightedAverage,
            "fifo" or "firstinfirstout" => Fifo,
            "lifo" or "lastinfirstout" => Lifo,
            _ => null,
        };
    }
}

public static class UnitCostSources
{
    public const string Manual = "Manual Update";
    public const string MethodChange = "Method Change";
    public const string Purchase = "Purchase (GRN)";
    public const string Return = "Return";
    public const string Adjustment = "Stock Adjustment";
    public const string ItemMaster = "Item Master";
    public const string Import = "Import";
    public const string Initial = "Initial Cost";

    /// <summary>Costs set by a person rather than by the ledger.</summary>
    public static readonly string[] Entered = [Manual, Import, Initial];

    public static readonly string[] All = [Manual, Import, Initial, MethodChange, Purchase, Return, Adjustment, ItemMaster];
}
