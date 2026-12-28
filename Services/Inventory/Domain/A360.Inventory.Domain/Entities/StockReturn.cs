using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Inventory.Domain.Entities;

/// <summary>
/// Material brought back from a posted Stock Issue (RT-000001). Good and unused material goes back into stock through
/// the ledger; damaged or expired material is only recorded.
/// </summary>
public class StockReturn : BaseEntity
{
    [BsonElement("return_number")]
    public string ReturnNumber { get; set; } = null!;

    [BsonElement("return_date")]
    public DateTime ReturnDate { get; set; }

    [BsonElement("issue_id")]
    public string IssueId { get; set; } = null!;

    [BsonElement("issue_number")]
    public string IssueNumber { get; set; } = null!;

    [BsonElement("line_no")]
    public int LineNo { get; set; }

    /// <summary>1, 2, 3 … per issue line; unique, so two returns saved at once cannot both use the same remaining quantity.</summary>
    [BsonElement("sequence")]
    public int Sequence { get; set; }

    [BsonElement("item_id")]
    public string ItemId { get; set; } = null!;

    [BsonElement("item_code")]
    public string ItemCode { get; set; } = null!;

    [BsonElement("item_name")]
    public string? ItemName { get; set; }

    [BsonElement("uom")]
    public string? Uom { get; set; }

    [BsonElement("quantity")]
    public double Quantity { get; set; }

    /// <summary>See <see cref="ReturnConditions"/>.</summary>
    [BsonElement("condition")]
    public string Condition { get; set; } = null!;

    [BsonElement("reason")]
    public string Reason { get; set; } = null!;

    [BsonElement("restocked")]
    public bool Restocked { get; set; }

    /// <summary>The ledger entries that put it back into stock.</summary>
    [BsonElement("transaction_numbers")]
    public List<string> TransactionNumbers { get; set; } = [];
}

public static class ReturnConditions
{
    public const string Good = "Good – Restock";
    public const string Damaged = "Damaged";
    public const string Expired = "Expired";
    public const string Unused = "Unused – Sealed";

    public static readonly string[] All = [Good, Damaged, Expired, Unused];

    public static bool GoesBackToStock(string condition) => condition is Good or Unused;

    public static string? Of(string? text)
    {
        static string Key(string? s) => new((s ?? "").Where(char.IsLetter).Select(char.ToLowerInvariant).ToArray());
        return All.FirstOrDefault(c => Key(c) == Key(text));
    }
}
