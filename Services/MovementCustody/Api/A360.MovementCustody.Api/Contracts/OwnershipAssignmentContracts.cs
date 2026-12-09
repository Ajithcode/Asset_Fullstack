using A360.MovementCustody.Domain.Entities;

namespace A360.MovementCustody.Api.Contracts;

/// <summary>An asset picked in the Asset(s) dropdown; tag and name are copied onto the assignment.</summary>
public sealed record OwnershipAssetRequest(string? AssetId, string? AssetTag, string? AssetName);

/// <summary>
/// The Assign Asset form. Creates one assignment per asset in <paramref name="Assets"/>.
/// </summary>
/// <param name="AssignmentType">One of OwnershipAssignmentTypes.All, e.g. "User".</param>
/// <param name="AssignedTo">The pick in "Assign To (User / Department / ...)".</param>
/// <param name="EffectiveTo">Leave empty for an open-ended assignment.</param>
/// <param name="Remarks">Up to 500 characters.</param>
public sealed record CreateOwnershipAssignmentRequest(
    List<OwnershipAssetRequest>? Assets,
    string? AssignmentType,
    OwnershipAssignee? AssignedTo,
    DateTime? EffectiveFrom,
    DateTime? EffectiveTo,
    string? Remarks);

/// <summary>Editable fields of an Active assignment. To change the asset or assignee, release it and assign again.</summary>
public sealed record UpdateOwnershipAssignmentRequest(
    DateTime? EffectiveFrom,
    DateTime? EffectiveTo,
    string? Remarks)
{
    public void ApplyTo(OwnershipAssignment assignment)
    {
        assignment.EffectiveFrom = EffectiveFrom?.Date ?? assignment.EffectiveFrom;
        assignment.EffectiveTo = EffectiveTo?.Date;
        assignment.Remarks = Text.Clean(Remarks);
    }
}

/// <summary>Ends an Active assignment.</summary>
/// <param name="ReleasedAt">Becomes the EffectiveTo; today when empty.</param>
public sealed record ReleaseOwnershipAssignmentRequest(DateTime? ReleasedAt, string? Remarks);

/// <summary>
/// Moves an Active assignment to someone else in one step: the current one is released on EffectiveFrom
/// and a new one starts that day, marked as a reassignment and linked to the old one.
/// </summary>
/// <param name="AssignmentType">Empty keeps the current type.</param>
/// <param name="EffectiveFrom">Today when empty; not before the current assignment started.</param>
public sealed record ReassignOwnershipRequest(
    string? AssignmentType,
    OwnershipAssignee? AssignedTo,
    DateTime? EffectiveFrom,
    DateTime? EffectiveTo,
    string? Remarks);

public sealed record OwnershipAssignmentResponse(
    string Id,
    string AssignmentNumber,
    string AssetId,
    string? AssetTag,
    string? AssetName,
    string AssignmentType,
    OwnershipAssignee AssignedTo,
    DateTime EffectiveFrom,
    DateTime? EffectiveTo,
    string? Remarks,
    string? Status,
    bool IsExpired,
    string? AssignedBy,
    string? ReleasedBy,
    DateTime? ReleasedAt,
    string? ReleaseRemarks,
    string? PreviousAssignmentId,
    bool IsReassignment,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId)
{
    public static bool Expired(OwnershipAssignment assignment) =>
        assignment.Status == OwnershipAssignmentStatus.Active
        && assignment.EffectiveTo is not null
        && assignment.EffectiveTo < DateTime.UtcNow.Date;

    public static OwnershipAssignmentResponse FromEntity(OwnershipAssignment assignment) => new(
        assignment.Id,
        assignment.AssignmentNumber,
        assignment.AssetId,
        assignment.AssetTag,
        assignment.AssetName,
        assignment.AssignmentType,
        assignment.AssignedTo,
        assignment.EffectiveFrom,
        assignment.EffectiveTo,
        assignment.Remarks,
        assignment.Status,
        Expired(assignment),
        assignment.AssignedBy,
        assignment.ReleasedBy,
        assignment.ReleasedAt,
        assignment.ReleaseRemarks,
        assignment.PreviousAssignmentId,
        assignment.IsReassignment,
        assignment.CreatedBy,
        assignment.CreatedAt,
        assignment.UpdatedBy,
        assignment.UpdatedAt,
        assignment.ClientId,
        assignment.TenantId);
}

public sealed record OwnershipAssignmentOptionsResponse(
    IReadOnlyList<string> AssignmentTypes,
    IReadOnlyList<string> Statuses,
    int RemarksMaxLength);
