using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;
using A360.MasterDataManagement.Domain.ValueObjects;

namespace A360.MasterDataManagement.Domain.Entities;

/// <summary>
/// Asset Criticality Configuration: the criteria, assessment templates, scoring rules, approval matrix and
/// reassessment rules used by Assets → Asset Criticality. One document per client, saved as a whole. The criticality
/// levels themselves (names, colours, priorities) are the Criticality master.
/// </summary>
public class AssetCriticalityConfiguration : BaseEntity
{
    // Goes up by one on every save; a save must name the version it started from.
    [BsonElement("version")]
    public int Version { get; set; } = 1;

    [BsonElement("criteria")]
    public List<CriticalityCriterionDefinition> Criteria { get; set; } = [];

    [BsonElement("templates")]
    public List<CriticalityAssessmentTemplate> Templates { get; set; } = [];

    [BsonElement("scoring_rules")]
    public CriticalityScoringRules ScoringRules { get; set; } = new();

    [BsonElement("approval_matrix")]
    public List<CriticalityApprovalRule> ApprovalMatrix { get; set; } = [];

    [BsonElement("reassessment_rules")]
    public List<CriticalityReassessmentRule> ReassessmentRules { get; set; } = [];
}

/// <summary>Assessment Criteria tab: something an asset is scored on, 1 (lowest) to 5 (highest).</summary>
public class CriticalityCriterionDefinition
{
    [BsonElement("code")]
    public string Code { get; set; } = string.Empty;

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("description")]
    public string? Description { get; set; }

    // What each score means for this criterion, e.g. 5 = "Fatality or serious injury possible".
    [BsonElement("score_guidance")]
    public List<CriticalityScoreGuidance> ScoreGuidance { get; set; } = [];

    [BsonElement("status")]
    public string Status { get; set; } = "Active";

    [BsonElement("sort_order")]
    public int SortOrder { get; set; }
}

public class CriticalityScoreGuidance
{
    [BsonElement("score")]
    public int Score { get; set; }

    [BsonElement("label")]
    public string Label { get; set; } = string.Empty;

    [BsonElement("description")]
    public string? Description { get; set; }
}

/// <summary>Assessment Templates tab: a weighted set of criteria, optionally the default for some asset categories.</summary>
public class CriticalityAssessmentTemplate
{
    [BsonElement("code")]
    public string Code { get; set; } = string.Empty;

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("industry")]
    public string? Industry { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("status")]
    public string Status { get; set; } = "Active";

    // Used when no category-specific template applies.
    [BsonElement("is_default")]
    public bool IsDefault { get; set; }

    // Asset categories this template is the default for.
    [BsonElement("categories")]
    public List<MasterDataReference> Categories { get; set; } = [];

    [BsonElement("criteria")]
    public List<CriticalityTemplateCriterion> Criteria { get; set; } = [];

    // Goes up when the criteria, weights or mandatory flags change; assessments record the version they used.
    [BsonElement("version")]
    public int Version { get; set; } = 1;

    [BsonElement("versions")]
    public List<CriticalityTemplateVersion> Versions { get; set; } = [];
}

public class CriticalityTemplateCriterion
{
    [BsonElement("criterion_code")]
    public string CriterionCode { get; set; } = string.Empty;

    // Percent; a template's weights total 100.
    [BsonElement("weight")]
    public decimal Weight { get; set; }

    [BsonElement("mandatory")]
    public bool Mandatory { get; set; }
}

/// <summary>An earlier version of a template's criteria, kept for assessments made with it.</summary>
public class CriticalityTemplateVersion
{
    [BsonElement("version")]
    public int Version { get; set; }

    [BsonElement("criteria")]
    public List<CriticalityTemplateCriterion> Criteria { get; set; } = [];

    [BsonElement("replaced_at")]
    public DateTime ReplacedAt { get; set; }

    [BsonElement("replaced_by")]
    public string? ReplacedBy { get; set; }
}

/// <summary>Scoring Rules tab: how criterion scores become a criticality level.</summary>
public class CriticalityScoringRules
{
    [BsonElement("version")]
    public int Version { get; set; } = 1;

