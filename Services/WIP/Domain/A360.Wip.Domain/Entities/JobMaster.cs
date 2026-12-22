using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Wip.Domain.Entities;

/// <summary>
/// A Job Master (Template): the reusable definition a Job Order (Instance) is created from.
/// Holds the General / Planning fields plus the content of every tab of the Create Job Template screen:
/// Tasks &amp; Checklist, Resources, Materials (BOM), SLA &amp; KPIs, Permits &amp; Compliance, Instructions, Approvals &amp; Version.
/// Status is one of Draft, Active, Inactive (see <see cref="JobTemplateStatuses"/>).
/// </summary>
[BsonIgnoreExtraElements]
public class JobMaster : BaseEntity
{
    // ---- General: Template Details ----

    [BsonElement("template_code")]
    public string TemplateCode { get; set; } = null!;

    [BsonElement("template_name")]
    public string TemplateName { get; set; } = null!;

    [BsonElement("category")]
    public string? Category { get; set; }

    [BsonElement("operation_type")]
    public string? OperationType { get; set; }

    [BsonElement("linked_asset_type_id")]
    public string? LinkedAssetTypeId { get; set; }

    [BsonElement("linked_asset_type")]
    public string? LinkedAssetType { get; set; }

    /// <summary>Standard, WIP, Service or Inspection.</summary>
    [BsonElement("job_type")]
    public string JobType { get; set; } = JobTemplateJobTypes.Standard;

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("tags")]
    public List<string> Tags { get; set; } = [];

    // ---- General: Planning & Execution ----

    [BsonElement("estimated_duration_minutes")]
    public int EstimatedDurationMinutes { get; set; }

    [BsonElement("sla_target_minutes")]
    public int SlaTargetMinutes { get; set; }

    [BsonElement("priority")]
    public string Priority { get; set; } = "Medium";

    [BsonElement("recurrence")]
    public string Recurrence { get; set; } = "Non-Recurring";

    [BsonElement("effective_from")]
    public DateTime? EffectiveFrom { get; set; }

    [BsonElement("effective_to")]
    public DateTime? EffectiveTo { get; set; }

    /// <summary>Server-owned, e.g. "v1.0". Editing an Active template raises the minor version.</summary>
    [BsonElement("version")]
    public string Version { get; set; } = "v1.0";

    [BsonElement("use_as_work_order_template")]
    public bool UseAsWorkOrderTemplate { get; set; } = true;

    [BsonElement("allow_ad_hoc_tasks")]
    public bool AllowAdHocTasks { get; set; }

    [BsonElement("capture_actuals")]
    public bool CaptureActuals { get; set; }

    // ---- Tabs ----

    [BsonElement("tasks")]
    public List<JobTemplateTask> Tasks { get; set; } = [];

    [BsonElement("resources")]
    public List<JobTemplateResource> Resources { get; set; } = [];

    [BsonElement("materials")]
    public List<JobTemplateMaterial> Materials { get; set; } = [];

    [BsonElement("sla_master_id")]
    public string? SlaMasterId { get; set; }

    [BsonElement("kpis")]
    public List<JobTemplateKpi> Kpis { get; set; } = [];

    [BsonElement("permits")]
    public List<JobTemplatePermit> Permits { get; set; } = [];

    [BsonElement("safety_requirements")]
    public List<string> SafetyRequirements { get; set; } = [];

    [BsonElement("compliance_notes")]
    public string? ComplianceNotes { get; set; }

    [BsonElement("instructions")]
    public List<JobTemplateInstruction> Instructions { get; set; } = [];

    [BsonElement("attachments")]
    public List<JobTemplateAttachment> Attachments { get; set; } = [];

    [BsonElement("requires_approval")]
    public bool RequiresApproval { get; set; }

    [BsonElement("approvers")]
    public List<JobTemplateApprover> Approvers { get; set; } = [];

    [BsonElement("version_notes")]
    public string? VersionNotes { get; set; }

    [BsonElement("version_history")]
    public List<JobTemplateVersionEntry> VersionHistory { get; set; } = [];

    // ---- Execution set-up (WIP / Operations) ----

    /// <summary>The Process Master that routes orders raised from this template. Orders pin its published version on release.</summary>
    [BsonElement("process_master_id")]
    public string? ProcessMasterId { get; set; }

    [BsonElement("process_code")]
    public string? ProcessCode { get; set; }

    /// <summary>Administration – site id.</summary>
    [BsonElement("site_id")]
    public string? SiteId { get; set; }

    /// <summary>Administration – department id.</summary>
    [BsonElement("department_id")]
    public string? DepartmentId { get; set; }

    /// <summary>WeightedStages, Quantity, Tasks or Manual (see <see cref="ProgressMethods"/>). Blank = Tasks (the original behaviour).</summary>
    [BsonElement("progress_method")]
    public string? ProgressMethod { get; set; }

    /// <summary>Manual, Scheduled, ERP/MES or DeviceEvent.</summary>
    [BsonElement("creation_trigger")]
    public string? CreationTrigger { get; set; }

    [BsonElement("external_template_ref")]
    public string? ExternalTemplateRef { get; set; }

    [BsonElement("deleted_at")]
    public DateTime? DeletedAt { get; set; }
}

public static class JobTemplateStatuses
{
    public const string Draft = "Draft";
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Draft, Active, Inactive];

    /// <summary>The canonical spelling of a status, or null when it is not one.</summary>
    public static string? Normalize(string? value) =>
        All.FirstOrDefault(status => string.Equals(status, value?.Trim(), StringComparison.OrdinalIgnoreCase));
}

