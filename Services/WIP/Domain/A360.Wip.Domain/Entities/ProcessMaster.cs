using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Wip.Domain.Entities;

/// <summary>
/// A Process Master: a named operation flow under WIP / Operations (e.g. PRC-001 Asset Commissioning).
/// Its stages are defined under Process Stage / Routing; StageCount holds how many there are for the grid.
/// Status is Draft, Active or Inactive (see <see cref="JobTemplateStatuses"/>).
/// </summary>
[BsonIgnoreExtraElements]
public class ProcessMaster : BaseEntity
{
    [BsonElement("process_code")]
    public string ProcessCode { get; set; } = null!;

    [BsonElement("process_name")]
    public string ProcessName { get; set; } = null!;

    /// <summary>e.g. Infrastructure, Maintenance, Production, Quality, Lifecycle.</summary>
    [BsonElement("category")]
    public string Category { get; set; } = "Production";

    /// <summary>e.g. Setup, Maintenance, Operation, Inspection, Disposal.</summary>
    [BsonElement("operation_type")]
    public string OperationType { get; set; } = "Operation";

    [BsonElement("linked_asset_type_id")]
    public string? LinkedAssetTypeId { get; set; }

    /// <summary>"Any Asset" when the process fits every asset type.</summary>
    [BsonElement("linked_asset_type")]
    public string LinkedAssetType { get; set; } = ProcessMasterDefaults.AnyAsset;

    [BsonElement("estimated_duration_minutes")]
    public int EstimatedDurationMinutes { get; set; }

    [BsonElement("sla_target_minutes")]
    public int SlaTargetMinutes { get; set; }

    /// <summary>Shown as e.g. "v2.1". New processes start at v1.0.</summary>
    [BsonElement("version")]
    public string Version { get; set; } = ProcessMasterDefaults.FirstVersion;

    /// <summary>Number of stages defined for the process under Process Stage / Routing.</summary>
    [BsonElement("stage_count")]
    public int StageCount { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    // ---- Planning & behaviour (Process Master form) ----

    /// <summary>Low, Medium, High or Critical.</summary>
    [BsonElement("priority")]
    public string Priority { get; set; } = "Medium";

    /// <summary>Non-Recurring, Daily, Weekly, Monthly or Yearly.</summary>
    [BsonElement("recurrence")]
    public string Recurrence { get; set; } = ProcessMasterDefaults.NonRecurring;

    [BsonElement("is_stage_based")]
    public bool IsStageBased { get; set; } = true;

    [BsonElement("enforce_task_completion")]
    public bool EnforceTaskCompletion { get; set; } = true;

    [BsonElement("auto_create_job_order")]
    public bool AutoCreateJobOrder { get; set; }

    [BsonElement("require_material_issue")]
    public bool RequireMaterialIssue { get; set; }

    [BsonElement("capture_output")]
    public bool CaptureOutput { get; set; } = true;

    [BsonElement("require_qc")]
    public bool RequireQc { get; set; }

    /// <summary>Where the process applies: Manufacturing, Assembly, Testing, Packaging, Other.</summary>
    [BsonElement("applicability")]
    public List<string> Applicability { get; set; } = [];

    /// <summary>Free text when Applicability includes Other.</summary>
    [BsonElement("applicability_other")]
    public string? ApplicabilityOther { get; set; }

    [BsonElement("tags")]
    public List<string> Tags { get; set; } = [];

    [BsonElement("deleted_at")]
    public DateTime? DeletedAt { get; set; }
}

public static class ProcessMasterDefaults
{
    public const string AnyAsset = "Any Asset";
    public const string FirstVersion = "v1.0";

    public static readonly string[] Categories = ["Infrastructure", "Maintenance", "Production", "Quality", "Lifecycle"];

    public static readonly string[] OperationTypes = ["Setup", "Maintenance", "Operation", "Inspection", "Disposal"];

    public static readonly string[] LinkedAssetTypes = [AnyAsset, "Equipment", "System", "Device", "Line"];

    public const string NonRecurring = "Non-Recurring";

    public static readonly string[] Recurrences = [NonRecurring, "Daily", "Weekly", "Monthly", "Yearly"];

    public static readonly string[] Applicability = ["Manufacturing", "Assembly", "Testing", "Packaging", "Other"];

    public static string? NormalizeRecurrence(string? value)
    {
        var text = value?.Trim();
        if (string.Equals(text, "None", StringComparison.OrdinalIgnoreCase) || string.Equals(text?.Replace(" ", "-"), NonRecurring, StringComparison.OrdinalIgnoreCase))
        {
            return NonRecurring;
        }

        return Recurrences.FirstOrDefault(r => string.Equals(r, text, StringComparison.OrdinalIgnoreCase));
    }

    public static string? NormalizeApplicability(string? value) =>
        Applicability.FirstOrDefault(a => string.Equals(a, value?.Trim(), StringComparison.OrdinalIgnoreCase));
}