    // WeightedSum: sum of weight × score / 5, giving 0-100. Highest: the highest weighted criterion decides.
    [BsonElement("method")]
    public string Method { get; set; } = "WeightedSum";

    [BsonElement("min_criterion_score")]
    public int MinCriterionScore { get; set; } = 1;

    [BsonElement("max_criterion_score")]
    public int MaxCriterionScore { get; set; } = 5;

    [BsonElement("decimals")]
    public int Decimals { get; set; } = 1;

    // Total score ranges (0-100) mapped to Criticality master levels.
    [BsonElement("bands")]
    public List<CriticalityScoreBand> Bands { get; set; } = [];

    // Rules that lift the result to at least a level whatever the total, e.g. Safety scored 5 → Very High.
    [BsonElement("overrides")]
    public List<CriticalityScoreOverride> Overrides { get; set; } = [];

    [BsonElement("versions")]
    public List<CriticalityScoringRulesVersion> Versions { get; set; } = [];
}

public class CriticalityScoreBand
{
    [BsonElement("level")]
    public MasterDataReference Level { get; set; } = new();

    [BsonElement("min_score")]
    public decimal MinScore { get; set; }

    [BsonElement("max_score")]
    public decimal MaxScore { get; set; }
}

public class CriticalityScoreOverride
{
    [BsonElement("code")]
    public string Code { get; set; } = string.Empty;

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("criterion_code")]
    public string CriterionCode { get; set; } = string.Empty;

    // The rule applies when the criterion is scored at least this.
    [BsonElement("min_criterion_score")]
    public int MinCriterionScore { get; set; }

    [BsonElement("minimum_level")]
    public MasterDataReference MinimumLevel { get; set; } = new();

    // Mandatory overrides cannot be waived by the assessor.
    [BsonElement("mandatory")]
    public bool Mandatory { get; set; }

    [BsonElement("active")]
    public bool Active { get; set; } = true;
}

/// <summary>An earlier version of the scoring rules, kept for assessments made with it.</summary>
public class CriticalityScoringRulesVersion
{
    [BsonElement("version")]
    public int Version { get; set; }

    [BsonElement("method")]
    public string Method { get; set; } = string.Empty;

    [BsonElement("bands")]
    public List<CriticalityScoreBand> Bands { get; set; } = [];

    [BsonElement("overrides")]
    public List<CriticalityScoreOverride> Overrides { get; set; } = [];

    [BsonElement("replaced_at")]
    public DateTime ReplacedAt { get; set; }

    [BsonElement("replaced_by")]
    public string? ReplacedBy { get; set; }
}

/// <summary>Approval Matrix tab: who approves an assessment that ends at a level.</summary>
public class CriticalityApprovalRule
{
    [BsonElement("level")]
    public MasterDataReference Level { get; set; } = new();

    [BsonElement("approval_required")]
    public bool ApprovalRequired { get; set; }

    // Roles that may approve, in order when there is more than one approval step.
    [BsonElement("approver_roles")]
    public List<string> ApproverRoles { get; set; } = [];

    [BsonElement("approval_steps")]
    public int ApprovalSteps { get; set; } = 1;

    // Skip approval when the level is unchanged from the asset's current assessment.
    [BsonElement("skip_when_unchanged")]
    public bool SkipWhenUnchanged { get; set; }

    [BsonElement("escalate_after_hours")]
    public int? EscalateAfterHours { get; set; }
}

/// <summary>Reassessment Rules tab: how often, and on what events, assets at a level are reassessed.</summary>
public class CriticalityReassessmentRule
{
    [BsonElement("level")]
    public MasterDataReference Level { get; set; } = new();

    [BsonElement("frequency_months")]
    public int FrequencyMonths { get; set; }

    // e.g. Major failure, Relocation, Change of use, Modification, Incident.
    [BsonElement("triggers")]
    public List<string> Triggers { get; set; } = [];

    [BsonElement("reminder_days_before")]
    public int? ReminderDaysBefore { get; set; }
}
