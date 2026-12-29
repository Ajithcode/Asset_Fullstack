using WorkTypeEntity = A360.MasterDataManagement.Domain.Entities.WorkType;

namespace A360.MasterDataManagement.Api.Contracts;

/// <summary>EstimatedDuration is in hours (e.g. 1.5). On update, Details left out (null) is kept as it is.</summary>
public sealed record CreateWorkTypeRequest(
    string? WorkTypeName,
    string? Code,
    MasterDataReferenceDto? MaintenanceType,
    string? Description,
    double? EstimatedDuration,
    string? Status,
    WorkTypeDetailsDto? Details,
    string? CreatedBy,
    string? ClientId,
    string? TenantId) : WorkTypeScreenFields
{
    public WorkTypeEntity ToEntity()
    {
        var workType = new WorkTypeEntity
        {
            WorkTypeName = WorkTypeName!.Trim(),
            Code = Code!.Trim(),
            MaintenanceType = AssetMasterText.ReferenceOrNull(MaintenanceType),
            Description = AssetMasterText.TrimOrNull(Description),
            EstimatedDuration = EstimatedDuration,
            Details = Details?.ToEntity(),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : PeopleContractText.ActiveInactive(Status),

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(workType);

        return workType;
    }
}

public sealed record UpdateWorkTypeRequest(
    string? WorkTypeName,
    string? Code,
    MasterDataReferenceDto? MaintenanceType,
    string? Description,
    double? EstimatedDuration,
    string? Status,
    WorkTypeDetailsDto? Details,
    string? UpdatedBy) : WorkTypeScreenFields
{
    public void ApplyTo(WorkTypeEntity workType)
    {
        workType.WorkTypeName = WorkTypeName!.Trim();
        workType.Code = Code!.Trim();
        workType.MaintenanceType = AssetMasterText.ReferenceOrNull(MaintenanceType);
        workType.Description = AssetMasterText.TrimOrNull(Description);
        workType.EstimatedDuration = EstimatedDuration;

        if (Details is not null)
        {
            workType.Details = Details.ToEntity();
        }

        workType.UpdatedBy = UpdatedBy;
        workType.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            workType.Status = PeopleContractText.ActiveInactive(Status);
        }

        Apply(workType);
    }
}

public sealed record UpdateWorkTypeStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record WorkTypeResponse(
    string Id,
    string WorkTypeName,
    string Code,
    MasterDataReferenceDto? MaintenanceType,
    string? Description,
    double? EstimatedDuration,
    WorkTypeDetailsDto? Details,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted) : WorkTypeScreenFields
{
    public static WorkTypeResponse FromEntity(WorkTypeEntity workType)
    {
        var response = new WorkTypeResponse(
            workType.Id ?? string.Empty,
            workType.WorkTypeName ?? string.Empty,
            workType.Code ?? string.Empty,
            AssetMasterText.ReferenceDtoOrNull(workType.MaintenanceType),
            workType.Description,
            workType.EstimatedDuration,
            WorkTypeDetailsDto.FromEntity(workType.Details),
            workType.CreatedBy,
            workType.CreatedAt,
            workType.UpdatedBy,
            workType.UpdatedAt,
            workType.ClientId,
            workType.TenantId,
            workType.Status,
            workType.IsDeleted
        );

        response.Fill(workType);

        return response;
    }
}