public static class JobTemplateJobTypes
{
    public const string Standard = "Standard";
    public const string Wip = "WIP";
    public const string Service = "Service";
    public const string Inspection = "Inspection";

    public static readonly string[] All = [Standard, Wip, Service, Inspection];

    public static string? Normalize(string? value) =>
        All.FirstOrDefault(type => string.Equals(type, value?.Trim(), StringComparison.OrdinalIgnoreCase));
}

public static class JobTemplatePriorities
{
    public static readonly string[] All = ["Low", "Medium", "High", "Critical"];

    public static string? Normalize(string? value) =>
        All.FirstOrDefault(priority => string.Equals(priority, value?.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>Dropdown values the Job Templates screen offers, merged with the values already in use.</summary>
public static class JobMasterDefaults
{
    public static readonly string[] Categories = ["Production", "Logistics", "Quality", "Maintenance", "Service"];

    public static readonly string[] OperationTypes = ["Setup", "Operation", "Changeover", "Material Handling", "Inspection"];

    public static readonly string[] LinkedAssetTypes =
        ["Production Line", "Production Machine", "Processing Machine", "Packaging Line", "Forklift / Trolley", "Any Asset"];

    public static readonly string[] Recurrences = ["Non-Recurring", "Daily", "Weekly", "Monthly"];
}

public class JobTemplateTask
{
    [BsonElement("sequence")]
    public int Sequence { get; set; }

    /// <summary>The Task Master record this step comes from, when it was picked from the library.</summary>
    [BsonElement("task_master_id")]
    public string? TaskMasterId { get; set; }

    [BsonElement("task_name")]
    public string TaskName { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("estimated_duration_minutes")]
    public int? EstimatedDurationMinutes { get; set; }

    [BsonElement("is_mandatory")]
    public bool IsMandatory { get; set; } = true;

    [BsonElement("checklist_master_id")]
    public string? ChecklistMasterId { get; set; }

    [BsonElement("checklist")]
    public List<JobTemplateChecklistItem> Checklist { get; set; } = [];
}

public class JobTemplateChecklistItem
{
    [BsonElement("sequence")]
    public int Sequence { get; set; }

    [BsonElement("item")]
    public string Item { get; set; } = null!;

    /// <summary>e.g. Checkbox, Yes/No, Text, Number, Photo.</summary>
    [BsonElement("response_type")]
    public string? ResponseType { get; set; }

    [BsonElement("is_mandatory")]
    public bool IsMandatory { get; set; }
}

public class JobTemplateResource
{
    [BsonElement("resource_master_id")]
    public string? ResourceMasterId { get; set; }

    [BsonElement("resource_name")]
    public string ResourceName { get; set; } = null!;

    /// <summary>Role, Team, Skill or Equipment.</summary>
    [BsonElement("resource_type")]
    public string? ResourceType { get; set; }

    [BsonElement("quantity")]
    public double Quantity { get; set; } = 1;

    [BsonElement("estimated_hours")]
    public double? EstimatedHours { get; set; }
}

public class JobTemplateMaterial
{
    [BsonElement("material_id")]
    public string? MaterialId { get; set; }

    [BsonElement("material_code")]
    public string? MaterialCode { get; set; }

    [BsonElement("material_name")]
    public string MaterialName { get; set; } = null!;

    [BsonElement("quantity")]
    public double Quantity { get; set; }

    [BsonElement("unit")]
    public string? Unit { get; set; }

    [BsonElement("unit_cost")]
    public double? UnitCost { get; set; }
}

public class JobTemplateKpi
{
    [BsonElement("kpi_master_id")]
    public string? KpiMasterId { get; set; }

    [BsonElement("kpi_name")]
    public string KpiName { get; set; } = null!;

    [BsonElement("target_value")]
    public double? TargetValue { get; set; }

    [BsonElement("unit")]
    public string? Unit { get; set; }
}

public class JobTemplatePermit
{
    [BsonElement("permit_master_id")]
    public string? PermitMasterId { get; set; }

    [BsonElement("permit_name")]
    public string PermitName { get; set; } = null!;

    [BsonElement("is_mandatory")]
    public bool IsMandatory { get; set; } = true;
}

public class JobTemplateInstruction
{
    [BsonElement("sequence")]
    public int Sequence { get; set; }

    [BsonElement("title")]
    public string? Title { get; set; }

    [BsonElement("content")]
    public string Content { get; set; } = null!;
}

public class JobTemplateAttachment
{
    [BsonElement("file_name")]
    public string FileName { get; set; } = null!;

    [BsonElement("file_url")]
    public string FileUrl { get; set; } = null!;
}

public class JobTemplateApprover
{
    [BsonElement("level")]
    public int Level { get; set; } = 1;

    [BsonElement("approver_id")]
    public string? ApproverId { get; set; }

    [BsonElement("approver_name")]
    public string? ApproverName { get; set; }

    [BsonElement("role")]
    public string? Role { get; set; }
}

public class JobTemplateVersionEntry
{
    [BsonElement("version")]
    public string Version { get; set; } = null!;

    [BsonElement("status")]
    public string? Status { get; set; }

    [BsonElement("changed_by")]
    public string? ChangedBy { get; set; }

    [BsonElement("changed_at")]
    public DateTime ChangedAt { get; set; }

    [BsonElement("notes")]
    public string? Notes { get; set; }
}
