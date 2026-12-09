using A360.MovementCustody.Domain.Entities;

namespace A360.MovementCustody.Api.Contracts;

/// <summary>The tabs under the cards: Requests, My Requests, Awaiting My Approval.</summary>
public static class MovementBoardViews
{
    public const string Requests = "requests";
    public const string MyRequests = "my-requests";
    public const string AwaitingMyApproval = "awaiting-my-approval";

    public static readonly string[] All = [Requests, MyRequests, AwaitingMyApproval];

    public static string? Normalize(string? view) =>
        string.IsNullOrWhiteSpace(view)
            ? Requests
            : All.FirstOrDefault(value => string.Equals(value, view.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// The steps across the top: 1. Movement Request, 2. Approval, 3. Dispatch / Transit, 4. Receipt / History.
/// Each shows the requests at that step.
/// </summary>
public static class MovementBoardStages
{
    public const string Request = "request";
    public const string Approval = "approval";
    public const string Dispatch = "dispatch";
    public const string Receipt = "receipt";

    public static readonly string[] All = [Request, Approval, Dispatch, Receipt];

    public static string? Normalize(string? stage) =>
        string.IsNullOrWhiteSpace(stage)
            ? Request
            : All.FirstOrDefault(value => string.Equals(value, stage.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Stored statuses shown at each step; null means every status.</summary>
    public static string[]? Statuses(string stage) => stage switch
    {
        Approval => [AssetMovementStatus.Requested, AssetMovementStatus.Approved, AssetMovementStatus.Rejected],
        Dispatch => [AssetMovementStatus.Approved, AssetMovementStatus.InTransit],
        Receipt => [AssetMovementStatus.InTransit, AssetMovementStatus.Received, AssetMovementStatus.Rejected, AssetMovementStatus.Cancelled],
        _ => null
    };
}

/// <summary>Status names shown on the screen. Stored "Requested" shows as Pending Approval and "Received" as Completed.</summary>
public static class MovementBoardStatus
{
    public const string PendingApproval = "Pending Approval";
    public const string Approved = AssetMovementStatus.Approved;
    public const string InTransit = AssetMovementStatus.InTransit;
    public const string Completed = "Completed";
    public const string Rejected = AssetMovementStatus.Rejected;
    public const string Cancelled = AssetMovementStatus.Cancelled;

    public static readonly string[] All = [PendingApproval, Approved, InTransit, Completed, Rejected, Cancelled];

    public static string Of(string? stored) => stored switch
    {
        AssetMovementStatus.Requested => PendingApproval,
        AssetMovementStatus.Received => Completed,
        _ => stored ?? PendingApproval
    };
}

/// <summary>Query of the board list and export. Every filter is optional; a value starting with "All" counts as no filter.</summary>
/// <param name="View">requests (default), my-requests or awaiting-my-approval.</param>
/// <param name="Stage">request (default), approval, dispatch or receipt.</param>
/// <param name="From">Requests made on or after this day.</param>
/// <param name="To">Requests made on or before this day.</param>
public sealed record MovementBoardQuery(
    string? View,
    string? Stage,
    string? MovementType,
    string? Status,
    string? Priority,
    DateTime? From,
    DateTime? To,
    string? Search,
    string? ClientId);

/// <summary>The six cards at the top of the screen.</summary>
/// <param name="Approved">Approved and waiting to be dispatched.</param>
/// <param name="InProgress">Dispatched and in transit.</param>
/// <param name="CompletedThisMonth">Received since the 1st of this month.</param>
public sealed record MovementBoardSummaryResponse(
    int TotalRequests,
    int Approved,
    int InProgress,
    int PendingApproval,
    int Rejected,
    int CompletedThisMonth);

public sealed record MovementBoardFiltersResponse(
    IReadOnlyList<string> MovementTypes,
    IReadOnlyList<string> Statuses,
    IReadOnlyList<string> Priorities,
    IReadOnlyList<string> Views,
    IReadOnlyList<string> Stages);

public sealed record MovementBoardViewCounts(int Requests, int MyRequests, int AwaitingMyApproval);

/// <summary>One table row.</summary>
/// <param name="Id">The movement id; use it for view, edit, approve, reject, dispatch, receive, cancel and delete.</param>
/// <param name="CanApprove">True when the signed-in user may approve or reject this request now.</param>
public sealed record MovementBoardRow(
    string Id,
    string RequestNumber,
    DateTime? RequestDate,
    string MovementType,
    int AssetCount,
    IReadOnlyList<string> AssetLabels,
    string? FromLocation,
    string? ToLocation,
    string? RequestedBy,
    string? Approver,
    string? Priority,
    DateTime? ScheduledDate,
    string Status,
    bool CanApprove);

public sealed record MovementBoardPageResponse(
    string View,
    string Stage,
    IReadOnlyList<MovementBoardRow> Rows,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages,
    MovementBoardViewCounts ViewCounts);
