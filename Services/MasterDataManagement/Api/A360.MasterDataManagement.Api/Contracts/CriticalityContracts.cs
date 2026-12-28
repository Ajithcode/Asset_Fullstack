using A360.MasterDataManagement.Domain.Entities;
using CriticalityEntity = A360.MasterDataManagement.Domain.Entities.Criticality;

namespace A360.MasterDataManagement.Api.Contracts;

public sealed record CreateCriticalityRequest(
    string? CriticalityName,
    string? Code,
    string? RiskLevel,
    string? MaintenancePriority,
    string? Color,
    bool? DefaultCriticality,
    string? Description,
    string? Status,
    string? CreatedBy,
    string? ClientId,
    string? TenantId,
    string? ImageUrl = null,
    string? Icon = null,
    CriticalityRiskImpactDto? RiskImpact = null,
    CriticalityMaintenanceDto? Maintenance = null,
    CriticalitySettingsDto? Settings = null,
    int? MinScore = null,
    int? MaxScore = null,
    int? DisplayOrder = null) : CriticalityScreenFields
{
    public CriticalityEntity ToEntity()
    {
        var criticality = new CriticalityEntity
        {
            CriticalityName = CriticalityName!.Trim(),
            Code = Code!.Trim(),
            RiskLevel = string.IsNullOrWhiteSpace(RiskLevel) ? null : RiskLevel.Trim(),
            MaintenancePriority = string.IsNullOrWhiteSpace(MaintenancePriority) ? null : MaintenancePriority.Trim(),
            Color = string.IsNullOrWhiteSpace(Color) ? null : Color.Trim().ToUpperInvariant(),
            DefaultCriticality = DefaultCriticality ?? false,
            Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
            ImageUrl = AssetMasterText.TrimOrNull(ImageUrl),
            Icon = AssetMasterText.TrimOrNull(Icon),
            RiskImpact = RiskImpact?.ToEntity(),
            Maintenance = Maintenance?.ToEntity(),
            Settings = Settings?.ToEntity(),
            MinScore = MinScore,
            MaxScore = MaxScore,
            DisplayOrder = DisplayOrder,

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : Status,

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(criticality);

        return criticality;
    }
}

public sealed record UpdateCriticalityRequest(
    string? CriticalityName,
    string? Code,
    string? RiskLevel,
    string? MaintenancePriority,
    string? Color,
    bool? DefaultCriticality,
    string? Description,
    string? Status,
    string? UpdatedBy,
    string? ImageUrl = null,
    string? Icon = null,
    CriticalityRiskImpactDto? RiskImpact = null,
    CriticalityMaintenanceDto? Maintenance = null,
    CriticalitySettingsDto? Settings = null,
    int? MinScore = null,
    int? MaxScore = null,
    int? DisplayOrder = null) : CriticalityScreenFields
{
    // The image, icon and tabs are replaced only when sent (null keeps what is stored; "" clears the image or icon).
    public void ApplyTo(CriticalityEntity criticality)
    {
        criticality.CriticalityName = CriticalityName!.Trim();
        criticality.Code = Code!.Trim();
        criticality.RiskLevel = string.IsNullOrWhiteSpace(RiskLevel) ? null : RiskLevel.Trim();
        criticality.MaintenancePriority = string.IsNullOrWhiteSpace(MaintenancePriority) ? null : MaintenancePriority.Trim();
        criticality.Color = string.IsNullOrWhiteSpace(Color) ? null : Color.Trim().ToUpperInvariant();
        criticality.DefaultCriticality = DefaultCriticality ?? false;
        criticality.Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim();

        if (ImageUrl is not null)
        {
            criticality.ImageUrl = AssetMasterText.TrimOrNull(ImageUrl);
        }

        if (Icon is not null)
        {
            criticality.Icon = AssetMasterText.TrimOrNull(Icon);
        }

        if (RiskImpact is not null)
        {
            criticality.RiskImpact = RiskImpact.ToEntity();
        }

        if (Maintenance is not null)
        {
            criticality.Maintenance = Maintenance.ToEntity();
        }

        if (Settings is not null)
        {
            criticality.Settings = Settings.ToEntity();
        }
        // Omitted score range / order keep the stored values (older clients do not send them)
        criticality.MinScore = MinScore ?? criticality.MinScore;
        criticality.MaxScore = MaxScore ?? criticality.MaxScore;
        criticality.DisplayOrder = DisplayOrder ?? criticality.DisplayOrder;

        criticality.UpdatedBy = UpdatedBy;
        criticality.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            criticality.Status = Status;
        }

        Apply(criticality);
    }
}

