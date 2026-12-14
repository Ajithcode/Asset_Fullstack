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

    [BsonElement("deleted_at")]
    public DateTime? DeletedAt { get; set; }
}

public static class ProcessMasterDefaults
{
    public const string AnyAsset = "Any Asset";
    public const string FirstVersion = "v1.0";

    public static readonly string[] Categories = ["Infrastructure", "Maintenance", "Production", "Quality", "Lifecycle"];

    public static readonly string[] OperationTypes = ["Setup", "Maintenance", "Operation", "Inspection", "Disposal"];
}
