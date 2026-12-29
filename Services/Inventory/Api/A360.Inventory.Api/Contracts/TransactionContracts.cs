using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Api.Contracts;

/// <summary>
/// Posts one stock movement. Item, warehouse and bin may be given by id or by code. Other modules (Maintenance, WIP,
/// ERP) set SourceModule + ExternalReference so a retried posting is not counted twice.
/// </summary>
public sealed record PostStockTransactionRequest(
    string? TransactionType,
    string? ItemId,
    string? ItemCode,
    double Quantity,
    double? UnitCost,
    string? WarehouseId,
    string? WarehouseCode,
    string? BinId,
    string? BinCode,
    string? ToWarehouseId,
    string? ToWarehouseCode,
    string? ToBinId,
    string? ToBinCode,
    string? BatchNo,
    string? ReferenceType,
    string? ReferenceId,
    string? ReferenceNumber,
    string? SourceModule,
    string? ExternalReference,
    string? ReservationId,
    string? Supplier,
    string? Reason,
    string? Remarks,
    DateTime? TransactionDate,
    string? ClientId,
    string? PostedBy = null);

public sealed record ReverseTransactionRequest(string? Reason);

public sealed record StockTransactionResponse(
    string Id,
    string TransactionNumber,
    string TransactionType,
    string Direction,
    DateTime TransactionDate,
    string ItemId,
    string? ItemCode,
    string? ItemName,
    string? Uom,
    double Quantity,
    double UnitCost,
    double TotalCost,
    string WarehouseId,
    string? WarehouseCode,
    string? BinId,
    string? BinCode,
    string? ToWarehouseId,
    string? ToWarehouseCode,
    string? ToBinId,
    string? ToBinCode,
    string? BatchNo,
    string? ReferenceType,
    string? ReferenceId,
    string? ReferenceNumber,
    string? SourceModule,
    string? ExternalReference,
    string? ReservationId,
    string? Supplier,
    string? Reason,
    string? Remarks,
    double? BalanceAfter,
    string Status,
    string? ReversalOfId,
    string? ReversedById,
    DateTime? ReversedAt,
    string? ReversedBy,
    string? CreatedBy,
    DateTime? CreatedAt,
    bool Duplicate = false,
    double SignedQuantity = 0)
{
    public static StockTransactionResponse From(StockTransaction t, bool duplicate = false) =>
        new(t.Id, t.TransactionNumber, t.TransactionType, DirectionOf(t.TransactionType), t.TransactionDate, t.ItemId, t.ItemCode, t.ItemName, t.Uom,
            t.Quantity, t.UnitCost, t.TotalCost, t.WarehouseId, t.WarehouseCode, t.BinId, t.BinCode, t.ToWarehouseId, t.ToWarehouseCode, t.ToBinId, t.ToBinCode,
            t.BatchNo, t.ReferenceType, t.ReferenceId, t.ReferenceNumber, t.SourceModule, t.ExternalReference, t.ReservationId, t.Supplier, t.Reason, t.Remarks,
            t.BalanceAfter, t.Status ?? StockTransactionStatuses.Posted, t.ReversalOfId, t.ReversedById, t.ReversedAt, t.ReversedBy, t.CreatedBy, t.CreatedAt, duplicate,
            SignedOf(t));

    /// <summary>
    /// What the entry did to the item's total on hand: + in, − out, 0 for a transfer. A reversal does the opposite of the
    /// entry it undoes, whose type it names in its remarks ("Reversal of ISS-000004 (Issue)").
    /// </summary>
    private static double SignedOf(StockTransaction t)
    {
        var reversal = t.TransactionType == StockTransactionTypes.Reversal;
        var type = reversal ? t.Remarks?[(t.Remarks.LastIndexOf('(') + 1)..].TrimEnd(')') ?? string.Empty : t.TransactionType;
        if (type == StockTransactionTypes.Transfer) return 0;
        return StockTransactionTypes.IsInbound(type) != reversal ? t.Quantity : -t.Quantity;
    }

    /// <summary>In, Out, Transfer or Reversal, for the list's direction badge.</summary>
    public static string DirectionOf(string type) =>
        type == StockTransactionTypes.Transfer ? "Transfer"
        : type == StockTransactionTypes.Reversal ? "Reversal"
        : StockTransactionTypes.IsInbound(type) ? "In" : "Out";
}

public sealed record TransactionTypeCount(string TransactionType, int Count, double Quantity, double Value);

public sealed record TransactionSummary(
    DateTime From,
    DateTime To,
    int Total,
    double ReceivedValue,
    double IssuedValue,
    int Reversed,
    IReadOnlyList<TransactionTypeCount> ByType);

public sealed record TransactionFormOptions(
    IReadOnlyList<string> TransactionTypes,
    IReadOnlyList<string> ReferenceTypes,
    IReadOnlyList<string> AdjustmentReasons,
    IReadOnlyList<Option> Warehouses,
    IReadOnlyList<string> Statuses);
