using UpdateSourceEntity = A360.MasterDataManagement.Domain.Entities.UpdateSource;

namespace A360.MasterDataManagement.Api.Contracts;

// Choices of the Update Source form (Master Data > System Configuration > Update Source).
public static class UpdateSourceChoices
{
    public const string FirstCode = "SRC-001";

    public static readonly string[] Types = ["Manual", "Device", "External", "File", "API", "System"];
}

/// <summary>
/// Type is one of UpdateSourceChoices.Types (matched in any case) or typed. Status is Active or Inactive
/// (Active when left out on create; kept as it is when left out on update).
/// </summary>
public sealed record CreateUpdateSourceRequest(
    string? SourceName,
    string? Code,
    string? Type,
    string? Description,
    string? Status,
    string? CreatedBy,
    string? ClientId,
    string? TenantId)
{
    public UpdateSourceEntity ToEntity()
    {
        return new UpdateSourceEntity
        {
            SourceName = SourceName!.Trim(),
            Code = Code!.Trim(),
            Type = MaintenanceChoices.MatchOrText(UpdateSourceChoices.Types, Type)!,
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

public sealed record UpdateUpdateSourceRequest(
    string? SourceName,
    string? Code,
    string? Type,
    string? Description,
    string? Status,
    string? UpdatedBy)
{
    public void ApplyTo(UpdateSourceEntity updateSource)
    {
        updateSource.SourceName = SourceName!.Trim();
        updateSource.Code = Code!.Trim();
        updateSource.Type = MaintenanceChoices.MatchOrText(UpdateSourceChoices.Types, Type)!;
        updateSource.Description = AssetMasterText.TrimOrNull(Description);

        updateSource.UpdatedBy = UpdatedBy;
        updateSource.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            updateSource.Status = PeopleContractText.ActiveInactive(Status);
        }
    }
}

public sealed record UpdateUpdateSourceStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record NextUpdateSourceCodeResponse(string Code);

public sealed record UpdateSourceOptionsResponse(
    List<string> Types,
    string[] Statuses);

public sealed record UpdateSourceResponse(
    string Id,
    string SourceName,
    string Code,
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
    public static UpdateSourceResponse FromEntity(UpdateSourceEntity updateSource)
    {
        return new UpdateSourceResponse(
            updateSource.Id ?? string.Empty,
            updateSource.SourceName ?? string.Empty,
            updateSource.Code ?? string.Empty,
            updateSource.Type ?? string.Empty,
            updateSource.Description,
            updateSource.CreatedBy,
            updateSource.CreatedAt,
            updateSource.UpdatedBy,
            updateSource.UpdatedAt,
            updateSource.ClientId,
            updateSource.TenantId,
            updateSource.Status,
            updateSource.IsDeleted
        );
    }
}
