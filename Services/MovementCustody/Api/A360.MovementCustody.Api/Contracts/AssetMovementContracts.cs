using A360.MovementCustody.Domain.Entities;

namespace A360.MovementCustody.Api.Contracts;

/// <summary>
/// The Create Movement Request form (all four steps), for creating a movement, saving or editing a draft,
/// and editing a request while it is still waiting for approval.
/// </summary>
/// <param name="Title">Request Title, e.g. "Transfer CNC machines to Line-02".</param>
/// <param name="BusinessUnit">Picked from Master Data business units.</param>
/// <param name="RequestedByName">"Requested By"; the signed-in user's name when empty.</param>
/// <param name="Reason">Reason / Justification, up to 500 characters.</param>
/// <param name="RequiredBy">Required By: when the assets are needed at the destination.</param>
/// <param name="Approvers">Approval levels in order; empty uses the configured levels (MovementApproval:Levels).</param>
public sealed record AssetMovementRequest(
    string? MovementType,
    List<MovementAsset>? Assets,
    MovementLocation? FromLocation,
    MovementLocation? ToLocation,
    string? Reason,
    string? Priority,
    DateTime? ScheduledDate,
    string? Remarks,
    List<MovementAttachment>? Attachments,
    string? Title = null,
    MovementBusinessUnit? BusinessUnit = null,
    string? RequestedByName = null,
    DateTime? RequiredBy = null,
    List<MovementApproverRequest>? Approvers = null)
{
    public const int ReasonMaxLength = 500;
    public const int TitleMaxLength = 150;

    /// <summary>Copies the form onto the movement. Null-safe so a partly filled draft can be saved.</summary>
    public void ApplyTo(AssetMovement movement)
    {
        movement.MovementType = Text.Clean(MovementType) ?? string.Empty;
        movement.Assets = (Assets ?? [])
            .Where(asset => !string.IsNullOrWhiteSpace(asset?.AssetId))
            .GroupBy(asset => asset.AssetId.Trim(), StringComparer.Ordinal)
            .Select(group =>
            {
                var asset = group.First();
                asset.AssetId = group.Key;
                return asset;
            })
            .ToList();
        movement.FromLocation = WithPath(FromLocation ?? new MovementLocation());
        movement.ToLocation = WithPath(ToLocation ?? new MovementLocation());
        movement.Reason = Text.Clean(Reason);
        movement.Priority = Text.Clean(Priority) ?? "Normal";
        movement.ScheduledDate = ScheduledDate;
        movement.Remarks = Text.Clean(Remarks);
        movement.Attachments = Attachments ?? [];
        movement.Title = Text.Clean(Title);
        movement.BusinessUnit = BusinessUnit is null || string.IsNullOrWhiteSpace(BusinessUnit.Name)
            ? null
            : new MovementBusinessUnit { Id = Text.Clean(BusinessUnit.Id), Code = Text.Clean(BusinessUnit.Code), Name = BusinessUnit.Name.Trim() };
        movement.RequestedByName = Text.Clean(RequestedByName) ?? movement.RequestedByName;
        movement.RequiredBy = RequiredBy?.Date;
    }

    /// <summary>"Plant A › Store": site, building, floor, zone and room names; the address when none is given.</summary>
    private static MovementLocation WithPath(MovementLocation location)
    {
        var levels = new[] { location.SiteName, location.BuildingName, location.FloorName, location.ZoneName, location.RoomName }
            .Where(level => !string.IsNullOrWhiteSpace(level))
            .Select(level => level!.Trim())
            .ToList();

        location.LocationPath = levels.Count > 0
            ? string.Join(" › ", levels)
            : Text.Clean(location.Address);

        return location;
    }
}

/// <summary>One approval level of a request: a role, optionally tied to one user.</summary>
/// <param name="UserName">When given, only this user (sign-in user name) may approve the level.</param>
public sealed record MovementApproverRequest(string? Role, string? UserName, string? Name);

public sealed record ApproveMovementRequest(string? Remarks);

public sealed record RejectMovementRequest(string? Reason);

public sealed record DispatchMovementRequest(string? Carrier, string? TrackingReference, DateTime? DispatchedAt, string? Remarks);

public sealed record ReceiveMovementRequest(string? ReceivedCondition, DateTime? ReceivedAt, string? Remarks);

public sealed record CancelMovementRequest(string? Reason);

