using FailureCodeEntity = A360.MasterDataManagement.Domain.Entities.FailureCode;

namespace A360.MasterDataManagement.Api.Contracts;

public static class FailureCodeSeverities
{
    public static readonly string[] All = ["Critical", "High", "Medium", "Low"];

    /// <summary>Returns the matching value in its standard spelling, or null when it is not one of <see cref="All"/>.</summary>
    public static string? Normalize(string? value)
    {
        return All.FirstOrDefault(x => x.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Category is one of MaintenanceChoices.FailureCategories or typed. On update, Classification left out (null) is kept.</summary>
public sealed record CreateFailureCodeRequest(
    string? FailureCodeName,
    string? Code,
    string? Category,
    string? Severity,
    string? Description,
    string? Status,
    FailureCodeClassificationDto? Classification,
    string? CreatedBy,
    string? ClientId,
    string? TenantId) : FailureCodeScreenFields
{
    public FailureCodeEntity ToEntity()
    {
        var failureCode = new FailureCodeEntity
        {
            FailureCodeName = FailureCodeName!.Trim(),
            Code = Code!.Trim(),
            Category = MaintenanceChoices.MatchOrText(MaintenanceChoices.FailureCategories, Category)!,
            Severity = FailureCodeSeverities.Normalize(Severity)!,
            Description = AssetMasterText.TrimOrNull(Description),
            Classification = Classification?.ToEntity(),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : PeopleContractText.ActiveInactive(Status),

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(failureCode);

        return failureCode;
    }
}

public sealed record UpdateFailureCodeRequest(
    string? FailureCodeName,
    string? Code,
    string? Category,
    string? Severity,
    string? Description,
    string? Status,
    FailureCodeClassificationDto? Classification,
    string? UpdatedBy) : FailureCodeScreenFields
{
    public void ApplyTo(FailureCodeEntity failureCode)
    {
        failureCode.FailureCodeName = FailureCodeName!.Trim();
        failureCode.Code = Code!.Trim();
        failureCode.Category = MaintenanceChoices.MatchOrText(MaintenanceChoices.FailureCategories, Category)!;
        failureCode.Severity = FailureCodeSeverities.Normalize(Severity)!;
        failureCode.Description = AssetMasterText.TrimOrNull(Description);

        if (Classification is not null)
        {
            failureCode.Classification = Classification.ToEntity();
        }

        failureCode.UpdatedBy = UpdatedBy;
        failureCode.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            failureCode.Status = PeopleContractText.ActiveInactive(Status);
        }

        Apply(failureCode);
    }
}

public sealed record UpdateFailureCodeStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record NextFailureCodeResponse(string Code);

/// <summary>CategoriesInUse feeds the list's Category filter.</summary>
public sealed record FailureCodeOptionsResponse(
    string[] Categories,
    string[] Severities,
    string[] DetectionMethods,
    string[] Statuses,
    IReadOnlyCollection<string> CategoriesInUse);

public sealed record FailureCodeResponse(
    string Id,
    string FailureCodeName,
    string Code,
    string Category,
    string Severity,
    string? Description,
    FailureCodeClassificationDto? Classification,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted) : FailureCodeScreenFields
{
    public static FailureCodeResponse FromEntity(FailureCodeEntity failureCode)
    {
        var response = new FailureCodeResponse(
            failureCode.Id ?? string.Empty,
            failureCode.FailureCodeName ?? string.Empty,
            failureCode.Code ?? string.Empty,
            failureCode.Category ?? string.Empty,
            failureCode.Severity ?? string.Empty,
            failureCode.Description,
            FailureCodeClassificationDto.FromEntity(failureCode.Classification),
            failureCode.CreatedBy,
            failureCode.CreatedAt,
            failureCode.UpdatedBy,
            failureCode.UpdatedAt,
            failureCode.ClientId,
            failureCode.TenantId,
            failureCode.Status,
            failureCode.IsDeleted
        );

        response.Fill(failureCode);

        return response;
    }
}
