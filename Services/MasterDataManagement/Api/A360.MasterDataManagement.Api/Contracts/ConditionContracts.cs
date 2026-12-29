using A360.MasterDataManagement.Domain.Entities;
using ConditionEntity = A360.MasterDataManagement.Domain.Entities.Condition;

namespace A360.MasterDataManagement.Api.Contracts;

public sealed record CreateConditionRequest(
    string? ConditionName,
    string? Code,
    string? Type,
    string? Color,
    bool? DefaultCondition,
    string? Description,
    int? HealthScore,
    string? Status,
    string? CreatedBy,
    string? ClientId,
    string? TenantId,
    string? ImageUrl = null,
    string? Icon = null,
    ConditionVisualDto? Visual = null,
    ConditionUsageRulesDto? UsageRules = null,
    ConditionSettingsDto? Settings = null) : ConditionScreenFields
{
    public ConditionEntity ToEntity()
    {
        var condition = new ConditionEntity
        {
            ConditionName = ConditionName!.Trim(),
            Code = Code!.Trim(),
            Type = string.IsNullOrWhiteSpace(Type) ? null : Type.Trim(),
            Color = string.IsNullOrWhiteSpace(Color) ? null : Color.Trim().ToUpperInvariant(),
            DefaultCondition = DefaultCondition ?? false,
            Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
            HealthScore = HealthScore,
            ImageUrl = AssetMasterText.TrimOrNull(ImageUrl),
            Icon = AssetMasterText.TrimOrNull(Icon),
            Visual = Visual?.ToEntity(),
            UsageRules = UsageRules?.ToEntity(),
            Settings = Settings?.ToEntity(),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : Status,

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(condition);

        return condition;
    }
}

public sealed record UpdateConditionRequest(
    string? ConditionName,
    string? Code,
    string? Type,
    string? Color,
    bool? DefaultCondition,
    string? Description,
    int? HealthScore,
    string? Status,
    string? UpdatedBy,
    string? ImageUrl = null,
    string? Icon = null,
    ConditionVisualDto? Visual = null,
    ConditionUsageRulesDto? UsageRules = null,
    ConditionSettingsDto? Settings = null) : ConditionScreenFields
{
    // The image, icon and tabs are replaced only when sent (null keeps what is stored; "" clears the image or icon).
    public void ApplyTo(ConditionEntity condition)
    {
        condition.ConditionName = ConditionName!.Trim();
        condition.Code = Code!.Trim();
        condition.Type = string.IsNullOrWhiteSpace(Type) ? null : Type.Trim();
        condition.Color = string.IsNullOrWhiteSpace(Color) ? null : Color.Trim().ToUpperInvariant();
        condition.DefaultCondition = DefaultCondition ?? false;
        condition.Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim();
        condition.HealthScore = HealthScore;

        if (ImageUrl is not null)
        {
            condition.ImageUrl = AssetMasterText.TrimOrNull(ImageUrl);
        }

        if (Icon is not null)
        {
            condition.Icon = AssetMasterText.TrimOrNull(Icon);
        }

        if (Visual is not null)
        {
            condition.Visual = Visual.ToEntity();
        }

        if (UsageRules is not null)
        {
            condition.UsageRules = UsageRules.ToEntity();
        }

        if (Settings is not null)
        {
            condition.Settings = Settings.ToEntity();
        }

        condition.UpdatedBy = UpdatedBy;
        condition.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            condition.Status = Status;
        }

        Apply(condition);
    }
}