/// <summary>The Bulk Request button: several movement requests saved together; nothing is saved if any one is invalid.</summary>
public sealed record BulkAssetMovementRequest(List<AssetMovementRequest>? Requests);

public sealed record AssetMovementResponse(
    string Id,
    string MovementNumber,
    string MovementType,
    IReadOnlyList<MovementAsset> Assets,
    MovementLocation FromLocation,
    MovementLocation ToLocation,
    string? Reason,
    string? Priority,
    string? Status,
    string? RequestedBy,
    DateTime? RequestedAt,
    string? RequestedByName,
    string? Title,
    MovementBusinessUnit? BusinessUnit,
    DateTime? RequiredBy,
    IReadOnlyList<MovementApprovalStep> ApprovalSteps,
    DateTime? ScheduledDate,
    string? ApprovedBy,
    DateTime? ApprovedAt,
    string? RejectionReason,
    string? DispatchedBy,
    DateTime? DispatchedAt,
    string? Carrier,
    string? TrackingReference,
    string? ReceivedBy,
    DateTime? ReceivedAt,
    string? ReceivedCondition,
    string? CancellationReason,
    string? Remarks,
    IReadOnlyList<MovementAttachment> Attachments,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId)
{
    public static AssetMovementResponse FromEntity(AssetMovement movement) => new(
        movement.Id,
        movement.MovementNumber,
        movement.MovementType,
        movement.Assets,
        movement.FromLocation,
        movement.ToLocation,
        movement.Reason,
        movement.Priority,
        movement.Status,
        movement.RequestedBy,
        movement.RequestedAt,
        movement.RequestedByName,
        movement.Title,
        movement.BusinessUnit,
        movement.RequiredBy,
        movement.ApprovalSteps,
        movement.ScheduledDate,
        movement.ApprovedBy,
        movement.ApprovedAt,
        movement.RejectionReason,
        movement.DispatchedBy,
        movement.DispatchedAt,
        movement.Carrier,
        movement.TrackingReference,
        movement.ReceivedBy,
        movement.ReceivedAt,
        movement.ReceivedCondition,
        movement.CancellationReason,
        movement.Remarks,
        movement.Attachments,
        movement.CreatedBy,
        movement.CreatedAt,
        movement.UpdatedBy,
        movement.UpdatedAt,
        movement.ClientId,
        movement.TenantId);
}

public sealed record AssetMovementSummaryResponse(
    int Total,
    int Requested,
    int Approved,
    int InTransit,
    int Received,
    int Rejected,
    int Cancelled);

/// <summary>The Workflow &amp; Approvals panel: Submitted, each approval level, Completed.</summary>
/// <param name="MovementNumber">Null on the template shown before a draft exists.</param>
public sealed record MovementWorkflowResponse(
    string? MovementId,
    string? MovementNumber,
    string? Status,
    IReadOnlyList<MovementWorkflowStage> Stages);

/// <param name="Key">"submitted", "approval-1", "approval-2", ..., "completed".</param>
/// <param name="State">"done", "current", "upcoming", "rejected" or "skipped".</param>
/// <param name="Role">The approver role, e.g. "Operations Head"; null for Submitted and Completed.</param>
/// <param name="Badge">Short status shown beside the stage, e.g. "Approved", "Pending", "Not Required".</param>
public sealed record MovementWorkflowStage(
    string Key,
    string Label,
    string State,
    string? Role,
    string? AssigneeName,
    string? ActedBy,
    DateTime? At,
    string? Remarks,
    string? Badge = null);

/// <summary>An asset in the Select Assets step.</summary>
/// <param name="AssetId">The AssetRegistration id: send it back in Assets[].AssetId.</param>
/// <param name="OpenMovementNumber">Set when the asset is already in another open movement and cannot be picked.</param>
public sealed record MovementAssetOption(
    string AssetId,
    string AssetCode,
    string? AssetTag,
    string? AssetName,
    string? Category,
    string? AssetType,
    string? Model,
    string? Location,
    string? OpenMovementNumber);

public sealed record MovementAssetOptionsPage(
    IReadOnlyList<MovementAssetOption> Assets,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages);

public sealed record AssetMovementOptionsResponse(
    IReadOnlyList<string> MovementTypes,
    IReadOnlyList<string> Statuses,
    IReadOnlyList<string> Priorities);

internal static class Text
{
    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
