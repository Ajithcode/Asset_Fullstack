using RegulationEntity = A360.MasterDataManagement.Domain.Entities.Regulation;

namespace A360.MasterDataManagement.Api.Contracts;

public sealed record CreateRegulationRequest(
    string? RegulationName,
    string? Code,
    string? Country,
    string? Category,
    string? IssuingAuthority,
    string? Description,
    string? Status,
    RegulationScopeDto? Scope,
    string? CreatedBy,
    string? ClientId,
    string? TenantId)
{
    public RegulationEntity ToEntity()
    {
        return new RegulationEntity
        {
            RegulationName = RegulationName!.Trim(),
            Code = Code!.Trim(),
            Country = MaintenanceChoices.MatchOrText(ComplianceChoices.Countries, Country)!,
            Category = MaintenanceChoices.MatchOrText(ComplianceChoices.RegulationCategories, Category)!,
            IssuingAuthority = string.IsNullOrWhiteSpace(IssuingAuthority) ? null : IssuingAuthority.Trim(),
            Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
            Scope = Scope?.ToEntity(),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : PeopleContractText.ActiveInactive(Status),

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };
    }
}

public sealed record UpdateRegulationRequest(
    string? RegulationName,
    string? Code,
    string? Country,
    string? Category,
    string? IssuingAuthority,
    string? Description,
    string? Status,
    RegulationScopeDto? Scope,
    string? UpdatedBy)
{
    public void ApplyTo(RegulationEntity regulation)
    {
        regulation.RegulationName = RegulationName!.Trim();
        regulation.Code = Code!.Trim();
        regulation.Country = MaintenanceChoices.MatchOrText(ComplianceChoices.Countries, Country)!;
        regulation.Category = MaintenanceChoices.MatchOrText(ComplianceChoices.RegulationCategories, Category)!;
        regulation.IssuingAuthority = string.IsNullOrWhiteSpace(IssuingAuthority) ? null : IssuingAuthority.Trim();
        regulation.Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim();

        if (Scope is not null)
        {
            regulation.Scope = Scope.ToEntity();
        }

        regulation.UpdatedBy = UpdatedBy;
        regulation.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            regulation.Status = PeopleContractText.ActiveInactive(Status);
        }
    }
}

public sealed record UpdateRegulationStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record RegulationResponse(
    string Id,
    string RegulationName,
    string Code,
    string Country,
    string Category,
    string? IssuingAuthority,
    string? Description,
    RegulationScopeDto? Scope,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted)
{
    public static RegulationResponse FromEntity(RegulationEntity regulation)
    {
        return new RegulationResponse(
            regulation.Id ?? string.Empty,
            regulation.RegulationName ?? string.Empty,
            regulation.Code ?? string.Empty,
            regulation.Country ?? string.Empty,
            regulation.Category ?? string.Empty,
            regulation.IssuingAuthority,
            regulation.Description,
            RegulationScopeDto.FromEntity(regulation.Scope),
            regulation.CreatedBy,
            regulation.CreatedAt,
            regulation.UpdatedBy,
            regulation.UpdatedAt,
            regulation.ClientId,
            regulation.TenantId,
            regulation.Status,
            regulation.IsDeleted
        );
    }
}
