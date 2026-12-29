using PrioritySeverityEntity = A360.MasterDataManagement.Domain.Entities.PrioritySeverity;

namespace A360.MasterDataManagement.Api.Contracts;

public static class PrioritySeverityTypes
{
    public const string Priority = "Priority";
    public const string Severity = "Severity";

    public static readonly string[] All = [Priority, Severity];

    /// <summary>Returns the matching value in its standard spelling, or null when it is not one of <see cref="All"/>.</summary>
    public static string? Normalize(string? value)
    {
        return All.FirstOrDefault(x => x.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Code prefix for new levels: PR-001 for priorities, SV-001 for severities.</summary>
    public static string FirstCode(string type) => type == Severity ? "SV-001" : "PR-001";
}

/// <summary>ResponseTime is text such as "4 hours" or "1 day". On update, Rules left out (null) are kept.</summary>
public sealed record CreatePrioritySeverityRequest(
    string? Name,
    string? Code,
    string? Type,
    string? Color,
    string? ResponseTime,
    string? Description,
    string? Status,
    PrioritySeverityRulesDto? Rules,
    string? CreatedBy,
    string? ClientId,
    string? TenantId) : PrioritySeverityScreenFields
{
    protected override string? ResponseTimeText => ResponseTime;

    public PrioritySeverityEntity ToEntity()
    {
        var prioritySeverity = new PrioritySeverityEntity
        {
            Name = Name!.Trim(),
            Code = Code!.Trim(),
            Type = PrioritySeverityTypes.Normalize(Type)!,
            Color = AssetMasterText.TrimOrNull(Color)?.ToUpperInvariant(),
            ResponseTime = AssetMasterText.TrimOrNull(ResponseTime),
            Description = AssetMasterText.TrimOrNull(Description),
            Rules = Rules?.ToEntity(),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : PeopleContractText.ActiveInactive(Status),

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(prioritySeverity);

        return prioritySeverity;
    }
}

public sealed record UpdatePrioritySeverityRequest(
    string? Name,
    string? Code,
    string? Type,
    string? Color,
    string? ResponseTime,
    string? Description,
    string? Status,
    PrioritySeverityRulesDto? Rules,
    string? UpdatedBy) : PrioritySeverityScreenFields
{
    protected override string? ResponseTimeText => ResponseTime;

    public void ApplyTo(PrioritySeverityEntity prioritySeverity)
    {
        prioritySeverity.Name = Name!.Trim();
        prioritySeverity.Code = Code!.Trim();
        prioritySeverity.Type = PrioritySeverityTypes.Normalize(Type)!;
        prioritySeverity.Color = AssetMasterText.TrimOrNull(Color)?.ToUpperInvariant();
        prioritySeverity.ResponseTime = AssetMasterText.TrimOrNull(ResponseTime);
        prioritySeverity.Description = AssetMasterText.TrimOrNull(Description);

        if (Rules is not null)
        {
            prioritySeverity.Rules = Rules.ToEntity();
        }

        prioritySeverity.UpdatedBy = UpdatedBy;
        prioritySeverity.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            prioritySeverity.Status = PeopleContractText.ActiveInactive(Status);
        }

        Apply(prioritySeverity);
    }
}

public sealed record UpdatePrioritySeverityStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record NextPrioritySeverityCodeResponse(string Code);

public sealed record PrioritySeverityOptionsResponse(
    string[] Types,
    string[] Colors,
    string[] UsageAreas,
    string[] EscalationTargets,
    string[] Statuses);

/// <summary>ResponseTimeMinutes / ResolutionTimeMinutes are read from the text ("4 hours" = 240); null when unreadable.</summary>
public sealed record PrioritySeverityResponse(
    string Id,
    string Name,
    string Code,
    string Type,
    string? Color,
    string? ResponseTime,
    int? ResponseTimeMinutes,
    string? Description,
    PrioritySeverityRulesDto? Rules,
    int? ResolutionTimeMinutes,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted) : PrioritySeverityScreenFields
{
    public static PrioritySeverityResponse FromEntity(PrioritySeverityEntity prioritySeverity)
    {
        var response = new PrioritySeverityResponse(
            prioritySeverity.Id ?? string.Empty,
            prioritySeverity.Name ?? string.Empty,
            prioritySeverity.Code ?? string.Empty,
            prioritySeverity.Type ?? string.Empty,
            prioritySeverity.Color,
            prioritySeverity.ResponseTime,
            MaintenanceChoices.ToMinutes(prioritySeverity.ResponseTime),
            prioritySeverity.Description,
            PrioritySeverityRulesDto.FromEntity(prioritySeverity.Rules),
            MaintenanceChoices.ToMinutes(prioritySeverity.Rules?.ResolutionTime),
            prioritySeverity.CreatedBy,
            prioritySeverity.CreatedAt,
            prioritySeverity.UpdatedBy,
            prioritySeverity.UpdatedAt,
            prioritySeverity.ClientId,
            prioritySeverity.TenantId,
            prioritySeverity.Status,
            prioritySeverity.IsDeleted
        );

        response.Fill(prioritySeverity);

        return response;
    }
}
