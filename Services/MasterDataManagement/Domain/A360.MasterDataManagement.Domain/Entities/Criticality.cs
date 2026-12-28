using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.MasterDataManagement.Domain.Entities;

public class Criticality : BaseEntity
{
    [BsonElement("criticality_name")]
    public string CriticalityName { get; set; } = null!;

    [BsonElement("code")]
    public string Code { get; set; } = null!;

    // Hex colour used to show the criticality, e.g. "#C62828".
    [BsonElement("color")]
    public string? Color { get; set; }

    [BsonElement("risk_level")]
    public string? RiskLevel { get; set; }

    [BsonElement("maintenance_priority")]
    public string? MaintenancePriority { get; set; }

    // At most one criticality per client is the default.
    [BsonElement("default_criticality")]
    public bool DefaultCriticality { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    // Picture uploaded through /api/media/upload (PNG / JPG); shown instead of the icon when set.
    [BsonElement("image_url")]
    public string? ImageUrl { get; set; }

    // Name of the icon picked on the form, used when there is no image.
    [BsonElement("icon")]
    public string? Icon { get; set; }

    [BsonElement("risk_impact")]
    public CriticalityRiskImpact? RiskImpact { get; set; }

    [BsonElement("maintenance_lifecycle")]
    public CriticalityMaintenance? Maintenance { get; set; }

    [BsonElement("settings")]
    public CriticalitySettings? Settings { get; set; }

    // Asset Criticality score range of this level (0-100, whole numbers); null on levels that are not score based.
    [BsonElement("min_score")]
    public int? MinScore { get; set; }

    [BsonElement("max_score")]
    public int? MaxScore { get; set; }

    // Display order, 1 = most severe (Critical).
    [BsonElement("display_order")]
    public int? DisplayOrder { get; set; }

    [BsonElement("condition_monitoring")]
    public string? ConditionMonitoring { get; set; }

    [BsonElement("root_cause_required")]
    public bool RootCauseRequired { get; set; }
}

/// <summary>Risk &amp; Impact tab: the level's place on the risk matrix, its score band and its business impact.</summary>
public class CriticalityRiskImpact
{
    // Very Low, Low, Medium, High or Very High (the Asset Criticality matrix axes).
    [BsonElement("likelihood")]
    public string? Likelihood { get; set; }

    [BsonElement("consequence")]
    public string? Consequence { get; set; }

    // Assessment scores from MinScore to MaxScore (0-100) fall in this level.
    [BsonElement("min_score")]
    public decimal? MinScore { get; set; }

    [BsonElement("max_score")]
    public decimal? MaxScore { get; set; }

    [BsonElement("safety_impact")]
    public string? SafetyImpact { get; set; }

    [BsonElement("operational_impact")]
    public string? OperationalImpact { get; set; }

    [BsonElement("financial_impact")]
    public string? FinancialImpact { get; set; }

    [BsonElement("regulatory_impact")]
    public string? RegulatoryImpact { get; set; }

    [BsonElement("environmental_impact")]
    public string? EnvironmentalImpact { get; set; }

    [BsonElement("reputation_impact")]
    public string? ReputationImpact { get; set; }
}

/// <summary>Maintenance &amp; Lifecycle tab: how assets at this level are looked after.</summary>
public class CriticalityMaintenance
{
    // Preventive, Predictive, Condition-based, Corrective or Run to failure.
    [BsonElement("maintenance_strategy")]
    public string? MaintenanceStrategy { get; set; }

    [BsonElement("pm_frequency")]
    public string? PmFrequency { get; set; }

    [BsonElement("inspection_frequency")]
    public string? InspectionFrequency { get; set; }

    [BsonElement("response_time_hours")]
    public int? ResponseTimeHours { get; set; }

    [BsonElement("resolution_time_hours")]
    public int? ResolutionTimeHours { get; set; }

    [BsonElement("max_downtime_hours")]
    public int? MaxDowntimeHours { get; set; }

    // e.g. Keep critical spares on site, Order on demand.
    [BsonElement("spare_parts_strategy")]
    public string? SparePartsStrategy { get; set; }

    // Months between criticality reassessments of assets at this level.
    [BsonElement("reassessment_months")]
    public int? ReassessmentMonths { get; set; }
}

/// <summary>Settings tab.</summary>
public class CriticalitySettings
{
    [BsonElement("sort_order")]
    public int? SortOrder { get; set; }

    // Assessments that end at this level need approval.
    [BsonElement("requires_approval")]
    public bool RequiresApproval { get; set; }

    [BsonElement("notify_on_failure")]
    public bool NotifyOnFailure { get; set; }

    [BsonElement("show_in_mobile")]
    public bool ShowInMobile { get; set; } = true;

    [BsonElement("include_in_reports")]
    public bool IncludeInReports { get; set; } = true;
}
