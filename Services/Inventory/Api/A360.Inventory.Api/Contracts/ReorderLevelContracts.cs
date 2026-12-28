using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Api.Contracts;

/// <summary>
/// The Set Reorder Level form, and the Reorder Settings (item) panel. One row per item and warehouse: saving an item
/// in a warehouse it already has a level in updates that row. Bin takes a bin id or its code (A-01-01). Lead time and
/// method default from Reorder Settings.
/// </summary>
public sealed record SaveReorderLevelRequest(
    string? ItemId,
    string? WarehouseId,
    string? BinId,
    double? CurrentStock,
    double? MinimumLevel,
    double? ReorderLevel,
    double? MaximumLevel,
    double? ReorderQuantity,
    int? LeadTimeDays = null,
    string? ReorderMethod = null,
    string? Remarks = null)
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = Text.Errors();
        errors.Require(nameof(ItemId), ItemId);
        errors.Require(nameof(WarehouseId), WarehouseId);
        errors.Require(nameof(BinId), BinId);
        if (CurrentStock is null) errors[nameof(CurrentStock)] = ["Current Stock is required."];
        if (MinimumLevel is null) errors[nameof(MinimumLevel)] = ["Minimum Level is required."];
        if (ReorderLevel is null) errors[nameof(ReorderLevel)] = ["Reorder Level is required."];
        if (ReorderQuantity is null) errors[nameof(ReorderQuantity)] = ["Reorder Quantity is required."];
        else if (ReorderQuantity <= 0) errors[nameof(ReorderQuantity)] = ["Reorder Quantity must be more than zero."];
        errors.NotNegative(nameof(CurrentStock), CurrentStock);
        errors.NotNegative(nameof(MinimumLevel), MinimumLevel);
        errors.NotNegative(nameof(ReorderLevel), ReorderLevel);
        errors.NotNegative(nameof(MaximumLevel), MaximumLevel);
        if (MinimumLevel is { } min && ReorderLevel is { } point && point < min) errors[nameof(ReorderLevel)] = ["Reorder Level cannot be below the Minimum Level."];
        if (MaximumLevel is > 0 && ReorderLevel is { } reorder && MaximumLevel < reorder) errors[nameof(MaximumLevel)] = ["Maximum Level cannot be below the Reorder Level."];
        if (LeadTimeDays is < 0 or > 365) errors[nameof(LeadTimeDays)] = ["Lead Time must be between 0 and 365 days."];
        if (Text.Clean(ReorderMethod) is { } m && ReorderMethods.Of(m) is null)
        {
            errors[nameof(ReorderMethod)] = [$"Reorder Method must be one of: {string.Join(", ", ReorderMethods.All)}."];
        }

        return errors;
    }
}

/// <summary>Import: rows as JSON, or CSV text with the Export's headers (codes may stand in for ids).</summary>
public sealed record ImportReorderLevelsRequest(IReadOnlyList<ImportReorderRow>? Rows, string? Csv);

public sealed record ImportReorderRow(
    string? ItemId,
    string? ItemCode,
    string? WarehouseId,
    string? WarehouseCode,
    string? BinId,
    string? BinCode,
    double? CurrentStock,
    double? MinimumLevel,
    double? ReorderLevel,
    double? MaximumLevel,
    double? ReorderQuantity,
    int? LeadTimeDays,
    string? ReorderMethod);

public sealed record ImportRowError(int Row, string? ItemCode, string? WarehouseCode, IReadOnlyList<string> Errors);

public sealed record ImportReorderResult(int Added, int Updated, IReadOnlyList<ImportRowError> Failed);

public sealed record ReorderSettingsRequest(int? DefaultLeadTimeDays = null, string? DefaultReorderMethod = null, int? RowsPerPage = null,
    int? ConsumptionWindowDays = null, int? CoverDays = null);

public sealed record ReorderSettingsResponse(int DefaultLeadTimeDays, string DefaultReorderMethod, int RowsPerPage, int ConsumptionWindowDays, int CoverDays,
    IReadOnlyList<int> RowsPerPageOptions, IReadOnlyList<string> ReorderMethods, string? UpdatedBy, DateTime? UpdatedAt)
{
    public static readonly int[] PageSizes = [5, 10, 20, 50, 100];

    public static ReorderSettingsResponse From(ReorderSettings s) => new(s.DefaultLeadTimeDays, s.DefaultReorderMethod, s.RowsPerPage, s.ConsumptionWindowDays,
        s.CoverDays, PageSizes, Domain.Entities.ReorderMethods.All, s.UpdatedBy, s.UpdatedAt);
}