public sealed record UpdateCriticalityStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record CriticalityResponse(
    string Id,
    string CriticalityName,
    string Code,
    string? RiskLevel,
    string? MaintenancePriority,
    string? Color,
    bool DefaultCriticality,
    string? Description,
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
    CriticalityRiskImpactDto? RiskImpact,
    CriticalityMaintenanceDto? Maintenance,
    CriticalitySettingsDto? Settings,
    long AssetCount,
    int? MinScore = null,
    int? MaxScore = null,
    int? DisplayOrder = null) : CriticalityScreenFields
{
    /// <param name="assetCounts">Registered assets per criticality name; null leaves AssetCount at 0.</param>
    public static CriticalityResponse FromEntity(CriticalityEntity criticality, IReadOnlyDictionary<string, long>? assetCounts = null)
    {
        var response = new CriticalityResponse(
            criticality.Id ?? string.Empty,
            criticality.CriticalityName ?? string.Empty,
            criticality.Code ?? string.Empty,
            criticality.RiskLevel,
            criticality.MaintenancePriority,
            criticality.Color,
            criticality.DefaultCriticality,
            criticality.Description,
            criticality.CreatedBy,
            criticality.CreatedAt,
            criticality.UpdatedBy,
            criticality.UpdatedAt,
            criticality.ClientId,
            criticality.TenantId,
            criticality.Status,
            criticality.IsDeleted,
            criticality.ImageUrl,
            criticality.Icon,
            CriticalityRiskImpactDto.FromEntity(criticality.RiskImpact),
            CriticalityMaintenanceDto.FromEntity(criticality.Maintenance),
            CriticalitySettingsDto.FromEntity(criticality.Settings),
            assetCounts?.GetValueOrDefault(criticality.CriticalityName ?? string.Empty) ?? 0,
            criticality.MinScore,
            criticality.MaxScore,
            criticality.DisplayOrder
        );

        response.Fill(criticality);

        return response;
    }
}

public sealed record CriticalityRiskImpactDto(
    string? Likelihood,
    string? Consequence,
    decimal? MinScore,
    decimal? MaxScore,
    string? SafetyImpact,
    string? OperationalImpact,
    string? FinancialImpact,
    string? RegulatoryImpact,
    string? EnvironmentalImpact,
    string? ReputationImpact)
{
    public CriticalityRiskImpact ToEntity() => new()
    {
        Likelihood = CriticalityRatings.Normalize(Likelihood),
        Consequence = CriticalityRatings.Normalize(Consequence),
        MinScore = MinScore,
        MaxScore = MaxScore,
        SafetyImpact = AssetMasterText.TrimOrNull(SafetyImpact),
        OperationalImpact = AssetMasterText.TrimOrNull(OperationalImpact),
        FinancialImpact = AssetMasterText.TrimOrNull(FinancialImpact),
        RegulatoryImpact = AssetMasterText.TrimOrNull(RegulatoryImpact),
        EnvironmentalImpact = AssetMasterText.TrimOrNull(EnvironmentalImpact),
        ReputationImpact = AssetMasterText.TrimOrNull(ReputationImpact)
    };

    public static CriticalityRiskImpactDto? FromEntity(CriticalityRiskImpact? entity) =>
        entity is null
            ? null
            : new(entity.Likelihood, entity.Consequence, entity.MinScore, entity.MaxScore, entity.SafetyImpact, entity.OperationalImpact,
                entity.FinancialImpact, entity.RegulatoryImpact, entity.EnvironmentalImpact, entity.ReputationImpact);
}

