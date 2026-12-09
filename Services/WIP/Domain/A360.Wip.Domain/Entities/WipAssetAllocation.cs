using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Wip.Domain.Entities;

/// <summary>
/// An asset given to a job or project for a period. While Active and overlapping, the asset is in use by
/// WIP / Operations: Movement &amp; Custody treats it as unavailable. Released ends it (status in BaseEntity.Status).
/// </summary>
[BsonIgnoreExtraElements]
public class WipAssetAllocation : BaseEntity
{
    [BsonElement("allocation_number")]
    public string AllocationNumber { get; set; } = null!;

    /// <summary>The asset (registration id or tag), as the other WIP records name it.</summary>
    [BsonElement("asset_id")]
    public string AssetId { get; set; } = null!;

    [BsonElement("asset_name")]
    public string? AssetName { get; set; }

    /// <summary>JobMaster.JobId.</summary>
    [BsonElement("job_id")]
    public string? JobId { get; set; }

    /// <summary>Project.ProjectCode.</summary>
    [BsonElement("project_id")]
    public string? ProjectId { get; set; }

    /// <summary>A Maintenance work order the asset works on, if any (reference only).</summary>
    [BsonElement("work_order_ref")]
    public string? WorkOrderRef { get; set; }

    [BsonElement("purpose")]
    public string? Purpose { get; set; }

    [BsonElement("allocated_from")]
    public DateTime AllocatedFrom { get; set; }

    /// <summary>Null: until released.</summary>
    [BsonElement("allocated_to")]
    public DateTime? AllocatedTo { get; set; }

    [BsonElement("released_at")]
    public DateTime? ReleasedAt { get; set; }

    [BsonElement("released_by")]
    public string? ReleasedBy { get; set; }

    [BsonElement("release_remarks")]
    public string? ReleaseRemarks { get; set; }
}

public static class WipAllocationStatus
{
    public const string Active = "Active";
    public const string Released = "Released";
}
