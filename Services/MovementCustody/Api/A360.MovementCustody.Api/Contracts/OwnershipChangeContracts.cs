using A360.MovementCustody.Domain.Entities;

namespace A360.MovementCustody.Api.Contracts;

/// <summary>
/// The Change Ownership form. Creates one request per asset, each waiting for approval.
/// Give a new owner, a new ownership type, or both.
/// </summary>
/// <param name="ToOwner">The new owning department or party, e.g. "Operations Dept.".</param>
/// <param name="ToOwnershipType">One of OwnershipTypes.All, e.g. "Leased".</param>
/// <param name="EffectiveDate">Today when empty.</param>
public sealed record CreateOwnershipChangeRequest(
    List<OwnershipAssetRequest>? Assets,
    string? ToOwner,
    string? ToOwnerId,
    string? ToOwnershipType,
    DateTime? EffectiveDate,
    string? Reason);

/// <summary>Body for approve, reject and cancel. Remarks are required to reject.</summary>
public sealed record OwnershipChangeDecisionRequest(string? Remarks);

public sealed record OwnershipChangeResponse(
    string Id,
    string RequestNumber,
    string AssetId,
    string? AssetTag,
    string? AssetName,
    string? FromOwner,
    string? FromOwnershipType,
    string? ToOwner,
    string? ToOwnerId,
    string? ToOwnershipType,
    DateTime EffectiveDate,
    string? Reason,
    string? Status,
    string? RequestedBy,
    string? DecidedBy,
    DateTime? DecidedAt,
    string? DecisionRemarks,
    DateTime? CreatedAt,
    string? ClientId,
    string? TenantId)
{
    public static OwnershipChangeResponse FromEntity(OwnershipChangeRequest request) => new(
        request.Id,
        request.RequestNumber,
        request.AssetId,
        request.AssetTag,
        request.AssetName,
        request.FromOwner,
        request.FromOwnershipType,
        request.ToOwner,
        request.ToOwnerId,
        request.ToOwnershipType,
        request.EffectiveDate,
        request.Reason,
        request.Status,
        request.RequestedBy,
        request.DecidedBy,
        request.DecidedAt,
        request.DecisionRemarks,
        request.CreatedAt,
        request.ClientId,
        request.TenantId);
}

public sealed record OwnershipChangeOptionsResponse(
    IReadOnlyList<string> OwnershipTypes,
    IReadOnlyList<string> Statuses,
    int ReasonMaxLength);
