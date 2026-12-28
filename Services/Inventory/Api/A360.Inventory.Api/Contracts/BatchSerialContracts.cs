using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Api.Contracts;

/// <summary>
/// The Add / Edit Batch / Lot form. A blank Batch / Lot No. gets the next LOT-2026-007. For a serial-tracked item,
/// creating the batch generates a serial number per received unit (GenerateSerials = false to skip): the first
/// Available Qty units In Stock at WarehouseId / BinId, the rest Issued.
/// </summary>
public sealed record SaveBatchRequest(
    string? ItemId,
    string? BatchNo,
    DateTime? ManufacturingDate,
    DateTime? ExpiryDate,
    double? ReceivedQty,
    double? AvailableQty,
    string? Supplier,
    string? PoNo,
    string? Status = null,
    string? Remarks = null,
    bool? GenerateSerials = null,
    string? WarehouseId = null,
    string? BinId = null)
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = Text.Errors();
        errors.Require(nameof(ItemId), ItemId);
        if (Text.Clean(BatchNo) is { Length: > 60 }) errors[nameof(BatchNo)] = ["Batch / Lot No. must be at most 60 characters."];
        if (ManufacturingDate is null) errors[nameof(ManufacturingDate)] = ["Manufacturing Date is required."];
        if (ExpiryDate is null) errors[nameof(ExpiryDate)] = ["Expiry Date is required."];
        else if (ManufacturingDate is { } made && ExpiryDate.Value.Date < made.Date) errors[nameof(ExpiryDate)] = ["Expiry Date cannot be before the Manufacturing Date."];
        if (ReceivedQty is null) errors[nameof(ReceivedQty)] = ["Received Qty is required."];
        else if (ReceivedQty < 0) errors[nameof(ReceivedQty)] = ["Received Qty cannot be negative."];
        if (AvailableQty is null) errors[nameof(AvailableQty)] = ["Available Qty is required."];
        else if (AvailableQty < 0) errors[nameof(AvailableQty)] = ["Available Qty cannot be negative."];
        else if (ReceivedQty is { } received && AvailableQty > received) errors[nameof(AvailableQty)] = ["Available Qty cannot be more than the Received Qty."];
        errors.Require(nameof(Supplier), Supplier);
        errors.Require(nameof(PoNo), PoNo, 60);
        if (Text.Clean(Status) is { } s && !BatchStatuses.Settable.Any(v => Text.Is(v, s)))
        {
            errors[nameof(Status)] = [$"Status must be one of: {string.Join(", ", BatchStatuses.Settable)}."];
        }

        return errors;
    }
}

/// <summary>The Register Serial Number form.</summary>
public sealed record SaveSerialRequest(
    string? BatchId,
    string? SerialNumber,
    string? Status,
    string? WarehouseId,
    string? BinId,
    string? LinkedTo,
    DateTime? WarrantyUntil)
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = Text.Errors();
        errors.Require(nameof(BatchId), BatchId);
        errors.Require(nameof(SerialNumber), SerialNumber, 80);
        if (WarrantyUntil is null) errors[nameof(WarrantyUntil)] = ["Warranty Until is required."];
        var status = Text.Clean(Status) is null ? SerialStatuses.InStock : SerialStatuses.Of(Status);
        if (status is null) errors[nameof(Status)] = [$"Status must be one of: {string.Join(", ", SerialStatuses.All)}."];
        else if (SerialStatuses.InStore(status) && Text.Clean(WarehouseId) is null) errors[nameof(WarehouseId)] = [$"A unit that is {status} needs its warehouse / bin."];
        if (Text.Clean(LinkedTo) is { Length: > 80 }) errors[nameof(LinkedTo)] = ["Linked To must be at most 80 characters."];
        return errors;
    }
}

/// <summary>Settings and the Item Information panel: how an item is tracked, its serial number prefix, category and unit. What is left out stays.</summary>
public sealed record ItemTrackingRequest(string? TrackingMethod, string? SerialPrefix, string? Category = null, string? Uom = null);

