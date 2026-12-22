
using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Wip.Domain.Entities;

public class IssueMaster : BaseEntity
{
    [BsonElement("issue_id")]
    public string IssueId { get; set; } = null!;

    [BsonElement("asset_id")]
    public string? AssetId { get; set; }

    [BsonElement("asset_name")]
    public string? AssetName { get; set; }

    [BsonElement("job_id")]
    public string? JobId { get; set; }

    [BsonElement("task_id")]
    public string? TaskId { get; set; }

    [BsonElement("issue_type")]
    public string? IssueType { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("reported_by")]
    public string? ReportedBy { get; set; }

    [BsonElement("reported_date")]
    public DateTime? ReportedDate { get; set; }

    [BsonElement("severity")]
    public string? Severity { get; set; }

    [BsonElement("resolution_remarks")]
    public string? ResolutionRemarks { get; set; }

    [BsonElement("closed_date")]
    public DateTime? ClosedDate { get; set; }

    // ---- Operational issue & delay detail ----

    [BsonElement("title")]
    public string? Title { get; set; }

    [BsonElement("job_order_id")]
    public string? JobOrderId { get; set; }

    [BsonElement("stage_no")]
    public int? StageNo { get; set; }

    [BsonElement("location_id")]
    public string? LocationId { get; set; }

    [BsonElement("station_id")]
    public string? StationId { get; set; }

    [BsonElement("priority")]
    public string? Priority { get; set; }

    /// <summary>Manual, IoT, Maintenance, Inventory, Inspection, People, Plc, Sla, Routing.</summary>
    [BsonElement("issue_source")]
    public string? IssueSource { get; set; }

    [BsonElement("source_ref")]
    public string? SourceRef { get; set; }

    [BsonElement("detected_at")]
    public DateTime? DetectedAt { get; set; }

    /// <summary>A delay is the schedule impact of an issue: start / end of the lost time.</summary>
    [BsonElement("delay_start")]
    public DateTime? DelayStart { get; set; }

    [BsonElement("delay_end")]
    public DateTime? DelayEnd { get; set; }

    [BsonElement("estimated_delay_minutes")]
    public double? EstimatedDelayMinutes { get; set; }

    [BsonElement("actual_delay_minutes")]
    public double? ActualDelayMinutes { get; set; }

    [BsonElement("assigned_owner")]
    public string? AssignedOwner { get; set; }

    [BsonElement("root_cause_category")]
    public string? RootCauseCategory { get; set; }

    [BsonElement("root_cause")]
    public string? RootCause { get; set; }

    [BsonElement("corrective_action")]
    public string? CorrectiveAction { get; set; }

    [BsonElement("maintenance_work_order_id")]
    public string? MaintenanceWorkOrderId { get; set; }

    [BsonElement("inspection_finding_id")]
    public string? InspectionFindingId { get; set; }

    [BsonElement("material_shortage_item")]
    public string? MaterialShortageItem { get; set; }

    [BsonElement("affected_quantity")]
    public double? AffectedQuantity { get; set; }

    [BsonElement("cost_impact")]
    public double? CostImpact { get; set; }

    [BsonElement("evidence_urls")]
    public List<string> EvidenceUrls { get; set; } = [];

    [BsonElement("resolution_verified_by")]
    public string? ResolutionVerifiedBy { get; set; }

    [BsonElement("due_at")]
    public DateTime? DueAt { get; set; }

    [BsonElement("reopen_history")]
    public List<IssueReopenEntry> ReopenHistory { get; set; } = [];

    /// <summary>De-duplication key for automatically raised issues (e.g. dwell:JO-1:3:TRL-45).</summary>
    [BsonElement("dedup_key")]
    public string? DedupKey { get; set; }

    // ---- Issues & Delays screen ----
    [BsonElement("production_impact")]
    public string? ProductionImpact { get; set; }

    [BsonElement("revised_completion")]
    public DateTime? RevisedCompletion { get; set; }

    [BsonElement("action_items")]
    public List<IssueActionItem> ActionItems { get; set; } = [];

    [BsonElement("updates")]
    public List<IssueUpdate> Updates { get; set; } = [];

    [BsonElement("attachments")]
    public List<string> Attachments { get; set; } = [];

    /// <summary>WIP item the issue was raised against (WIP Queue &amp; Aging "Raise issue").</summary>
    [BsonElement("wip_item_id")]
    public string? WipItemId { get; set; }

    [BsonElement("carrier_id")]
    public string? CarrierId { get; set; }
}

public class IssueReopenEntry
{
    [BsonElement("reopened_at")]
    public DateTime ReopenedAt { get; set; }

    [BsonElement("reopened_by")]
    public string? ReopenedBy { get; set; }

    [BsonElement("reason")]
    public string? Reason { get; set; }
}

public static class IssueStatuses
{
    public const string Open = "Open";
    public const string Assigned = "Assigned";
    public const string InProgress = "In Progress";
    public const string Resolved = "Resolved";
    public const string Closed = "Closed";

    public static readonly string[] Done = [Resolved, Closed];
}
