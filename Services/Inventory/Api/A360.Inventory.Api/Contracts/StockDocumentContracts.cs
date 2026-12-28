using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Api.Contracts;

/// <summary>One row of the Receipt / Issue / Transfer / Adjustment / Reserved Items grid.</summary>
/// <param name="Quantity">Received / Issue / Transfer / Reserve Qty; for an adjustment the signed Adjustment Qty (+ adds, − removes).</param>
/// <param name="CountedQty">Adjustment of type Physical Count: the counted quantity (Adjustment Qty = counted − system qty at posting).</param>
/// <param name="UnitCost">Receipts and stock-adding adjustments; blank takes the item's cost. Other lines go out at the ledger's average cost.</param>
public sealed record StockDocumentLineRequest(
    string? ItemId,
    string? ItemCode,
    double? Quantity,
    double? OrderedQty = null,
    double? CountedQty = null,
    double? UnitCost = null,
    string? BinId = null,
    string? ToBinId = null,
    string? BatchNo = null,
    DateTime? RequiredFrom = null,
    DateTime? RequiredTo = null,
    string? Remarks = null);

public sealed record AttachmentRequest(string? FileName, string? Url, long? SizeBytes = null, string? ContentType = null);

/// <summary>
/// The form of every Stock Management screen; each screen uses the fields it shows.
/// <list type="bullet">
/// <item>Stock Receipt: Date, Type (Receipt Type), ReferenceNo (PO Reference), Supplier, Warehouse / Store / Bin.</item>
/// <item>Stock Issue: Date, Type (Issue Type), ReferenceNo, Warehouse / Store / Bin, IssueToType + IssueTo, RequestedBy, Department, Project.</item>
/// <item>Stock Transfer: Date, Type (Transfer Type), From (Warehouse / Store / Bin) and To (ToWarehouse / ToStore / ToBin), ReferenceNo.</item>
/// <item>Stock Adjustment: Date, Warehouse / Store, Type (Increase, Decrease, Physical Count), ReasonCategory, ReferenceNo.</item>
/// <item>Reservation: Date, Type (Reservation Type), RequiredFrom / RequiredTo, RequestedBy, Department, Project, Warehouse / Store.</item>
/// </list>
/// Action: Draft (default: Save as Draft), Post (Post Receipt / Post Issue) or Submit (Submit for Approval / Submit Reservation).
/// </summary>
public sealed record SaveStockDocumentRequest(
    DateTime? Date = null,
    string? Type = null,
    string? ReferenceNo = null,
    string? WarehouseId = null,
    string? StoreId = null,
    string? BinId = null,
    string? ToWarehouseId = null,
    string? ToStoreId = null,
    string? ToBinId = null,
    string? Supplier = null,
    string? ReasonCategory = null,
    string? IssueToType = null,
    string? IssueTo = null,
    string? RequestedBy = null,
    string? Department = null,
    string? Project = null,
    DateTime? RequiredFrom = null,
    DateTime? RequiredTo = null,
    string? Remarks = null,
    List<StockDocumentLineRequest>? Items = null,
    List<AttachmentRequest>? Attachments = null,
    string? Action = null,
    string? ClientId = null);

/// <summary>Approve, reject, cancel, reverse or release: an optional comment / reason.</summary>
public sealed record StockDocumentActionRequest(string? Comment);

public sealed record StockPlaceResponse(string WarehouseId, string? WarehouseCode, string? WarehouseName, string? StoreId, string? StoreCode, string? StoreName,
    string? BinId, string? BinCode, string? BinName, string Label)
{
    public static StockPlaceResponse? From(StockPlace? p) => p is null
        ? null
        : new(p.WarehouseId, p.WarehouseCode, p.WarehouseName, p.StoreId, p.StoreCode, p.StoreName, p.BinId, p.BinCode, p.BinName,
            string.Join(" / ", new[] { Name(p.WarehouseCode, p.WarehouseName), Name(p.StoreCode, p.StoreName), Name(p.BinCode, p.BinName) }.OfType<string>()));

    private static string? Name(string? code, string? name) => code is null ? null : name is null ? code : $"{code} – {name}";
}

/// <summary>A ledger entry or ledger reservation a line made.</summary>
public sealed record LinePosting(string? TransactionId, string? TransactionNumber, string? ReservationId, string? ReservationNumber, string WarehouseId,
    string? BinId, string? BinCode, double Quantity, bool Reversed);

/// <param name="AvailableQty">Available now where the line takes stock from (the source for a transfer).</param>
/// <param name="AvailableQtyTo">Transfer: on hand now at the destination.</param>
/// <param name="AdjustedQty">Adjustment: System Qty + Adjustment Qty.</param>
/// <param name="Total">Quantity × unit cost (Value Change for an adjustment).</param>
public sealed record StockDocumentLineResponse(
    int LineNo,
    string ItemId,
    string ItemCode,
    string ItemName,
    string? Specification,
    string Uom,
    double? OrderedQty,
    double Quantity,
    double? SystemQty,
    double? CountedQty,
    double? AdjustedQty,
    double AvailableQty,
    double? AvailableQtyTo,
    double UnitCost,
    double Total,
    string? BinId,
    string? ToBinId,
    string? BatchNo,
    DateTime? RequiredFrom,
    DateTime? RequiredTo,
    string? Remarks,
    string Availability,
    IReadOnlyList<LinePosting> Postings);

/// <summary>The right-hand summary panel (each screen shows the figures it uses).</summary>
public sealed record StockDocumentSummary(
    int TotalItems,
    double TotalQuantity,
    double? TotalOrderedQty,
    double TotalValue,
    double IncreaseValue,
    double DecreaseValue,
    double NetValueChange,
    string? Period);

