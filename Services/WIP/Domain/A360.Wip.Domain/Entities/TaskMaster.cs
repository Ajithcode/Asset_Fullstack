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

    [BsonElement("deleted_at")]
    public DateTime? DeletedAt { get; set; }
}

public static class TaskMasterDefaults
{
    public const string AnyAsset = "Any Asset";

    public static readonly string[] Categories = ["Maintenance", "Inspection", "Repair", "QA / QC", "Production", "Safety"];

    public static readonly string[] TaskTypes = ["Regular", "Preventive", "Compliance", "Breakdown", "Verification"];

    public static readonly string[] Criticalities = ["Low", "Medium", "High", "Critical"];

    public static int RankOf(string? criticality) => Array.IndexOf(Criticalities, NormalizeCriticality(criticality)) + 1;

    public static string? NormalizeCriticality(string? value) =>
        Criticalities.FirstOrDefault(c => string.Equals(c, value?.Trim(), StringComparison.OrdinalIgnoreCase));
}