/// <param name="FromLedger">True when the stock ledger holds the item in this warehouse: Current Stock is the ledger's on-hand.</param>
/// <param name="SuggestedQty">What to order now, by the reorder method; 0 when stock is above the reorder level.</param>
/// <param name="AvgDailyUsage">Issues and consumption from the warehouse per day, over the settings' window.</param>
public sealed record ReorderLevelResponse(
    string Id,
    string ItemId,
    string ItemCode,
    string? ItemName,
    string? Specification,
    string? Category,
    string Icon,
    string? Uom,
    string WarehouseId,
    string? WarehouseCode,
    string? BinId,
    string? BinCode,
    string Location,
    double CurrentStock,
    bool FromLedger,
    double MinimumLevel,
    double ReorderLevel,
    double? MaximumLevel,
    double ReorderQuantity,
    int LeadTimeDays,
    string ReorderMethod,
    string Status,
    double SuggestedQty,
    double AvgDailyUsage,
    double? DaysOfCover,
    double UnitCost,
    string? PreferredSupplier,
    string? OpenRequestId,
    string? OpenRequestNumber,
    double OnOrder,
    string? Remarks,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt);

/// <summary>The tiles.</summary>
public sealed record ReorderSummary(int Total, int BelowMinimum, int AtReorderLevel, int Adequate, int Overstock, int Suggestions, int OnOrder,
    double SuggestedValue);

public sealed record ReorderSuggestionRow(string Id, string ItemCode, string? ItemName, string Location, double CurrentStock, double MinimumLevel,
    double ReorderLevel, double ReorderQty, string ReorderMethod, string Status, string Severity, double UnitCost, double EstimatedCost, string? Supplier,
    int LeadTimeDays, string? OpenRequestNumber);

/// <summary>Stock vs Reorder Level: bars of current stock, lines of the reorder and minimum levels.</summary>
public sealed record ReorderChartPoint(string Id, string Label, string Location, double CurrentStock, double ReorderLevel, double MinimumLevel, double? MaximumLevel,
    string Status);

public sealed record ReorderFormOptions(
    IReadOnlyList<Option> Items,
    IReadOnlyList<Option> Warehouses,
    IReadOnlyList<Option> Bins,
    IReadOnlyList<string> ReorderMethods,
    IReadOnlyList<string> Statuses,
    IReadOnlyList<string> Categories,
    int DefaultLeadTimeDays,
    string DefaultReorderMethod,
    ReorderLevelResponse? Existing,
    ReorderItemDefaults? ItemDefaults);

/// <summary>The item's own levels and stock in the picked warehouse, to prefill the form.</summary>
public sealed record ReorderItemDefaults(string ItemCode, string ItemName, string Uom, double CurrentStock, bool FromLedger, double MinimumLevel, double ReorderLevel,
    double? MaximumLevel, double ReorderQuantity, int LeadTimeDays, string? DefaultBinId);

/// <summary>Create Purchase Request: the rows to order (empty = every current suggestion), with optional quantities.</summary>
public sealed record CreatePurchaseRequest(IReadOnlyList<string>? ReorderLevelIds, Dictionary<string, double>? Quantities = null, DateTime? RequiredBy = null,
    string? Remarks = null);

public sealed record PurchaseRequestStatusRequest(string? Status, string? Remarks = null);

public sealed record PurchaseRequestResponse(string Id, string RequestNumber, string Status, DateTime? RequiredBy, string? Remarks, IReadOnlyList<PurchaseRequestLine> Lines,
    int LineCount, double TotalQuantity, double TotalCost, string? CreatedBy, DateTime? CreatedAt, string? UpdatedBy, DateTime? UpdatedAt)
{
    public static PurchaseRequestResponse From(InventoryPurchaseRequest r) => new(r.Id, r.RequestNumber, r.RequestStatus, r.RequiredBy, r.Remarks, r.Lines,
        r.Lines.Count, r.Lines.Sum(l => l.Quantity), r.TotalCost, r.CreatedBy, r.CreatedAt, r.UpdatedBy, r.UpdatedAt);
}