/// <summary>A step of the Approval Workflow strip: Done, Current or Pending.</summary>
public sealed record WorkflowStep(string Name, string State, string? By, DateTime? At, string? Comment);

public sealed record StockDocumentResponse(
    string Id,
    string Kind,
    string DocumentNumber,
    DateTime DocumentDate,
    string? Type,
    string? ReasonCategory,
    string? ReferenceNo,
    string? Supplier,
    StockPlaceResponse? Warehouse,
    StockPlaceResponse? ToWarehouse,
    string? IssueToType,
    string? IssueTo,
    string? RequestedBy,
    string? Department,
    string? Project,
    DateTime? RequiredFrom,
    DateTime? RequiredTo,
    string? Remarks,
    string Status,
    IReadOnlyList<StockDocumentLineResponse> Items,
    StockDocumentSummary Summary,
    IReadOnlyList<StockDocumentAttachment> Attachments,
    IReadOnlyList<WorkflowStep> Workflow,
    IReadOnlyList<StockDocumentEvent> History,
    IReadOnlyList<string> AllowedActions,
    DateTime? PostedAt,
    string? PostedBy,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string DisplayStatus,
    int? Stage,
    string? GrnStatus);

/// <summary>A row of a History list (Receipt History, Issue History …).</summary>
/// <param name="DisplayStatus">The status the screen shows: a receipt signed off by Inventory is Approved, a posted issue is Issued.</param>
/// <param name="Stage">Receipts: workflow steps done (1 received, 2 verified, 3 approved; 0 not posted).</param>
public sealed record StockDocumentListRow(
    string Id,
    string DocumentNumber,
    DateTime DocumentDate,
    string? Type,
    string? ReferenceNo,
    string? Supplier,
    string? Warehouse,
    string? ToWarehouse,
    string? IssueTo,
    string? RequestedBy,
    int TotalItems,
    double TotalQuantity,
    double TotalValue,
    string Status,
    string? CreatedBy,
    DateTime? CreatedAt,
    string DisplayStatus,
    int? Stage);

/// <summary>Return issued material. Give the issue's line, or the item (the first line that can still take the quantity).</summary>
/// <param name="Condition">Good – Restock, Damaged, Expired or Unused – Sealed; Good and Unused go back into stock.</param>
public sealed record CreateStockReturnRequest(string? ItemId, string? ItemCode, double? Quantity, string? Condition, string? Reason, int? LineNo = null, DateTime? Date = null);

public sealed record StockReturnResponse(string Id, string ReturnNumber, DateTime ReturnDate, string IssueId, string IssueNumber, int LineNo, string ItemId, string ItemCode,
    string? ItemName, double Quantity, string? Uom, string Condition, string Reason, bool Restocked, IReadOnlyList<string> TransactionNumbers, string? CreatedBy,
    DateTime? CreatedAt)
{
    public static StockReturnResponse From(StockReturn r) => new(r.Id, r.ReturnNumber, r.ReturnDate, r.IssueId, r.IssueNumber, r.LineNo, r.ItemId, r.ItemCode, r.ItemName,
        r.Quantity, r.Uom, r.Condition, r.Reason, r.Restocked, r.TransactionNumbers, r.CreatedBy, r.CreatedAt);
}

/// <summary>A row of the GRN (Inbound) tab. Id is the receipt's.</summary>
public sealed record GrnRow(string Id, string GrnNumber, DateTime Date, string ReceiptNumber, string? ReferenceNo, string? Supplier, string? Warehouse, int Items, double Value,
    string Status);

public sealed record GrnList(IReadOnlyDictionary<string, int> ByStatus, IReadOnlyList<GrnRow> Items, long Total, int Page, int PageSize);

/// <summary>An open order a receipt can be made against (PO Reference).</summary>
public sealed record OpenPurchaseOrder(string Number, string? Supplier, DateTime? Date, IReadOnlyList<OpenPurchaseOrderLine> Lines);

public sealed record OpenPurchaseOrderLine(string ItemId, string ItemCode, string? ItemName, string? Uom, double Ordered, double Received, double UnitCost);

public sealed record StockDocumentListSummary(int Total, Dictionary<string, int> ByStatus, double PostedValue, int ThisMonth);

public sealed record StockDocumentFormOptions(
    string Kind,
    string? NextNumber,
    IReadOnlyList<string> Types,
    IReadOnlyList<string> ReasonCategories,
    IReadOnlyList<string> IssueToTypes,
    IReadOnlyList<string> Departments,
    IReadOnlyList<string> Suppliers,
    IReadOnlyList<Option> Warehouses,
    IReadOnlyList<Option> Stores,
    IReadOnlyList<Option> Bins,
    IReadOnlyList<string> Statuses,
    IReadOnlyList<string> WorkflowSteps,
    string Currency,
    IReadOnlyList<Option> Projects,
    IReadOnlyList<Option> WorkOrders,
    IReadOnlyList<Option> People);

/// <summary>An item for the Add Items picker, with its stock where the form takes stock from.</summary>
public sealed record StockPickerItem(string ItemId, string ItemCode, string ItemName, string? Specification, string? Category, string Uom, double UnitCost,
    double OnHand, double Reserved, double Available, bool BatchTracked, string Icon, double OnOrder = 0);

/// <summary>The Stock Availability panel.</summary>
public sealed record StockAvailabilityResponse(string ItemId, string ItemCode, string ItemName, string Uom, double OnHand, double Reserved, double Available,
    double RequestedQty, double BalanceQty, string Status, double OnOrder = 0);

/// <summary>One day of the reservation Availability Calendar.</summary>
public sealed record CalendarDay(DateOnly Date, string Weekday, double Reserved, double Available, string Status);

public sealed record AvailabilityCalendar(string ItemId, string ItemCode, string Month, double OnHand, IReadOnlyList<CalendarDay> Days);
