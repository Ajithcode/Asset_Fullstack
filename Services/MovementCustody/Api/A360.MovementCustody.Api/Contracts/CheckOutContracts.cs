using A360.MovementCustody.Domain.Entities;

namespace A360.MovementCustody.Api.Contracts;

/// <summary>
/// The Check-Out form: one transaction is made for each selected asset. Nothing is saved if any asset cannot be
/// checked out.
/// </summary>
/// <param name="AssetIds">Asset _id or registration id (AR000001) of each selected asset.</param>
/// <param name="CheckedOutAt">Defaults to now.</param>
public sealed record CheckOutAssetsRequest(
    List<string>? AssetIds,
    Custodian? CheckedOutTo,
    DateTime? ExpectedReturnAt,
    CheckOutLocation? Location,
    string? Purpose,
    string? Remarks,
    DateTime? CheckedOutAt,
    string? ConditionOut);

/// <summary>Editable fields of an open transaction. The expected return moves only through Extend.</summary>
public sealed record UpdateCheckOutRequest(string? Purpose, CheckOutLocation? Location, string? Remarks);

public sealed record ExtendCheckOutRequest(DateTime? NewExpectedReturnAt, string? Reason);

/// <summary>Check-In of one transaction (POST /api/check-outs/{id}/check-in).</summary>
/// <param name="ReturnedBy">Who brought the asset back, when not the person it was checked out to.</param>
/// <param name="MeterReadings">Meters read at return (running hours, odometer); sent to Maintenance.</param>
public sealed record CheckInRequest(
    DateTime? CheckedInAt,
    string? ReturnedBy,
    string? ConditionIn,
    CheckOutLocation? ReturnLocation,
    string? Remarks,
    List<MeterReadingInput>? MeterReadings = null);

