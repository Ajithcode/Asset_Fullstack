using A360.MovementCustody.Domain.Entities;

namespace A360.MovementCustody.Api.Contracts;

/// <summary>Tabs of the Assignment / Ownership screen.</summary>
public static class OwnershipBoardTabs
{
    public const string Assigned = "assigned";
    public const string Unassigned = "unassigned";
    public const string Ownership = "ownership";
    public const string Reassignment = "reassignment";
    public const string PendingApproval = "pending-approval";

    public static readonly string[] All = [Assigned, Unassigned, Ownership, Reassignment, PendingApproval];

    public static string? Normalize(string? tab) =>
        string.IsNullOrWhiteSpace(tab)
            ? Assigned
            : All.FirstOrDefault(value => string.Equals(value, tab.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>Row statuses shown on the board (and accepted by its Status filter).</summary>
public static class OwnershipBoardStatus
{
    public const string Assigned = "Assigned";
    public const string Unassigned = "Unassigned";
    public const string Expired = "Expired";
    public const string Reassigned = "Reassigned";
    public const string Released = "Released";
    public const string PendingApproval = OwnershipChangeStatus.PendingApproval;

    public static readonly string[] All = [Assigned, Unassigned, Expired, Reassigned, Released, PendingApproval];
}

/// <summary>Query of the board list and export. Every filter is optional; "All" counts as no filter.</summary>
public sealed record OwnershipBoardQuery(
    string? Tab,
    string? Category,
    string? AssetType,
    string? AssignmentType,
    string? OwnershipType,
    string? Status,
    string? Search,
    string? ClientId);

/// <summary>The six cards at the top of the screen.</summary>
public sealed record OwnershipBoardSummaryResponse(
    int TotalAssets,
    int Assigned,
    decimal AssignedPercent,
    int Unassigned,
    decimal UnassignedPercent,
    int ReassignmentsThisMonth,
    int OwnershipChangesThisMonth,
    int PendingApprovals);

public sealed record OwnershipBoardFiltersResponse(
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> AssetTypes,
    IReadOnlyList<string> AssignmentTypes,
    IReadOnlyList<string> OwnershipTypes,
    IReadOnlyList<string> Statuses,
    IReadOnlyList<string> Tabs);

public sealed record OwnershipBoardTabCounts(
    int Assigned,
    int Unassigned,
    int Ownership,
    int Reassignment,
    int PendingApproval);

/// <summary>One table row. On the Pending Approval tab the Pending* fields hold the requested ownership.</summary>
/// <param name="AssetId">The asset's id (AssetRegistration _id); use it for links and actions.</param>
/// <param name="AssetCode">The code shown in the Asset ID column, e.g. "AR000001" or the asset tag.</param>
public sealed record OwnershipBoardRow(
    string AssetId,
    string AssetCode,
    string? AssetTag,
    string? AssetName,
    string? Category,
    string? AssetType,
    string? Model,
    string? CurrentOwner,
    string? OwnershipType,
    OwnershipAssignee? AssignedTo,
    string? AssignmentType,
    DateTime? AssignedDate,
    DateTime? AssignedUntil,
    string? Location,
    string Status,
    string? AssignmentId,
    string? AssignmentNumber,
    string? ChangeRequestId,
    string? ChangeRequestNumber,
    string? PendingOwner,
    string? PendingOwnershipType);

public sealed record OwnershipBoardPageResponse(
    string Tab,
    IReadOnlyList<OwnershipBoardRow> Rows,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages,
    OwnershipBoardTabCounts TabCounts);