/// <summary>The Item Information panel.</summary>
public sealed record TrackedItemInfo(string ItemId, string ItemCode, string ItemName, string? Specification, string? Category, string Uom, string TrackingMethod,
    string SerialPrefix, int BatchCount, int SerialCount, double OnHand);

/// <param name="ExpiryState">Expired, Expiring Soon (within the Settings' months), Valid or No Expiry.</param>
/// <param name="FromLedger">True once the stock ledger has entries for the batch: the quantities are the ledger's.</param>
public sealed record BatchResponse(
    string Id,
    string ItemId,
    string ItemCode,
    string? ItemName,
    string BatchNo,
    DateTime? ManufacturingDate,
    DateTime? ExpiryDate,
    double ReceivedQty,
    double AvailableQty,
    double OnHand,
    double Reserved,
    string? Supplier,
    string? PoNo,
    string Status,
    string ExpiryState,
    int? DaysToExpiry,
    bool FromLedger,
    int SerialCount,
    int SerialsInStock,
    string? Remarks,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt);

public sealed record SerialResponse(
    string Id,
    string ItemId,
    string ItemCode,
    string BatchId,
    string BatchNo,
    string SerialNumber,
    string Status,
    string? WarehouseId,
    string? BinId,
    string? Location,
    string? LinkedTo,
    DateTime? WarrantyUntil,
    string WarrantyState,
    IReadOnlyList<SerialEvent> History,
    string? CreatedBy,
    DateTime? CreatedAt,
    DateTime? UpdatedAt)
{
    public static SerialResponse From(ItemSerial s)
    {
        var today = DateTime.UtcNow.Date;
        var warranty = s.WarrantyUntil is not { } until ? "No Warranty" : until.Date < today ? "Expired" : until.Date <= today.AddDays(30) ? "Expiring Soon" : "Under Warranty";
        var location = s.WarehouseCode is null ? null : s.BinCode is null ? s.WarehouseCode : $"{s.WarehouseCode} / {s.BinCode}";
        return new(s.Id, s.ItemId, s.ItemCode, s.BatchId, s.BatchNo, s.SerialNumber, s.SerialStatus, s.WarehouseId, s.BinId, location, s.LinkedTo, s.WarrantyUntil,
            warranty, s.History, s.CreatedBy, s.CreatedAt, s.UpdatedAt);
    }
}

/// <summary>Tab counts and tiles.</summary>
public sealed record BatchSerialSummary(int Batches, int Serials, int ExpiredBatches, int ExpiringSoon, int Quarantined, Dictionary<string, int> SerialsByStatus,
    double ReceivedQty = 0, double AvailableQty = 0, double ReservedQty = 0, double IssuedQty = 0);

/// <summary>The figures on top of History &amp; Traceability (reversed movements left out).</summary>
/// <param name="WorkOrders">Different work orders the item was issued to.</param>
/// <param name="AssetUsage">Different assets it was issued to or its serials are installed in.</param>
public sealed record TraceabilitySummary(int Receipts, int Issues, int WorkOrders, int AssetUsage);

/// <summary>Update Warranty: the ticked serial numbers, or every one of a batch.</summary>
public sealed record WarrantyRequest(DateTime? WarrantyUntil, List<string>? SerialIds = null, string? BatchId = null);

public sealed record BatchSerialFormOptions(
    string NextBatchNo,
    string? NextSerialNumber,
    string? SerialPrefix,
    IReadOnlyList<Option> Items,
    IReadOnlyList<Option> Batches,
    IReadOnlyList<string> Suppliers,
    IReadOnlyList<Option> Locations,
    IReadOnlyList<string> BatchStatuses,
    IReadOnlyList<string> SerialStatuses,
    IReadOnlyList<string> ExpiryFilters,
    IReadOnlyList<string> TrackingMethods);

/// <summary>One line of History &amp; Traceability.</summary>
public sealed record TraceEvent(DateTime At, string Event, string? Reference, string? BatchNo, string? SerialNumber, double? Quantity, string? Location, string? Details,
    string? By);