/// <summary>A meter read at check-in.</summary>
/// <param name="AssetId">Which asset, when several are checked in together (_id, registration id or tag).</param>
public sealed record MeterReadingInput(string? AssetId, string? Meter, double? Value, string? Unit)
{
    public bool IsFor(AssetCheckOut transaction) =>
        AssetId is null
        || new[] { transaction.AssetId, transaction.AssetCode, transaction.AssetTag }
            .Any(key => key is not null && string.Equals(key, AssetId.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>The Check-In form: checks in the open transaction of each selected asset.</summary>
public sealed record CheckInAssetsRequest(
    List<string>? AssetIds,
    DateTime? CheckedInAt,
    string? ReturnedBy,
    string? ConditionIn,
    CheckOutLocation? ReturnLocation,
    string? Remarks,
    List<MeterReadingInput>? MeterReadings = null);

/// <param name="Status">Checked-Out, Overdue or Checked-In.</param>
public sealed record CheckOutResponse(
    string Id,
    string TransactionNumber,
    string AssetId,
    string? AssetCode,
    string? AssetTag,
    string? AssetName,
    Custodian CheckedOutTo,
    string Purpose,
    CheckOutLocation? CheckOutLocation,
    string? Remarks,
    string Status,
    bool IsOverdue,
    string? CheckedOutBy,
    DateTime CheckedOutAt,
    string? ConditionOut,
    DateTime ExpectedReturnAt,
    IReadOnlyList<CustodyExtension> Extensions,
    string? ReturnedBy,
    string? CheckedInBy,
    DateTime? CheckedInAt,
    string? ConditionIn,
    CheckOutLocation? ReturnLocation,
    string? CheckInRemarks,
    bool? ReturnedOnTime,
    string? CustodyRecordId,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? ReservationId = null,
    string? ReservationNumber = null)
{
    public static bool Overdue(AssetCheckOut transaction, DateTime now) =>
        transaction.Status == CheckOutStatus.CheckedOut && transaction.ExpectedReturnAt < now;

    public static string StatusOf(AssetCheckOut transaction, DateTime now) =>
        Overdue(transaction, now) ? CheckOutStatus.Overdue : transaction.Status ?? CheckOutStatus.CheckedOut;

    public static CheckOutResponse FromEntity(AssetCheckOut transaction)
    {
        var now = DateTime.UtcNow;
        return new CheckOutResponse(
            transaction.Id,
            transaction.TransactionNumber,
            transaction.AssetId,
            transaction.AssetCode,
            transaction.AssetTag,
            transaction.AssetName,
            transaction.CheckedOutTo,
            transaction.Purpose,
            transaction.CheckOutLocation,
            transaction.Remarks,
            StatusOf(transaction, now),
            Overdue(transaction, now),
            transaction.CheckedOutBy,
            transaction.CheckedOutAt,
            transaction.ConditionOut,
            transaction.ExpectedReturnAt,
            transaction.Extensions,
            transaction.ReturnedBy,
            transaction.CheckedInBy,
            transaction.CheckedInAt,
            transaction.ConditionIn,
            transaction.ReturnLocation,
            transaction.CheckInRemarks,
            transaction.CheckedInAt is { } checkedIn ? checkedIn <= transaction.ExpectedReturnAt : null,
            transaction.CustodyRecordId,
            transaction.CreatedBy,
            transaction.CreatedAt,
            transaction.UpdatedBy,
            transaction.UpdatedAt,
            transaction.ClientId,
            transaction.TenantId,
            transaction.ReservationId,
            transaction.ReservationNumber);
    }
}

public sealed record CheckOutOptionsResponse(
    IReadOnlyList<string> Statuses,
    IReadOnlyList<string> Conditions,
    IReadOnlyList<string> Tabs);

/// <summary>Tabs of the Check-Out / Check-In screen.</summary>
public static class CheckOutBoardTabs
{
    public const string Active = "active";
    public const string All = "all";
    public const string Overdue = "overdue";
    public const string DueToday = "due-today";
    public const string History = "history";

    public static readonly string[] Values = [Active, All, Overdue, DueToday, History];

    public static string? Normalize(string? tab) =>
        string.IsNullOrWhiteSpace(tab)
            ? Active
            : Values.FirstOrDefault(value => string.Equals(value, tab.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>Query of the board list and export. Every filter is optional; a value starting with "All" counts as no filter.</summary>
/// <param name="Custodian">Custodian id or name.</param>
/// <param name="Date">Only transactions that were open on this day.</param>
/// <param name="UtcOffsetMinutes">The user's offset from UTC (e.g. 240 for Dubai), so "today" is the user's day. Default 0.</param>
public sealed record CheckOutBoardQuery(
    string? Tab,
    string? Category,
    string? AssetType,
    string? Custodian,
    string? Status,
    DateTime? Date,
    string? Search,
    string? ClientId,
    int? UtcOffsetMinutes);

/// <summary>The six cards at the top of the screen.</summary>
/// <param name="OnTimeReturnRatePercent">Checked-in transactions returned by their (extended) expected return, out of all checked in; 100 when none.</param>
public sealed record CheckOutBoardSummaryResponse(
    int TotalTransactions,
    int CheckedOutActive,
    int CheckedIn,
    int DueToday,
    int Overdue,
    decimal OnTimeReturnRatePercent);

public sealed record CheckOutBoardFiltersResponse(
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> AssetTypes,
    IReadOnlyList<CustodyBoardCustodianOption> Custodians,
    IReadOnlyList<string> Statuses,
    IReadOnlyList<string> Tabs);

public sealed record CheckOutBoardTabCounts(int Active, int All, int Overdue, int DueToday, int History);

/// <summary>One table row.</summary>
/// <param name="TransactionId">Use it for view, edit, extend, check-in and delete.</param>
/// <param name="AssetCode">The code shown in the Asset ID column.</param>
public sealed record CheckOutBoardRow(
    string TransactionId,
    string TransactionNumber,
    string AssetId,
    string AssetCode,
    string? AssetName,
    string? Model,
    string? Category,
    string? AssetType,
    Custodian CheckedOutTo,
    string Purpose,
    string? CheckOutLocation,
    DateTime CheckedOutAt,
    DateTime ExpectedReturnAt,
    DateTime? CheckedInAt,
    string Status,
    bool IsDueToday,
    int ExtensionCount);

public sealed record CheckOutBoardPageResponse(
    string Tab,
    IReadOnlyList<CheckOutBoardRow> Rows,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages,
    CheckOutBoardTabCounts TabCounts);

/// <summary>The Asset Details panel. CurrentLocation and CurrentOwner are as registered in the Asset service.</summary>
public sealed record CheckOutAssetInfo(
    string AssetId,
    string AssetCode,
    string? AssetTag,
    string? AssetName,
    string? Category,
    string? AssetType,
    string? Model,
    string? SerialNumber,
    string? ImageUrl,
    string? CurrentLocation,
    string? CurrentOwner,
    string? Condition,
    DateTime? WarrantyExpiry);

/// <summary>
/// The Asset Details and Transaction History panels. For a transaction, or for an asset picked in the form:
/// then Transaction is the asset's open check-out, or null when it has none.
/// </summary>
/// <param name="AssetStatus">Available, Checked-Out, Overdue, or In Custody (held through Custody Management).</param>
public sealed record CheckOutDetailsResponse(
    CheckOutResponse? Transaction,
    string AssetStatus,
    CheckOutAssetInfo Asset,
    IReadOnlyList<CustodyTimelineEntry> Timeline,
    IReadOnlyList<CustodyActionInfo> Actions);

/// <summary>An entry of the Select Asset(s) list.</summary>
/// <param name="Available">For mode check-out: free to check out. For mode check-in: has an open check-out.</param>
public sealed record CheckOutAssetOption(
    string AssetId,
    string AssetCode,
    string? AssetName,
    string? Model,
    string? Category,
    bool Available,
    string? UnavailableReason,
    string? OpenTransactionId,
    string? OpenTransactionNumber);
