using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Api.Contracts;

public sealed record CreateReservationRequest(
    string? ItemId,
    string? ItemCode,
    string? WarehouseId,
    string? WarehouseCode,
    string? BinId,
    string? BinCode,
    string? BatchNo,
    double Quantity,
    string? ReferenceType,
    string? ReferenceId,
    string? ReferenceNumber,
    string? SourceModule,
    string? ExternalReference,
    DateTime? RequiredBy,
    string? RequestedBy,
    string? Remarks,
    string? ClientId);

/// <summary>Only the dates and notes of a reservation can be edited; quantities change by issuing or releasing.</summary>
public sealed record UpdateReservationRequest(DateTime? RequiredBy, string? RequestedBy, string? Remarks);

public sealed record IssueReservationRequest(double? Quantity, string? TransactionType, string? SourceModule, string? ExternalReference, string? Remarks);

public sealed record ReleaseReservationRequest(double? Quantity, string? Reason);

public sealed record ReservationResponse(
    string Id,
    string ReservationNumber,
    string ItemId,
    string? ItemCode,
    string? ItemName,
    string? Uom,
    string WarehouseId,
    string? WarehouseCode,
    string? BinId,
    string? BinCode,
    string? BatchNo,
    double Quantity,
    double QuantityIssued,
    double QuantityReleased,
    double QuantityOpen,
    string? ReferenceType,
    string? ReferenceId,
    string? ReferenceNumber,
    string? SourceModule,
    string? ExternalReference,
    DateTime? RequiredBy,
    bool Overdue,
    string? RequestedBy,
    string? Remarks,
    string Status,
    DateTime? ClosedAt,
    string? CreatedBy,
    DateTime? CreatedAt,
    DateTime? UpdatedAt,
    bool Duplicate = false)
{
    public static ReservationResponse From(StockReservation r, bool duplicate = false) =>
        new(r.Id, r.ReservationNumber, r.ItemId, r.ItemCode, r.ItemName, r.Uom, r.WarehouseId, r.WarehouseCode, r.BinId, r.BinCode, r.BatchNo,
            r.Quantity, r.QuantityIssued, r.QuantityReleased, r.QuantityOpen, r.ReferenceType, r.ReferenceId, r.ReferenceNumber, r.SourceModule,
            r.ExternalReference, r.RequiredBy, ReservationStatuses.IsOpen(r.Status) && r.RequiredBy < DateTime.UtcNow, r.RequestedBy, r.Remarks,
            r.Status ?? ReservationStatuses.Active, r.ClosedAt, r.CreatedBy, r.CreatedAt, r.UpdatedAt, duplicate);
}

public sealed record ReservationSummary(int Open, int Overdue, int PartiallyIssued, int IssuedLast30Days, double OpenQuantityValue);

public sealed record ReservationFormOptions(IReadOnlyList<string> Statuses, IReadOnlyList<string> ReferenceTypes, IReadOnlyList<Option> Warehouses);

public sealed record DashboardResponse(
    int TotalItems,
    double TotalStockValue,
    int LowStockItems,
    int OutOfStockItems,
    int OpenReservations,
    int TransactionsToday,
    int Warehouses,
    IReadOnlyList<WarehouseValue> ValueByWarehouse,
    IReadOnlyList<CategoryValue> ValueByCategory,
    IReadOnlyList<MovingItem> TopMovingItems,
    IReadOnlyList<ReorderSuggestion> ReorderAlerts,
    IReadOnlyList<StockTransactionResponse> RecentTransactions);

public sealed record WarehouseValue(string WarehouseId, string? WarehouseCode, double QuantityOnHand, double StockValue);

public sealed record CategoryValue(string Category, int Items, double StockValue);

public sealed record MovingItem(string ItemId, string? ItemCode, string? ItemName, string? Uom, double QuantityOut, int Movements);
