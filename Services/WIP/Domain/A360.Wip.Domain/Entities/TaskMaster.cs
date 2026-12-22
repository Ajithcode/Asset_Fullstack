using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Wip.Domain.Entities;

/// <summary>
/// A Task Master: a reusable task in the WIP task library (e.g. TSK-001 Clean &amp; Inspect), picked into
/// Job Master (Template) tasks through their TaskMasterId. Status is Draft, Active or Inactive (see <see cref="JobTemplateStatuses"/>).
/// </summary>
[BsonIgnoreExtraElements]
public class TaskMaster : BaseEntity
{
    [BsonElement("task_code")]
    public string TaskCode { get; set; } = null!;

    [BsonElement("task_name")]
    public string TaskName { get; set; } = null!;

    /// <summary>e.g. Maintenance, Inspection, Repair, QA / QC.</summary>
    [BsonElement("category")]
    public string Category { get; set; } = "Maintenance";

    /// <summary>e.g. Regular, Preventive, Compliance, Breakdown, Verification.</summary>
    [BsonElement("task_type")]
    public string TaskType { get; set; } = "Regular";

    [BsonElement("linked_asset_type_id")]
    public string? LinkedAssetTypeId { get; set; }

    /// <summary>"Any Asset" when the task fits every asset type.</summary>
    [BsonElement("linked_asset_type")]
    public string LinkedAssetType { get; set; } = TaskMasterDefaults.AnyAsset;

    /// <summary>Low, Medium, High or Critical.</summary>
    [BsonElement("criticality")]
    public string Criticality { get; set; } = "Medium";

    /// <summary>1 Low … 4 Critical, so the grid sorts by severity rather than alphabetically.</summary>
    [BsonElement("criticality_rank")]
    public int CriticalityRank { get; set; } = 2;

    [BsonElement("estimated_minutes")]
    public int EstimatedMinutes { get; set; }

    [BsonElement("skill_role")]
    public string? SkillRole { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("checklist_master_id")]
    public string? ChecklistMasterId { get; set; }

    [BsonElement("checklist")]
    public List<JobTemplateChecklistItem> Checklist { get; set; } = [];

    // ---- Task Master detail tabs (General / Execution / Resources / Safety / SLA) ----

    [BsonElement("tags")]
    public List<string> Tags { get; set; } = [];

    /// <summary>As per Schedule, Daily, Weekly, Monthly, Yearly or On Demand.</summary>
    [BsonElement("frequency")]
    public string Frequency { get; set; } = TaskMasterDefaults.AsPerSchedule;

    [BsonElement("team_size")]
    public int TeamSize { get; set; } = 1;

    [BsonElement("requires_downtime")]
    public bool RequiresDowntime { get; set; }

    [BsonElement("capture_output")]
    public bool CaptureOutput { get; set; }

    [BsonElement("require_photo_evidence")]
    public bool RequirePhotoEvidence { get; set; }

    [BsonElement("requires_approval")]
    public bool RequiresApproval { get; set; }

    [BsonElement("permit_required")]
    public bool PermitRequired { get; set; }

    /// <summary>Reference document (name or URL).</summary>
    [BsonElement("reference_document")]
    public string? ReferenceDocument { get; set; }

    /// <summary>Work aid (name or URL).</summary>
    [BsonElement("work_aid")]
    public string? WorkAid { get; set; }

    [BsonElement("sla_target_minutes")]
    public int SlaTargetMinutes { get; set; }

    [BsonElement("escalations")]
    public List<TaskEscalation> Escalations { get; set; } = [];

    /// <summary>Ordered work instruction steps.</summary>
    [BsonElement("instructions")]
    public List<string> Instructions { get; set; } = [];

    /// <summary>Required PPE (see <see cref="TaskMasterDefaults.PpeOptions"/>).</summary>
    [BsonElement("ppe")]
    public List<string> Ppe { get; set; } = [];

    [BsonElement("deleted_at")]
    public DateTime? DeletedAt { get; set; }
}

public static class TaskMasterDefaults
{
    public const string AnyAsset = "Any Asset";

    public static readonly string[] Categories = ["Maintenance", "Inspection", "Repair", "QA / QC", "Production", "Safety"];

    public static readonly string[] TaskTypes = ["Regular", "Preventive", "Compliance", "Breakdown", "Verification"];

    public static readonly string[] Criticalities = ["Low", "Medium", "High", "Critical"];

    public static readonly string[] LinkedAssetTypes = [AnyAsset, "Production Machine", "Conveyor / Motor", "Measuring Equipment", "Packaging Machine"];

    public const string AsPerSchedule = "As per Schedule";

    public static readonly string[] Frequencies = [AsPerSchedule, "Daily", "Weekly", "Monthly", "Yearly", "On Demand"];

    public static readonly string[] PpeOptions = ["Gloves", "Safety glasses", "Safety shoes", "Helmet", "Ear protection"];

    public static string? NormalizeFrequency(string? value)
    {
        var text = value?.Trim().Replace("_", " ").Replace("-", " ");
        return Frequencies.FirstOrDefault(f => string.Equals(f, text, StringComparison.OrdinalIgnoreCase));
    }

    public static string? NormalizePpe(string? value) =>
        PpeOptions.FirstOrDefault(p => string.Equals(p, value?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static int RankOf(string? criticality) => Array.IndexOf(Criticalities, NormalizeCriticality(criticality)) + 1;

    public static string? NormalizeCriticality(string? value) =>
        Criticalities.FirstOrDefault(c => string.Equals(c, value?.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>An escalation step of a task's SLA, e.g. Level 1: +15 mins to Team Lead.</summary>
public class TaskEscalation
{
    [BsonElement("level")]
    public int Level { get; set; }

    [BsonElement("after_minutes")]
    public int? AfterMinutes { get; set; }

    [BsonElement("escalate_to")]
    public string? EscalateTo { get; set; }

    /// <summary>The text as shown, e.g. "+15 mins to Team Lead".</summary>
    [BsonElement("text")]
    public string? Text { get; set; }
}
