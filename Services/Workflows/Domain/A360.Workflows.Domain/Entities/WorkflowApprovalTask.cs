
using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Workflows.Domain.Entities;

public class WorkflowApprovalTask : BaseEntity
{
    [BsonElement("workflow_name")]
    public string WorkflowName { get; set; } = null!;

    [BsonElement("asset_request")]
    public string? AssetRequest { get; set; }

    [BsonElement("requested_by")]
    public string? RequestedBy { get; set; }

    [BsonElement("assigned_to")]
    public string? AssignedTo { get; set; }

    [BsonElement("due_date")]
    public DateTime? DueDate { get; set; }

    [BsonElement("priority")]
    public string? Priority { get; set; }

    // Set for tasks raised by another module (PUT /by-source); one task per request and approval level.

    [BsonElement("source_module")]
    public string? SourceModule { get; set; }

    [BsonElement("source_type")]
    public string? SourceType { get; set; }

    [BsonElement("source_id")]
    public string? SourceId { get; set; }

    [BsonElement("source_number")]
    public string? SourceNumber { get; set; }

    [BsonElement("source_version")]
    public long? SourceVersion { get; set; }

    [BsonElement("source_link")]
    public string? SourceLink { get; set; }

    [BsonElement("level")]
    public int? Level { get; set; }

    /// <summary>The role that may decide this level (when no single user is named).</summary>
    [BsonElement("assigned_role")]
    public string? AssignedRole { get; set; }

    [BsonElement("decided_by")]
    public string? DecidedBy { get; set; }

    [BsonElement("decided_at")]
    public DateTime? DecidedAt { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }
}
