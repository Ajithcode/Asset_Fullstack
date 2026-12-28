using ChartTypeEntity = A360.MasterDataManagement.Domain.Entities.ChartType;

namespace A360.MasterDataManagement.Api.Contracts;

// Choices of the Chart Type form (Master Data > System Configuration > Chart Type).
public static class ChartTypeChoices
{
    public const string FirstCode = "CHT-001";

    public static readonly string[] Categories = ["Comparison", "Trend", "Distribution", "Relationship", "KPI", "Tabular"];

    // Built-in previews, in the order the form shows them.
    public static readonly string[] PreviewIcons = ["column", "bar", "line", "pie", "doughnut", "area", "gauge", "table"];
}

/// <summary>
/// Category is one of ChartTypeChoices.Categories (matched in any case) or typed. IconUrl is an uploaded PNG / JPG;
/// PreviewIcon is one of ChartTypeChoices.PreviewIcons and is shown when there is no IconUrl. Status is Active or
/// Inactive (Active when left out on create; kept as it is when left out on update).
/// </summary>
public sealed record CreateChartTypeRequest(
    string? ChartTypeName,
    string? Code,
    string? Category,
    string? Description,
    string? IconUrl,
    string? PreviewIcon,
    string? Status,
    string? CreatedBy,
    string? ClientId,
    string? TenantId) : ChartTypeScreenFields
{
    public ChartTypeEntity ToEntity()
    {
        var chartType = new ChartTypeEntity
        {
            ChartTypeName = ChartTypeName!.Trim(),
            Code = Code!.Trim(),
            Category = MaintenanceChoices.MatchOrText(ChartTypeChoices.Categories, Category)!,
            Description = AssetMasterText.TrimOrNull(Description),
            IconUrl = AssetMasterText.TrimOrNull(IconUrl),
            PreviewIcon = PeopleOptions.Match(ChartTypeChoices.PreviewIcons, PreviewIcon),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : PeopleContractText.ActiveInactive(Status),

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(chartType);

        return chartType;
    }
}

public sealed record UpdateChartTypeRequest(
    string? ChartTypeName,
    string? Code,
    string? Category,
    string? Description,
    string? IconUrl,
    string? PreviewIcon,
    string? Status,
    string? UpdatedBy) : ChartTypeScreenFields
{
    public void ApplyTo(ChartTypeEntity chartType)
    {
        chartType.ChartTypeName = ChartTypeName!.Trim();
        chartType.Code = Code!.Trim();
        chartType.Category = MaintenanceChoices.MatchOrText(ChartTypeChoices.Categories, Category)!;
        chartType.Description = AssetMasterText.TrimOrNull(Description);
        chartType.IconUrl = AssetMasterText.TrimOrNull(IconUrl);
        chartType.PreviewIcon = PeopleOptions.Match(ChartTypeChoices.PreviewIcons, PreviewIcon);

        chartType.UpdatedBy = UpdatedBy;
        chartType.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            chartType.Status = PeopleContractText.ActiveInactive(Status);
        }

        Apply(chartType);
    }
}

public sealed record UpdateChartTypeStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record NextChartTypeCodeResponse(string Code);

public sealed record ChartTypeOptionsResponse(
    List<string> Categories,
    string[] PreviewIcons,
    string[] Statuses);

public sealed record ChartTypeResponse(
    string Id,
    string ChartTypeName,
    string Code,
    string Category,
    string? Description,
    string? IconUrl,
    string? PreviewIcon,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted) : ChartTypeScreenFields
{
    public static ChartTypeResponse FromEntity(ChartTypeEntity chartType)
    {
        var response = new ChartTypeResponse(
            chartType.Id ?? string.Empty,
            chartType.ChartTypeName ?? string.Empty,
            chartType.Code ?? string.Empty,
            chartType.Category ?? string.Empty,
            chartType.Description,
            chartType.IconUrl,
            chartType.PreviewIcon,
            chartType.CreatedBy,
            chartType.CreatedAt,
            chartType.UpdatedBy,
            chartType.UpdatedAt,
            chartType.ClientId,
            chartType.TenantId,
            chartType.Status,
            chartType.IsDeleted
        );

        response.Fill(chartType);

        return response;
    }
}
