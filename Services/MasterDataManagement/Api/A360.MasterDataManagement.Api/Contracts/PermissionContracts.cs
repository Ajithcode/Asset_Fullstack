using PermissionEntity = A360.MasterDataManagement.Domain.Entities.Permission;

namespace A360.MasterDataManagement.Api.Contracts;

// Choices of the Permission form (Master Data > Security > Permission Master).
public static class PermissionChoices
{
    public const string FirstCode = "PERM-001";

    public static readonly string[] Types = ["Read", "Create", "Update", "Delete", "Approve", "Manage", "Execute"];
}

/// <summary>
/// Module is picked by id from Module Access Master. Type is one of PermissionChoices.Types (matched in any case) or
/// typed. Status is Active or Inactive (Active when left out on create; kept as it is when left out on update).
/// </summary>
public sealed record CreatePermissionRequest(
    string? PermissionName,
    string? Code,
    MasterDataReferenceDto? Module,
    string? Type,
    string? Description,
    string? Status,
    string? CreatedBy,
    string? ClientId,
    string? TenantId)
{
    public PermissionEntity ToEntity()
    {
        return new PermissionEntity
        {
            PermissionName = PermissionName!.Trim(),
            Code = Code!.Trim(),
            Module = Module?.ToReference(),
            Type = MaintenanceChoices.MatchOrText(PermissionChoices.Types, Type)!,
            Description = AssetMasterText.TrimOrNull(Description),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : PeopleContractText.ActiveInactive(Status),

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };
    }
}

public sealed record UpdatePermissionRequest(
    string? PermissionName,
    string? Code,
    MasterDataReferenceDto? Module,
    string? Type,
    string? Description,
    string? Status,
    string? UpdatedBy)
{
    public void ApplyTo(PermissionEntity permission)
    {
        permission.PermissionName = PermissionName!.Trim();
        permission.Code = Code!.Trim();
        permission.Module = Module?.ToReference();
        permission.Type = MaintenanceChoices.MatchOrText(PermissionChoices.Types, Type)!;
        permission.Description = AssetMasterText.TrimOrNull(Description);

        permission.UpdatedBy = UpdatedBy;
        permission.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            permission.Status = PeopleContractText.ActiveInactive(Status);
        }
    }
}

public sealed record UpdatePermissionStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record NextPermissionCodeResponse(string Code);

public sealed record PermissionOptionsResponse(
    List<MasterDataReferenceDto> Modules,
    List<string> Types,
    string[] Statuses);

public sealed record PermissionResponse(
    string Id,
    string PermissionName,
    string Code,
    MasterDataReferenceDto? Module,
    string Type,
    string? Description,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted)
{
    public static PermissionResponse FromEntity(PermissionEntity permission)
    {
        return new PermissionResponse(
            permission.Id ?? string.Empty,
            permission.PermissionName ?? string.Empty,
            permission.Code ?? string.Empty,
            permission.Module is null
                ? null
                : MasterDataReferenceDto.FromReference(permission.Module),
            permission.Type ?? string.Empty,
            permission.Description,
            permission.CreatedBy,
            permission.CreatedAt,
            permission.UpdatedBy,
            permission.UpdatedAt,
            permission.ClientId,
            permission.TenantId,
            permission.Status,
            permission.IsDeleted
        );
    }
}
