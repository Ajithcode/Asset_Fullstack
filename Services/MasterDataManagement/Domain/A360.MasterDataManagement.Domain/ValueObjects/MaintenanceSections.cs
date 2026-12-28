using MongoDB.Bson.Serialization.Attributes;

namespace A360.MasterDataManagement.Domain.ValueObjects;

// Second tabs of the Maintenance masters (Master Data > Maintenance).

/// <summary>Maintenance Type form, Settings tab.</summary>
public class MaintenanceTypeSettings
{
    // Planned (Preventive, Predictive, Inspection...) or Unplanned (Corrective, Breakdown).
    [BsonElement("planning")]
    public string Planning { get; set; } = "Planned";

    // Points at a Priority level (priority-severities, type Priority) used on new work orders.
    [BsonElement("default_priority")]
    public MasterDataReference? DefaultPriority { get; set; }

    // Can be picked on preventive maintenance schedules.
    [BsonElement("allow_in_pm_schedules")]
    public bool AllowInPmSchedules { get; set; } = true;

    [BsonElement("requires_approval")]
    public bool RequiresApproval { get; set; }

    // Work orders must record a failure code before closing.
    [BsonElement("requires_failure_code")]
    public bool RequiresFailureCode { get; set; }

    [BsonElement("requires_checklist")]
    public bool RequiresChecklist { get; set; }

    // The asset is taken out of service while the work is done.
    [BsonElement("requires_asset_downtime")]
    public bool RequiresAssetDowntime { get; set; }

    [BsonElement("display_order")]
    public int? DisplayOrder { get; set; }

    // Pre-selected on new work orders; at most one per client.
    [BsonElement("is_default")]
    public bool IsDefault { get; set; }
}

/// <summary>Work Type form, Additional Details tab.</summary>
public class WorkTypeDetails
{
    // Points at skills in this service.
    [BsonElement("required_skills")]
    public List<MasterDataReference> RequiredSkills { get; set; } = [];

    [BsonElement("technicians_required")]
    public int? TechniciansRequired { get; set; }

    // Points at a Priority level (priority-severities).
    [BsonElement("default_priority")]
    public MasterDataReference? DefaultPriority { get; set; }

    // Points at a task template in this service.
    [BsonElement("default_task_template")]
    public MasterDataReference? DefaultTaskTemplate { get; set; }

    // Points at a checklist in this service.
    [BsonElement("default_checklist")]
    public MasterDataReference? DefaultChecklist { get; set; }

    [BsonElement("estimated_cost")]
    public decimal? EstimatedCost { get; set; }

    [BsonElement("is_billable")]
    public bool IsBillable { get; set; }

    [BsonElement("requires_shutdown")]
    public bool RequiresShutdown { get; set; }

    // A permit to work must be issued first (hot work, confined space, electrical isolation...).
    [BsonElement("requires_permit")]
    public bool RequiresPermit { get; set; }

    [BsonElement("safety_instructions")]
    public string? SafetyInstructions { get; set; }
}

/// <summary>Failure Code form, Classification tab.</summary>
public class FailureCodeClassification
{
    // Asset types in this service the code applies to; empty = all.
    [BsonElement("asset_types")]
    public List<MasterDataReference> AssetTypes { get; set; } = [];

    // How the failure shows, e.g. "Fails to start".
    [BsonElement("failure_mode")]
    public string? FailureMode { get; set; }

    // Visual Inspection, Operator Report, Sensor / Alarm, Condition Monitoring, Scheduled Inspection.
    [BsonElement("detection_method")]
    public string? DetectionMethod { get; set; }

    [BsonElement("possible_causes")]
    public List<string> PossibleCauses { get; set; } = [];

    [BsonElement("recommended_actions")]
    public List<string> RecommendedActions { get; set; } = [];

    // Points at a Priority level (priority-severities).
    [BsonElement("default_priority")]
    public MasterDataReference? DefaultPriority { get; set; }

    // Points at a work type in this service, used for the corrective work order.
    [BsonElement("default_work_type")]
    public MasterDataReference? DefaultWorkType { get; set; }

    [BsonElement("requires_shutdown")]
    public bool RequiresShutdown { get; set; }

    [BsonElement("is_safety_related")]
    public bool IsSafetyRelated { get; set; }
}

/// <summary>Task Template form, Tasks tab: one task. Older tasks only have name and description.</summary>
public class TaskTemplateTask
{
    [BsonElement("id")]
    public string? Id { get; set; }

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("estimated_minutes")]
    public int? EstimatedMinutes { get; set; }

    // Points at a skill in this service.
    [BsonElement("required_skill")]
    public MasterDataReference? RequiredSkill { get; set; }

    // Points at a checklist in this service to fill in for this task.
    [BsonElement("checklist")]
    public MasterDataReference? Checklist { get; set; }

    [BsonElement("is_mandatory")]
    public bool IsMandatory { get; set; } = true;

    [BsonElement("requires_photo")]
    public bool RequiresPhoto { get; set; }

    [BsonElement("safety_note")]
    public string? SafetyNote { get; set; }
}

/// <summary>Checklist form, Checklist Items tab: one item. Older items only have name and description.</summary>
public class ChecklistItem
{
    [BsonElement("id")]
    public string? Id { get; set; }

    // The question or check, e.g. "Filter clean?".
    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    // Groups items under a heading, e.g. "Electrical".
    [BsonElement("section")]
    public string? Section { get; set; }

    // One of MaintenanceChoices.ResponseTypes: Yes / No, Pass / Fail, Pass / Fail / N/A, Number, Reading, Text, Multiple Choice, Photo, Signature, Date.
    [BsonElement("response_type")]
    public string ResponseType { get; set; } = "Pass / Fail";

    // Choices for Multiple Choice.
    [BsonElement("options")]
    public List<string> Options { get; set; } = [];

    // For Reading: the unit and the acceptable range.
    [BsonElement("unit")]
    public string? Unit { get; set; }

    [BsonElement("min_value")]
    public double? MinValue { get; set; }

    [BsonElement("max_value")]
    public double? MaxValue { get; set; }

    [BsonElement("is_mandatory")]
    public bool IsMandatory { get; set; } = true;

    [BsonElement("requires_photo_on_fail")]
    public bool RequiresPhotoOnFail { get; set; }

    [BsonElement("requires_comment_on_fail")]
    public bool RequiresCommentOnFail { get; set; }
}

/// <summary>Priority / Severity form, Usage Rules tab.</summary>
public class PrioritySeverityRules
{
    // 1 is the most urgent; used for sorting.
    [BsonElement("level")]
    public int? Level { get; set; }

    // Work Orders, Issues, Preventive Maintenance, Service Requests, Inspections; empty = all.
    [BsonElement("applies_to")]
    public List<string> AppliesTo { get; set; } = [];

    // Expected fix, e.g. "1 day".
    [BsonElement("resolution_time")]
    public string? ResolutionTime { get; set; }

    [BsonElement("escalation_enabled")]
    public bool EscalationEnabled { get; set; }

    [BsonElement("escalate_after_hours")]
    public double? EscalateAfterHours { get; set; }

    // Supervisor, Manager, Head of Department, Administrator.
    [BsonElement("escalate_to")]
    public string? EscalateTo { get; set; }

    [BsonElement("notify_on_create")]
    public bool NotifyOnCreate { get; set; }

    [BsonElement("requires_approval")]
    public bool RequiresApproval { get; set; }

    // Pre-selected for its type (one default Priority and one default Severity per client).
    [BsonElement("is_default")]
    public bool IsDefault { get; set; }
}
