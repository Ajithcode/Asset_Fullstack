using A360.MovementCustody.Domain.Entities;

namespace A360.MovementCustody.Api.Contracts;

/// <summary>Tabs of the Custody Management screen.</summary>
public static class CustodyBoardTabs
{
    public const string Register = "register";
    public const string PendingHandover = "pending-handover";
    public const string Transfers = "transfers";
    public const string Overdue = "overdue";
    public const string History = "history";

    public static readonly string[] All = [Register, PendingHandover, Transfers, Overdue, History];

    public static string? Normalize(string? tab) =>
        string.IsNullOrWhiteSpace(tab)
            ? Register
            : All.FirstOrDefault(value => string.Equals(value, tab.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>Custody Status shown on the board (and accepted by its Custody Status filter).</summary>
public static class CustodyBoardStatus
{
    public const string InCustody = "In Custody";
    // Checked out, but the custodian has not yet acknowledged receiving the asset.
    public const string PendingHandover = "Pending Handover";
    public const string Overdue = "Overdue";
    public const string Returned = CustodyStatus.Returned;
    public const string HandedOver = CustodyStatus.HandedOver;
    public const string Released = CustodyStatus.Released;

    public static readonly string[] All = [InCustody, PendingHandover, Overdue, Returned, HandedOver, Released];
}

/// <summary>Query of the board list and export. Every filter is optional; a value starting with "All" counts as no filter.</summary>
/// <param name="Custodian">Custodian id or name.</param>
/// <param name="Date">Only custody that was open on this day.</param>
public sealed record CustodyBoardQuery(
    string? Tab,
    string? Category,
    string? AssetType,
    string? Custodian,
    string? Status,
    string? Location,
    DateTime? Date,
    string? Search,
    string? ClientId);

/// <summary>The six cards at the top of the screen.</summary>
/// <param name="CustodyExceptions">Open custody overdue by more than 7 days, or not acknowledged within 48 hours.</param>
/// <param name="CustodyCompliancePercent">Share of open custody that is acknowledged and not overdue; 100 when nothing is open.</param>
public sealed record CustodyBoardSummaryResponse(
    int AssetsUnderCustody,
    int ActiveCustodians,
    int CustodyTransfersThisMonth,
    int OverdueReturns,
    int CustodyExceptions,
    decimal CustodyCompliancePercent);

public sealed record CustodyBoardCustodianOption(string Key, string Name, string? CustodianType);

public sealed record CustodyBoardFiltersResponse(
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> AssetTypes,
    IReadOnlyList<CustodyBoardCustodianOption> Custodians,
    IReadOnlyList<string> Statuses,
    IReadOnlyList<string> Locations,
    IReadOnlyList<string> Tabs);

public sealed record CustodyBoardTabCounts(
    int Register,
    int PendingHandover,
    int Transfers,
    int Overdue,
    int History);

/// <summary>One table row.</summary>
/// <param name="CustodyId">The custody record id; use it for view, edit, acknowledge, transfer, return and delete.</param>
/// <param name="AssetId">The asset's id as stored on the custody record.</param>
/// <param name="AssetCode">The code shown in the Asset ID column.</param>
/// <param name="TransferredFrom">On a record opened by a transfer: the previous custodian's name.</param>
public sealed record CustodyBoardRow(
    string CustodyId,
    string CustodyNumber,
    string AssetId,
    string AssetCode,
    string? AssetTag,
    string? AssetName,
    string? Category,
    string? AssetType,
    string? Model,
    Custodian Custodian,
    string? CustodyType,
    DateTime CustodyFrom,
    DateTime? ExpectedUntil,
    DateTime? ReturnedAt,
    string? Location,
    string Status,
    bool Acknowledged,
    string? TransferredFrom,
    string? PreviousCustodyId,
    string? NextCustodyId);

public sealed record CustodyBoardPageResponse(
    string Tab,
    IReadOnlyList<CustodyBoardRow> Rows,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages,
    CustodyBoardTabCounts TabCounts);
