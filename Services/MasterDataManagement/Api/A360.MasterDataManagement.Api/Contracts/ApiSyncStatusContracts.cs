using ApiSyncStatusEntity = A360.MasterDataManagement.Domain.Entities.ApiSyncStatus;

namespace A360.MasterDataManagement.Api.Contracts;

// Choices of the API Sync Status form (Master Data > System Configuration > API Sync Status).
public static class ApiSyncStatusChoices
{
    public const string FirstCode = "SYNC-001";

    // Colour swatches on the form: green, blue, red, orange, grey, purple, pink, light blue.
    public static readonly string[] Colors =
        ["#43A047", "#1E88E5", "#E53935", "#FB8C00", "#757575", "#8E24AA", "#D81B60", "#039BE5"];
}

/// <summary>
/// IsSuccess: records that end in this status count as synced in reports. Status is Active or Inactive
/// (Active when left out on create; kept as it is when left out on update).
/// </summary>
public sealed record CreateApiSyncStatusRequest(
    string? StatusName,
    string? Code,
    string? Description,
    string? Color,
    bool? IsSuccess,
    string? Status,
    string? CreatedBy,
    string? ClientId,
    string? TenantId)
{
    public ApiSyncStatusEntity ToEntity()
    {
        return new ApiSyncStatusEntity
        {
            StatusName = StatusName!.Trim(),
            Code = Code!.Trim(),
            Description = AssetMasterText.TrimOrNull(Description),
            Color = AssetMasterText.TrimOrNull(Color)?.ToUpperInvariant(),
            IsSuccess = IsSuccess ?? false,

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : PeopleContractText.ActiveInactive(Status),

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };
    }
}

public sealed record UpdateApiSyncStatusRequest(
    string? StatusName,
    string? Code,
    string? Description,
    string? Color,
    bool? IsSuccess,
    string? Status,
    string? UpdatedBy)
{
    public void ApplyTo(ApiSyncStatusEntity apiSyncStatus)
    {
        apiSyncStatus.StatusName = StatusName!.Trim();
        apiSyncStatus.Code = Code!.Trim();
        apiSyncStatus.Description = AssetMasterText.TrimOrNull(Description);
        apiSyncStatus.Color = AssetMasterText.TrimOrNull(Color)?.ToUpperInvariant();

        if (IsSuccess is not null)
        {
            apiSyncStatus.IsSuccess = IsSuccess.Value;
        }

        apiSyncStatus.UpdatedBy = UpdatedBy;
        apiSyncStatus.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            apiSyncStatus.Status = PeopleContractText.ActiveInactive(Status);
        }
    }
}

public sealed record UpdateApiSyncStatusStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record NextApiSyncStatusCodeResponse(string Code);

public sealed record ApiSyncStatusOptionsResponse(
    string[] Colors,
    string[] Statuses);

public sealed record ApiSyncStatusResponse(
    string Id,
    string StatusName,
    string Code,
    string? Description,
    string? Color,
    bool IsSuccess,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted)
{
    public static ApiSyncStatusResponse FromEntity(ApiSyncStatusEntity apiSyncStatus)
    {
        return new ApiSyncStatusResponse(
            apiSyncStatus.Id ?? string.Empty,
            apiSyncStatus.StatusName ?? string.Empty,
            apiSyncStatus.Code ?? string.Empty,
            apiSyncStatus.Description,
            apiSyncStatus.Color,
            apiSyncStatus.IsSuccess,
            apiSyncStatus.CreatedBy,
            apiSyncStatus.CreatedAt,
            apiSyncStatus.UpdatedBy,
            apiSyncStatus.UpdatedAt,
            apiSyncStatus.ClientId,
            apiSyncStatus.TenantId,
            apiSyncStatus.Status,
            apiSyncStatus.IsDeleted
        );
    }
}