public sealed record CriticalityMaintenanceDto(
    string? MaintenanceStrategy,
    string? PmFrequency,
    string? InspectionFrequency,
    int? ResponseTimeHours,
    int? ResolutionTimeHours,
    int? MaxDowntimeHours,
    string? SparePartsStrategy,
    int? ReassessmentMonths)
{
    public CriticalityMaintenance ToEntity() => new()
    {
        MaintenanceStrategy = AssetMasterText.TrimOrNull(MaintenanceStrategy),
        PmFrequency = AssetMasterText.TrimOrNull(PmFrequency),
        InspectionFrequency = AssetMasterText.TrimOrNull(InspectionFrequency),
        ResponseTimeHours = ResponseTimeHours,
        ResolutionTimeHours = ResolutionTimeHours,
        MaxDowntimeHours = MaxDowntimeHours,
        SparePartsStrategy = AssetMasterText.TrimOrNull(SparePartsStrategy),
        ReassessmentMonths = ReassessmentMonths
    };

    public static CriticalityMaintenanceDto? FromEntity(CriticalityMaintenance? entity) =>
        entity is null
            ? null
            : new(entity.MaintenanceStrategy, entity.PmFrequency, entity.InspectionFrequency, entity.ResponseTimeHours,
                entity.ResolutionTimeHours, entity.MaxDowntimeHours, entity.SparePartsStrategy, entity.ReassessmentMonths);
}

public sealed record CriticalitySettingsDto(
    int? SortOrder,
    bool RequiresApproval,
    bool NotifyOnFailure,
    bool ShowInMobile,
    bool IncludeInReports)
{
    public CriticalitySettings ToEntity() => new()
    {
        SortOrder = SortOrder,
        RequiresApproval = RequiresApproval,
        NotifyOnFailure = NotifyOnFailure,
        ShowInMobile = ShowInMobile,
        IncludeInReports = IncludeInReports
    };

    public static CriticalitySettingsDto? FromEntity(CriticalitySettings? entity) =>
        entity is null ? null : new(entity.SortOrder, entity.RequiresApproval, entity.NotifyOnFailure, entity.ShowInMobile, entity.IncludeInReports);
}

/// <summary>Likelihood and Consequence ratings, the axes of the risk matrix (same as Assets → Asset Criticality).</summary>
public static class CriticalityRatings
{
    public static readonly string[] All = ["Very Low", "Low", "Medium", "High", "Very High"];

    public static string? Normalize(string? rating) =>
        All.FirstOrDefault(value => string.Equals(value, rating?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static bool IsValid(string? rating) => string.IsNullOrWhiteSpace(rating) || Normalize(rating) is not null;
}

/// <summary>Duplicate: the copy's name and code; when left out they become "Copy of …" and "…-COPY" (numbered if taken). The copy is never the default.</summary>
public sealed record DuplicateCriticalityRequest(
    string? CriticalityName,
    string? Code,
    string? CreatedBy);

/// <summary>The cards above the Criticality list.</summary>
public sealed record CriticalitySummaryResponse(
    int TotalCriticalityLevels,
    int Active,
    int Inactive,
    int Default);
/// <summary>One level's range in a bulk save (PUT /api/master-data/criticalities/ranges).</summary>
public sealed record CriticalityRangeItem(
    string? Id,
    int? MinScore,
    int? MaxScore,
    string? Color,
    int? DisplayOrder);

public sealed record SaveCriticalityRangesRequest(
    List<CriticalityRangeItem>? Levels,
    string? UpdatedBy,
    string? ClientId);
