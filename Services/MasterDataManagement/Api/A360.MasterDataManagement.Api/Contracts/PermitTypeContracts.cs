using PermitTypeEntity = A360.MasterDataManagement.Domain.Entities.PermitType;

namespace A360.MasterDataManagement.Api.Contracts;

public sealed record CreatePermitTypeRequest(
    string? PermitTypeName,
    string? Code,
    string? Category,
    int? ValidTillDays,
    string? Description,
    string? Status,
    PermitTypeWorkflowDto? Workflow,
    string? CreatedBy,
    string? ClientId,
    string? TenantId) : PermitTypeScreenFields
{
    public PermitTypeEntity ToEntity()
    {
        var permitType = new PermitTypeEntity
        {
            PermitTypeName = PermitTypeName!.Trim(),
            Code = Code!.Trim(),
            Category = MaintenanceChoices.MatchOrText(ComplianceChoices.PermitCategories, Category)!,
            ValidTillDays = ValidTillDays ?? ComplianceChoices.DefaultPermitValidDays,
            Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
            Workflow = Workflow?.ToEntity(),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : PeopleContractText.ActiveInactive(Status),

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(permitType);

        return permitType;
    }
}

public sealed record UpdatePermitTypeRequest(
    string? PermitTypeName,
    string? Code,
    string? Category,
    int? ValidTillDays,
    string? Description,
    string? Status,
    PermitTypeWorkflowDto? Workflow,
    string? UpdatedBy) : PermitTypeScreenFields
{
    public void ApplyTo(PermitTypeEntity permitType)
    {
        permitType.PermitTypeName = PermitTypeName!.Trim();
        permitType.Code = Code!.Trim();
        permitType.Category = MaintenanceChoices.MatchOrText(ComplianceChoices.PermitCategories, Category)!;
        permitType.ValidTillDays = ValidTillDays;
        permitType.Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim();

        if (Workflow is not null)
        {
            permitType.Workflow = Workflow.ToEntity();
        }

        permitType.UpdatedBy = UpdatedBy;
        permitType.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            permitType.Status = PeopleContractText.ActiveInactive(Status);
        }

        Apply(permitType);
    }
}

public sealed record UpdatePermitTypeStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record PermitTypeResponse(
    string Id,
    string PermitTypeName,
    string Code,
    string Category,
    int? ValidTillDays,
    string? Description,
    PermitTypeWorkflowDto? Workflow,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted) : PermitTypeScreenFields
{
    public static PermitTypeResponse FromEntity(PermitTypeEntity permitType)
    {
        var response = new PermitTypeResponse(
            permitType.Id ?? string.Empty,
            permitType.PermitTypeName ?? string.Empty,
            permitType.Code ?? string.Empty,
            permitType.Category ?? string.Empty,
            permitType.ValidTillDays,
            permitType.Description,
            PermitTypeWorkflowDto.FromEntity(permitType.Workflow),
            permitType.CreatedBy,
            permitType.CreatedAt,
            permitType.UpdatedBy,
            permitType.UpdatedAt,
            permitType.ClientId,
            permitType.TenantId,
            permitType.Status,
            permitType.IsDeleted
        );

        response.Fill(permitType);

        return response;
    }
}
