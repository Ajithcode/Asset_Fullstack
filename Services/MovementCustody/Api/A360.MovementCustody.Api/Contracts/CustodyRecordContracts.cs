using A360.MovementCustody.Domain.Entities;

namespace A360.MovementCustody.Api.Contracts;

/// <summary>Body for checking an asset out to a custodian.</summary>
public sealed record CheckOutCustodyRequest(
    string? AssetId,
    string? AssetTag,
    string? AssetName,
    Custodian? Custodian,
    string? CustodyType,
    string? Purpose,
    DateTime? CheckedOutAt,
    string? ConditionOut,
    DateTime? ExpectedReturnDate,
    string? AssetMovementId,
    string? Remarks);

/// <summary>Editable fields of an open custody record.</summary>
public sealed record UpdateCustodyRequest(
    string? CustodyType,
    string? Purpose,
    DateTime? ExpectedReturnDate,
    string? Remarks)
{
    public void ApplyTo(CustodyRecord record)
    {
        record.CustodyType = Text.Clean(CustodyType);
        record.Purpose = Text.Clean(Purpose);
        record.ExpectedReturnDate = ExpectedReturnDate;
        record.Remarks = Text.Clean(Remarks);
    }
}

public sealed record ReturnCustodyRequest(DateTime? ReturnedAt, string? ConditionIn, string? Remarks);

/// <summary>Extend Custody: moves the expected return date later; the change and its reason are kept.</summary>
public sealed record ExtendCustodyRequest(DateTime? NewExpectedReturnDate, string? Reason);

/// <summary>Release Custody: ends custody without a check-in. Reason is required.</summary>
public sealed record ReleaseCustodyRequest(DateTime? ReleasedAt, string? Reason, string? ConditionIn, string? Remarks);

/// <summary>Hands the asset straight to another custodian: closes the current record and opens a new one.</summary>
public sealed record HandoverCustodyRequest(
    Custodian? Custodian,
    string? CustodyType,
    string? Purpose,
    DateTime? HandedOverAt,
    string? Condition,
    DateTime? ExpectedReturnDate,
    string? Remarks);

public sealed record CustodyRecordResponse(
    string Id,
    string CustodyNumber,
    string AssetId,
    string? AssetTag,
    string? AssetName,
    Custodian Custodian,
    string? CustodyType,
    string? Purpose,
    string? Status,
    bool IsOverdue,
    string? CheckedOutBy,
    DateTime CheckedOutAt,
    string? ConditionOut,
    DateTime? ExpectedReturnDate,
    bool Acknowledged,
    DateTime? AcknowledgedAt,
    string? ReturnedTo,
    DateTime? ReturnedAt,
    string? ConditionIn,
    string? ReturnRemarks,
    string? PreviousCustodyId,
    string? NextCustodyId,
    string? AssetMovementId,
    string? Remarks,
    IReadOnlyList<CustodyExtension> Extensions,
    string? ReleaseReason,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId)
{
    public static bool Overdue(CustodyRecord record) =>
        record.Status == CustodyStatus.CheckedOut
        && record.ExpectedReturnDate is not null
        && record.ExpectedReturnDate < DateTime.UtcNow;

    public static CustodyRecordResponse FromEntity(CustodyRecord record) => new(
        record.Id,
        record.CustodyNumber,
        record.AssetId,
        record.AssetTag,
        record.AssetName,
        record.Custodian,
        record.CustodyType,
        record.Purpose,
        record.Status,
        Overdue(record),
        record.CheckedOutBy,
        record.CheckedOutAt,
        record.ConditionOut,
        record.ExpectedReturnDate,
        record.Acknowledged,
        record.AcknowledgedAt,
        record.ReturnedTo,
        record.ReturnedAt,
        record.ConditionIn,
        record.ReturnRemarks,
        record.PreviousCustodyId,
        record.NextCustodyId,
        record.AssetMovementId,
        record.Remarks,
        record.Extensions,
        record.ReleaseReason,
        record.CreatedBy,
        record.CreatedAt,
        record.UpdatedBy,
        record.UpdatedAt,
        record.ClientId,
        record.TenantId);
}

public sealed record CustodySummaryResponse(
    int CheckedOut,
    int Overdue,
    int DueThisWeek,
    int ReturnedThisMonth,
    int AwaitingAcknowledgement);

public sealed record CustodyOptionsResponse(
    IReadOnlyList<string> CustodianTypes,
    IReadOnlyList<string> Statuses,
    IReadOnlyList<string> CustodyTypes,
    IReadOnlyList<string> Conditions);

/// <summary>
/// The panels under the Custody Management table for one custody record: Custody Details, Custodian Information,
/// Custody Timeline and Custody Actions.
/// </summary>
/// <param name="Status">As on the board: In Custody, Pending Handover, Overdue, Returned, Handed Over or Released.</param>
public sealed record CustodyDetailsResponse(
    CustodyRecordResponse Record,
    string Status,
    CustodyAssetInfo Asset,
    Custodian Custodian,
    IReadOnlyList<CustodyTimelineEntry> Timeline,
    IReadOnlyList<CustodyActionInfo> Actions);

/// <summary>The asset as registered in the Asset service; Location is the asset's registered location.</summary>
public sealed record CustodyAssetInfo(
    string AssetId,
    string AssetCode,
    string? AssetTag,
    string? AssetName,
    string? Category,
    string? AssetType,
    string? Model,
    string? SerialNumber,
    string? ImageUrl,
    string? Location);

/// <param name="Key">assigned, transferred, accepted, extended, returned, released, handed-over or expected-return.</param>
/// <param name="State">done, or upcoming for the expected return.</param>
/// <param name="ExpectedReturnDate">On extended entries: the new expected return date.</param>
public sealed record CustodyTimelineEntry(
    string Key,
    string Title,
    string State,
    DateTime? At,
    string? Description,
    string? By,
    string? CustodyId,
    DateTime? ExpectedReturnDate = null);

/// <summary>A button of the Custody Actions panel: whether it can be used now, and why not when it cannot.</summary>
/// <param name="Key">transfer, handover, check-out, check-in, extend, release, history or report.</param>
/// <param name="Method">HTTP method of the endpoint behind the button.</param>
/// <param name="Path">Endpoint behind the button.</param>
public sealed record CustodyActionInfo(
    string Key,
    string Label,
    bool Enabled,
    string? DisabledReason,
    string Method,
    string Path);
