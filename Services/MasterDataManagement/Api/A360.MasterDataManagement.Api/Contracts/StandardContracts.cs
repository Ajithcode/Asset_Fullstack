using StandardEntity = A360.MasterDataManagement.Domain.Entities.Standard;

namespace A360.MasterDataManagement.Api.Contracts;

public sealed record CreateStandardRequest(
    string? StandardName,
    string? Code,
    string? Organization,
    string? Category,
    string? Version,
    string? Description,
    string? Status,
    StandardDetailsDto? Details,
    string? CreatedBy,
    string? ClientId,
    string? TenantId) : StandardScreenFields
{
    public StandardEntity ToEntity()
    {
        var standard = new StandardEntity
        {
            StandardName = StandardName!.Trim(),
            Code = Code!.Trim(),
            Organization = MaintenanceChoices.MatchOrText(ComplianceChoices.StandardOrganizations, Organization)!,
            Category = MaintenanceChoices.MatchOrText(ComplianceChoices.StandardCategories, Category)!,
            Version = string.IsNullOrWhiteSpace(Version) ? null : Version.Trim(),
            Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
            Details = Details?.ToEntity(),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : PeopleContractText.ActiveInactive(Status),

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(standard);

        return standard;
    }
}

public sealed record UpdateStandardRequest(
    string? StandardName,
    string? Code,
    string? Organization,
    string? Category,
    string? Version,
    string? Description,
    string? Status,
    StandardDetailsDto? Details,
    string? UpdatedBy) : StandardScreenFields
{
    public void ApplyTo(StandardEntity standard)
    {
        standard.StandardName = StandardName!.Trim();
        standard.Code = Code!.Trim();
        standard.Organization = MaintenanceChoices.MatchOrText(ComplianceChoices.StandardOrganizations, Organization)!;
        standard.Category = MaintenanceChoices.MatchOrText(ComplianceChoices.StandardCategories, Category)!;
        standard.Version = string.IsNullOrWhiteSpace(Version) ? null : Version.Trim();
        standard.Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim();

        if (Details is not null)
        {
            standard.Details = Details.ToEntity();
        }

        standard.UpdatedBy = UpdatedBy;
        standard.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            standard.Status = PeopleContractText.ActiveInactive(Status);
        }

        Apply(standard);
    }
}

public sealed record UpdateStandardStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record StandardResponse(
    string Id,
    string StandardName,
    string Code,
    string Organization,
    string Category,
    string? Version,
    string? Description,
    StandardDetailsDto? Details,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted) : StandardScreenFields
{
    public static StandardResponse FromEntity(StandardEntity standard)
    {
        var response = new StandardResponse(
            standard.Id ?? string.Empty,
            standard.StandardName ?? string.Empty,
            standard.Code ?? string.Empty,
            standard.Organization ?? string.Empty,
            standard.Category ?? string.Empty,
            standard.Version,
            standard.Description,
            StandardDetailsDto.FromEntity(standard.Details),
            standard.CreatedBy,
            standard.CreatedAt,
            standard.UpdatedBy,
            standard.UpdatedAt,
            standard.ClientId,
            standard.TenantId,
            standard.Status,
            standard.IsDeleted
        );

        response.Fill(standard);

        return response;
    }
}
