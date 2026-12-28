using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Api.Contracts;

/// <summary>The Record Expiry form. Bin takes a bin id or its code (A-01-01) within the warehouse.</summary>
public sealed record SaveExpiryRequest(
    string? ItemId,
    string? BatchNo,
    DateTime? ExpiryDate,
    double? AvailableQty,
    string? WarehouseId,
    string? BinId,
    string? Remarks = null)
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = Text.Errors();
        errors.Require(nameof(ItemId), ItemId);
        errors.Require(nameof(BatchNo), BatchNo, 60);
        if (ExpiryDate is null) errors[nameof(ExpiryDate)] = ["Expiry Date is required."];
        if (AvailableQty is null) errors[nameof(AvailableQty)] = ["Available Qty is required."];
        else errors.NotNegative(nameof(AvailableQty), AvailableQty);
        errors.Require(nameof(WarehouseId), WarehouseId);
        errors.Require(nameof(BinId), BinId);
        if (Text.Clean(Remarks) is { Length: > 500 }) errors[nameof(Remarks)] = ["Remarks must be at most 500 characters."];
        return errors;
    }
}

/// <summary>
/// What to do with an expiring lot. Action: Dispose (scraps the quantity), Return (to the supplier), Extend (needs
/// NewExpiryDate, e.g. after re-testing), Quarantine, or Reopen. Quantity defaults to everything available.
/// </summary>
public sealed record ExpiryActionRequest(string? Action, double? Quantity = null, DateTime? NewExpiryDate = null, string? Remarks = null);

/// <summary>Set Alerts / Settings; anything left out keeps its value.</summary>
public sealed record ExpirySettingsRequest(
    int? CriticalDays = null,
    int? WarningDays = null,
    int? NoticeDays = null,
    bool? AlertsEnabled = null,
    IReadOnlyList<int>? AlertDays = null,
    IReadOnlyList<string>? Channels = null,
    IReadOnlyList<string>? NotifyRoles = null,
    IReadOnlyList<string>? NotifyUsers = null,
    bool? DailyDigest = null,
    bool? AutoQuarantineExpired = null,
    bool? Fefo = null,
    int? RowsPerPage = null,
    bool? HideClosed = null);

public sealed record ExpirySettingsResponse(int CriticalDays, int WarningDays, int NoticeDays, bool AlertsEnabled, IReadOnlyList<int> AlertDays,
    IReadOnlyList<string> Channels, IReadOnlyList<string> NotifyRoles, IReadOnlyList<string> NotifyUsers, bool DailyDigest, bool AutoQuarantineExpired, bool Fefo,
    string? UpdatedBy, DateTime? UpdatedAt, int RowsPerPage, bool HideClosed)
{
    public static ExpirySettingsResponse From(ExpirySettings s) => new(s.CriticalDays, s.WarningDays, s.NoticeDays, s.AlertsEnabled, s.AlertDays, s.Channels,
        s.NotifyRoles, s.NotifyUsers, s.DailyDigest, s.AutoQuarantineExpired, s.Fefo, s.UpdatedBy, s.UpdatedAt, s.RowsPerPage, s.HideClosed);
}

/// <param name="ExpiryState">Expired, Critical, Expiring Soon, Upcoming or Valid, by the Settings' day windows.</param>
/// <param name="FromLedger">True when the stock ledger holds this batch at this bin: the quantity is the ledger's.</param>
public sealed record ExpiryItemResponse(
    string Id,
    string ItemId,
    string ItemCode,
    string? ItemName,
    string? Specification,
    string? Category,
    string Icon,
    string? Uom,
    string? BatchId,
    string BatchNo,
    DateTime ExpiryDate,
    int DaysToExpiry,
    string ExpiryState,
    double AvailableQty,
    double UnitCost,
    double Value,
    bool FromLedger,
    string WarehouseId,
    string? WarehouseCode,
    string BinId,
    string? BinCode,
    string Location,
    string Disposition,
    string? Supplier,
    string? Remarks,
    IReadOnlyList<ExpiryEvent> History,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt);

/// <summary>The tiles: Total Expiry Items, Expired Items, Expiring in 30 Days (WarningDays), and the rest.</summary>
public sealed record ExpirySummary(int TotalItems, int Expired, int ExpiringSoon, int Critical, int Upcoming, int Valid, int Quarantined, int Disposed,
    double ExpiredValue, double ValueAtRisk, int WarningDays);

/// <summary>One alert: an open lot that has crossed one of the alert days.</summary>
public sealed record ExpiryAlert(string Id, string ItemCode, string? ItemName, string BatchNo, string Location, DateTime ExpiryDate, int DaysToExpiry, string Severity,
    int AlertDay, double AvailableQty, string Message);

public sealed record ExpiryFormOptions(
    string BatchNoPlaceholder,
    IReadOnlyList<Option> Items,
    IReadOnlyList<Option> Batches,
    IReadOnlyList<Option> Warehouses,
    IReadOnlyList<Option> Bins,
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> ExpiryStates,
    IReadOnlyList<string> Dispositions,
    IReadOnlyList<string> Actions,
    IReadOnlyList<string> AlertChannels);

/// <summary>Result of /sync: lots in the ledger with a batch expiry date that got an expiry record.</summary>
public sealed record ExpirySyncResult(int Added, int Updated, int Skipped);
