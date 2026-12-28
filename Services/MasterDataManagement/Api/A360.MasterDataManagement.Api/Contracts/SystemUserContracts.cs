using A360.MasterDataManagement.Domain.ValueObjects;
using SystemUserEntity = A360.MasterDataManagement.Domain.Entities.SystemUser;

namespace A360.MasterDataManagement.Api.Contracts;

/// <summary>
/// Department and PrimaryRole are picked by id. AdditionalRoles are more roles picked by id; the primary role and
/// repeats are dropped from it. On update, AdditionalRoles left out (null) keeps the saved list. Status is Active or
/// Inactive (Active when left out on create; kept as it is when left out on update).
/// </summary>
public sealed record CreateSystemUserRequest(
    string? FullName,
    string? Username,
    string? Email,
    MasterDataReferenceDto? Department,
    MasterDataReferenceDto? PrimaryRole,
    List<MasterDataReferenceDto>? AdditionalRoles,
    string? Phone,
    string? PhotoUrl,
    string? Status,
    string? CreatedBy,
    string? ClientId,
    string? TenantId) : SystemUserScreenFields
{
    protected override MasterDataReferenceDto? PickedDepartment => Department;

    protected override MasterDataReferenceDto? PickedPrimaryRole => PrimaryRole;

    protected override List<MasterDataReferenceDto>? PickedAdditionalRoles => AdditionalRoles;

    public SystemUserEntity ToEntity()
    {
        var systemUser = new SystemUserEntity
        {
            FullName = FullName!.Trim(),
            Username = Username!.Trim(),
            Email = Email!.Trim(),
            Department = Department?.ToReference(),
            PrimaryRole = PrimaryRole?.ToReference(),
            AdditionalRoles = SystemUserRoles.Additional(AdditionalRoles, PrimaryRole?.Id),
            Phone = AssetMasterText.TrimOrNull(Phone),
            PhotoUrl = AssetMasterText.TrimOrNull(PhotoUrl),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : PeopleContractText.ActiveInactive(Status),

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(systemUser);

        return systemUser;
    }
}

public sealed record UpdateSystemUserRequest(
    string? FullName,
    string? Username,
    string? Email,
    MasterDataReferenceDto? Department,
    MasterDataReferenceDto? PrimaryRole,
    List<MasterDataReferenceDto>? AdditionalRoles,
    string? Phone,
    string? PhotoUrl,
    string? Status,
    string? UpdatedBy) : SystemUserScreenFields
{
    protected override MasterDataReferenceDto? PickedDepartment => Department;

    protected override MasterDataReferenceDto? PickedPrimaryRole => PrimaryRole;

    protected override List<MasterDataReferenceDto>? PickedAdditionalRoles => AdditionalRoles;

    public void ApplyTo(SystemUserEntity user)
    {
        user.FullName = FullName!.Trim();
        user.Username = Username!.Trim();
        user.Email = Email!.Trim();
        user.Department = Department?.ToReference();
        user.PrimaryRole = PrimaryRole?.ToReference();
        user.AdditionalRoles = SystemUserRoles.Additional(
            AdditionalRoles ?? user.AdditionalRoles.Select(MasterDataReferenceDto.FromReference).ToList(), PrimaryRole?.Id);
        user.Phone = AssetMasterText.TrimOrNull(Phone);
        user.PhotoUrl = AssetMasterText.TrimOrNull(PhotoUrl);

        user.UpdatedBy = UpdatedBy;
        user.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            user.Status = PeopleContractText.ActiveInactive(Status);
        }

        Apply(user);
    }
}

public sealed record UpdateSystemUserStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record SystemUserResponse(
    string Id,
    string FullName,
    string Username,
    string Email,
    MasterDataReferenceDto? Department,
    MasterDataReferenceDto? PrimaryRole,
    List<MasterDataReferenceDto> AdditionalRoles,
    string? Phone,
    string? PhotoUrl,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted) : SystemUserScreenFields
{
    /// <summary>Set by the sign-in flow; read-only here.</summary>
    public DateTime? LastLoginAt { get; init; }

    public static SystemUserResponse FromEntity(SystemUserEntity user)
    {
        var response = new SystemUserResponse(
            user.Id ?? string.Empty,
            user.FullName ?? string.Empty,
            user.Username ?? string.Empty,
            user.Email ?? string.Empty,
            user.Department is null
                ? null
                : MasterDataReferenceDto.FromReference(user.Department),
            user.PrimaryRole is null
                ? null
                : MasterDataReferenceDto.FromReference(user.PrimaryRole),
            (user.AdditionalRoles ?? []).Select(MasterDataReferenceDto.FromReference).ToList(),
            user.Phone,
            user.PhotoUrl,
            user.CreatedBy,
            user.CreatedAt,
            user.UpdatedBy,
            user.UpdatedAt,
            user.ClientId,
            user.TenantId,
            user.Status,
            user.IsDeleted
        );

        response.Fill(user);

        return response with { LastLoginAt = user.LastLoginAt };
    }
}

public static class SystemUserRoles
{
    /// <summary>The additional roles as references, without the primary role, repeats or empty entries.</summary>
    public static List<MasterDataReference> Additional(IEnumerable<MasterDataReferenceDto>? roles, string? primaryRoleId)
    {
        return PeopleContractText.References(roles)
            .Where(role => role.Id is null || role.Id != primaryRoleId?.Trim())
            .ToList();
    }
}
