using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Api.Contracts;

public sealed record StockBalanceResponse(
    string Id,
    string ItemId,
    string? ItemCode,
    string? ItemName,
    string? Uom,
    string WarehouseId,
    string? WarehouseCode,
    string? BinId,
    string? BinCode,
    string? BatchNo,
    double QuantityOnHand,
    double QuantityReserved,
    double QuantityAvailable,
    double AverageCost,
    double StockValue,
    DateTime? LastMovementAt)
{
    public static StockBalanceResponse From(StockBalance b) =>
        new(b.Id, b.ItemId, b.ItemCode, b.ItemName, b.Uom, b.WarehouseId, b.WarehouseCode, Text.Clean(b.BinId), b.BinCode, Text.Clean(b.BatchNo),
            b.QuantityOnHand, b.QuantityReserved, b.QuantityAvailable, Math.Round(b.AverageCost, 4), Math.Round(b.QuantityOnHand * b.AverageCost, 2), b.LastMovementAt);
}

/// <summary>An item at or below its reorder level, with how much to order.</summary>
public sealed record ReorderSuggestion(
    string ItemId,
    string ItemCode,
    string ItemName,
    string Uom,
    string? Category,
    bool IsCritical,
    double QuantityOnHand,
    double QuantityReserved,
    double QuantityAvailable,
    double ReorderLevel,
    double MinimumStock,
    double MaximumStock,
    double SuggestedOrderQuantity,
    double EstimatedCost,
    string? PreferredSupplier,
    int? LeadTimeDays,
    string StockLevel);
