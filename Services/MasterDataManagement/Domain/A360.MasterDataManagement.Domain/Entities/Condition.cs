using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.MasterDataManagement.Domain.Entities;

public class Condition : BaseEntity
{
    [BsonElement("condition_name")]
    public string ConditionName { get; set; } = null!;

    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("type")]
    public string? Type { get; set; }

    // Hex colour used to show the condition, e.g. "#2E7D32".
    [BsonElement("color")]
    public string? Color { get; set; }

    // At most one condition per client is the default.
    [BsonElement("default_condition")]
    public bool DefaultCondition { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    // 0 (worst) to 100 (best).
    [BsonElement("health_score")]
    public int? HealthScore { get; set; }

    // Picture uploaded through /api/media/upload (PNG / JPG); shown instead of the icon when set.
    [BsonElement("image_url")]
    public string? ImageUrl { get; set; }

    // Name of the icon picked on the form, used when there is no image.
    [BsonElement("icon")]
    public string? Icon { get; set; }

    [BsonElement("visual")]
    public ConditionVisual? Visual { get; set; }

    [BsonElement("usage_rules")]
    public ConditionUsageRules? UsageRules { get; set; }

    [BsonElement("settings")]
    public ConditionSettings? Settings { get; set; }

    [BsonElement("characteristics")]
    public ConditionCharacteristics? Characteristics { get; set; }

    [BsonElement("can_move_from")]
    public List<string> CanMoveFrom { get; set; } = [];

    [BsonElement("can_move_to")]
    public List<string> CanMoveTo { get; set; } = [];

    [BsonElement("trigger_criteria")]
    public string? TriggerCriteria { get; set; }

    [BsonElement("auto_update")]
    public bool AutoUpdate { get; set; }

    [BsonElement("notify_owner")]
    public bool NotifyOwner { get; set; }
}

/// <summary>Health &amp; Visual tab (health score and colour stay on the condition itself).</summary>
public class ConditionVisual
{
    // Solid, Outline or Soft.
    [BsonElement("badge_style")]
    public string? BadgeStyle { get; set; }

    [BsonElement("text_color")]
    public string? TextColor { get; set; }

    // Low, Medium, High or Critical: how urgent an asset in this condition is.
    [BsonElement("severity")]
    public string? Severity { get; set; }
}

/// <summary>Usage &amp; Rules tab: where the condition can be picked and what picking it does.</summary>
public class ConditionUsageRules
{
    // Registration, Inspection, Maintenance, Audit, Movement.
    [BsonElement("applicable_modules")]
    public List<string> ApplicableModules { get; set; } = [];

    [BsonElement("marks_asset_unavailable")]
    public bool MarksAssetUnavailable { get; set; }

    [BsonElement("creates_work_order")]
    public bool CreatesWorkOrder { get; set; }

    [BsonElement("requires_remarks")]
    public bool RequiresRemarks { get; set; }

    [BsonElement("requires_photo")]
    public bool RequiresPhoto { get; set; }

    [BsonElement("requires_approval")]
    public bool RequiresApproval { get; set; }

    // Days until the condition should be checked again; null for no follow-up.
    [BsonElement("review_after_days")]
    public int? ReviewAfterDays { get; set; }

    [BsonElement("notify_roles")]
    public List<string> NotifyRoles { get; set; } = [];
}

/// <summary>Settings tab.</summary>
public class ConditionSettings
{
    [BsonElement("sort_order")]
    public int? SortOrder { get; set; }

    [BsonElement("allow_manual_selection")]
    public bool AllowManualSelection { get; set; } = true;

    [BsonElement("show_in_mobile")]
    public bool ShowInMobile { get; set; } = true;

    [BsonElement("show_on_dashboard")]
    public bool ShowOnDashboard { get; set; }

    [BsonElement("include_in_reports")]
    public bool IncludeInReports { get; set; } = true;
}

// How an asset in this condition looks and works (Condition > Characteristics).
public class ConditionCharacteristics
{
    [BsonElement("physical_state")]
    public string? PhysicalState { get; set; }

    [BsonElement("functionality")]
    public string? Functionality { get; set; }

    [BsonElement("appearance")]
    public string? Appearance { get; set; }

    [BsonElement("maintenance_need")]
    public string? MaintenanceNeed { get; set; }

    [BsonElement("expected_remaining_life")]
    public string? ExpectedRemainingLife { get; set; }
}
