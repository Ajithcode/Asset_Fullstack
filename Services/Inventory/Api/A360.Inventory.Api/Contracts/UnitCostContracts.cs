using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Api.Contracts;

/// <summary>
/// Unit Cost Details → Update Cost: the valuation method, the new unit cost and the day it takes effect. A future
/// day is Scheduled and applies when it comes. Leaving UnitCost out changes only the method.
/// </summary>
public sealed record UpdateUnitCostRequest(string? ValuationMethod, double? UnitCost, DateTime? EffectiveDate, string? Remarks = null)
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = Text.Errors();
        if (Text.Clean(ValuationMethod) is null) errors[nameof(ValuationMethod)] = ["Valuation Method is required."];
        else if (ValuationMethods.Parse(ValuationMethod) is null) errors[nameof(ValuationMethod)] = [$"Valuation Method must be one of: {string.Join(", ", ValuationMethods.All)}."];
        if (EffectiveDate is null) errors[nameof(EffectiveDate)] = ["Effective Date is required."];
        else if (EffectiveDate.Value.Date > DateTime.UtcNow.Date.AddYears(1)) errors[nameof(EffectiveDate)] = ["Effective Date can be at most a year ahead."];
        if (UnitCost is < 0) errors[nameof(UnitCost)] = ["Unit Cost cannot be negative."];
        else if (UnitCost is > 1e9) errors[nameof(UnitCost)] = ["Unit Cost is too large."];
        if (Text.Clean(Remarks) is { Length: > 500 }) errors[nameof(Remarks)] = ["Remarks must be at most 500 characters."];
        return errors;
    }
}

/// <param name="UnitCost">The cost in use: the latest Manual Update, unless a receipt came after it, then the cost by the item's method.</param>
/// <param name="CostSource">Where UnitCost comes from: Manual Update, Weighted Average, FIFO, LIFO or Item Master.</param>
/// <param name="CurrentStock">On hand in the stock ledger (one warehouse when filtered).</param>
public sealed record UnitCostRow(
    string ItemId,
    string ItemCode,
    string ItemName,
    string? Specification,
    string? Category,
    string Icon,
    string Uom,
    string ValuationMethod,
    string ValuationBadge,
    double UnitCost,
    string CostSource,
    string Currency,
    double CurrentStock,
    double InventoryValue,
    DateTime? LastCostUpdate,
    string? LastCostSource);

/// <summary>The unit cost the item would have under each method, from its receipts and stock.</summary>
public sealed record MethodCost(string Method, double? UnitCost, double? InventoryValue, bool Selected);

/// <summary>Unit Cost Details and Inventory Valuation for one item.</summary>
public sealed record UnitCostDetail(UnitCostRow Item, double PreviousUnitCost, DateTime DefaultEffectiveDate, IReadOnlyList<MethodCost> Methods,
    UnitCostHistoryRow? Scheduled, IReadOnlyList<UnitCostHistoryRow> RecentHistory);

/// <param name="Status">Applied, Scheduled (effective in future) or Superseded.</param>
public sealed record UnitCostHistoryRow(string? Id, double UnitCost, double? PreviousUnitCost, DateTime EffectiveDate, string Source, string? Reference,
    string? ValuationMethod, double? Quantity, string? Remarks, string Status, bool CanDelete, string? By);

/// <summary>Inventory Valuation across the listed items: totals and the share of value by method.</summary>
public sealed record UnitCostSummary(int Items, double TotalStock, double TotalValue, string Currency, IReadOnlyList<MethodShare> ByMethod, int WithoutCost,
    int UpdatedLast30Days, int Scheduled);

public sealed record MethodShare(string Method, string Badge, int Items, double Value, double Percent);

public sealed record UnitCostFormOptions(IReadOnlyList<string> ValuationMethods, IReadOnlyList<string> Categories, IReadOnlyList<Option> Warehouses,
    IReadOnlyList<string> Sources, DateTime DefaultEffectiveDate);