public sealed record UpdateConditionStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record ConditionResponse(
    string Id,
    string ConditionName,
    string Code,
    string? Type,
    string? Color,
    bool DefaultCondition,
    string? Description,
    int? HealthScore,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted,
    string? ImageUrl,
    string? Icon,
    ConditionVisualDto? Visual,
    ConditionUsageRulesDto? UsageRules,
    ConditionSettingsDto? Settings,
    long AssetCount) : ConditionScreenFields
{
    /// <param name="assetCounts">Registered assets per condition name; null leaves AssetCount at 0.</param>
    public static ConditionResponse FromEntity(ConditionEntity condition, IReadOnlyDictionary<string, long>? assetCounts = null)
    {
        var response = new ConditionResponse(
            condition.Id ?? string.Empty,
            condition.ConditionName ?? string.Empty,
            condition.Code ?? string.Empty,
            condition.Type,
            condition.Color,
            condition.DefaultCondition,
            condition.Description,
            condition.HealthScore,
            condition.CreatedBy,
            condition.CreatedAt,
            condition.UpdatedBy,
            condition.UpdatedAt,
            condition.ClientId,
            condition.TenantId,
            condition.Status,
            condition.IsDeleted,
            condition.ImageUrl,
            condition.Icon,
            ConditionVisualDto.FromEntity(condition.Visual),
            ConditionUsageRulesDto.FromEntity(condition.UsageRules),
            ConditionSettingsDto.FromEntity(condition.Settings),
            assetCounts?.GetValueOrDefault(condition.ConditionName ?? string.Empty) ?? 0
        );

        response.Fill(condition);

        return response;
    }
}

public sealed record ConditionVisualDto(
    string? BadgeStyle,
    string? TextColor,
    string? Severity)
{
    public ConditionVisual ToEntity() => new()
    {
        BadgeStyle = AssetMasterText.TrimOrNull(BadgeStyle),
        TextColor = AssetMasterText.TrimOrNull(TextColor)?.ToUpperInvariant(),
        Severity = AssetMasterText.TrimOrNull(Severity)
    };

    public static ConditionVisualDto? FromEntity(ConditionVisual? entity) =>
        entity is null ? null : new(entity.BadgeStyle, entity.TextColor, entity.Severity);
}

public sealed record ConditionUsageRulesDto(
    List<string>? ApplicableModules,
    bool MarksAssetUnavailable,
    bool CreatesWorkOrder,
    bool RequiresRemarks,
    bool RequiresPhoto,
    bool RequiresApproval,
    int? ReviewAfterDays,
    List<string>? NotifyRoles)
{
    public ConditionUsageRules ToEntity() => new()
    {
        ApplicableModules = AssetMasterText.CleanOptions(ApplicableModules),
        MarksAssetUnavailable = MarksAssetUnavailable,
        CreatesWorkOrder = CreatesWorkOrder,
        RequiresRemarks = RequiresRemarks,
        RequiresPhoto = RequiresPhoto,
        RequiresApproval = RequiresApproval,
        ReviewAfterDays = ReviewAfterDays,
        NotifyRoles = AssetMasterText.CleanOptions(NotifyRoles)
    };

    public static ConditionUsageRulesDto? FromEntity(ConditionUsageRules? entity) =>
        entity is null
            ? null
            : new(entity.ApplicableModules, entity.MarksAssetUnavailable, entity.CreatesWorkOrder, entity.RequiresRemarks,
                entity.RequiresPhoto, entity.RequiresApproval, entity.ReviewAfterDays, entity.NotifyRoles);
}

public sealed record ConditionSettingsDto(
    int? SortOrder,
    bool AllowManualSelection,
    bool ShowInMobile,
    bool ShowOnDashboard,
    bool IncludeInReports)
{
    public ConditionSettings ToEntity() => new()
    {
        SortOrder = SortOrder,
        AllowManualSelection = AllowManualSelection,
        ShowInMobile = ShowInMobile,
        ShowOnDashboard = ShowOnDashboard,
        IncludeInReports = IncludeInReports
    };

    public static ConditionSettingsDto? FromEntity(ConditionSettings? entity) =>
        entity is null ? null : new(entity.SortOrder, entity.AllowManualSelection, entity.ShowInMobile, entity.ShowOnDashboard, entity.IncludeInReports);
}

/// <summary>Duplicate: the copy's name and code; when left out they become "Copy of …" and "…-COPY" (numbered if taken). The copy is never the default.</summary>
public sealed record DuplicateConditionRequest(
    string? ConditionName,
    string? Code,
    string? CreatedBy);

/// <summary>The cards above the Condition list. InUse: conditions named by at least one registered asset.</summary>
public sealed record ConditionSummaryResponse(
    int TotalConditions,
    int Active,
    int Inactive,
    int InUse,
    int Default);
