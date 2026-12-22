using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.Wip.Domain.Entities;

/// <summary>
/// A reservation of a resource (person / equipment / tool / facility) for a job or stage (resource_allocations).
/// Planned window, actual usage and idle time; overlaps with other allocations of the same resource are conflicts.
/// </summary>
[BsonIgnoreExtraElements]
public class ResourceAllocation : BaseEntity
{
    [BsonElement("resource_master_id")]
    public string ResourceMasterId { get; set; } = null!;

    [BsonElement("resource_name")]
    public string? ResourceName { get; set; }

    [BsonElement("resource_kind")]
    public string? ResourceKind { get; set; }

    [BsonElement("job_order_id")]
    public string JobOrderId { get; set; } = null!;

    [BsonElement("job_order_no")]
    public string? JobOrderNo { get; set; }

    [BsonElement("stage_no")]
    public int? StageNo { get; set; }

    /// <summary>Task / stage the resource works on (shown in the resource's Current Allocation table).</summary>
    [BsonElement("task_name")]
    public string? TaskName { get; set; }

    /// <summary>Share of the resource's time given to this job, 1–100 (default 100).</summary>
    [BsonElement("allocation_percent")]
    public double AllocationPercent { get; set; } = 100;

    [BsonElement("planned_start")]
    public DateTime PlannedStart { get; set; }

    [BsonElement("planned_end")]
    public DateTime PlannedEnd { get; set; }

    [BsonElement("actual_start")]
    public DateTime? ActualStart { get; set; }

    [BsonElement("actual_end")]
    public DateTime? ActualEnd { get; set; }

    [BsonElement("productive_hours")]
    public double? ProductiveHours { get; set; }

    [BsonElement("idle_hours")]
    public double? IdleHours { get; set; }

    [BsonElement("hourly_cost")]
    public double? HourlyCost { get; set; }

    [BsonElement("substitute_for_id")]
    public string? SubstituteForId { get; set; }

    [BsonElement("substitution_reason")]
    public string? SubstitutionReason { get; set; }

    [BsonElement("conflict_override_reason")]
    public string? ConflictOverrideReason { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }
}

public static class AllocationStatuses
{
    public const string Planned = "Planned";
    public const string Active = "Active";
    public const string Released = "Released";
    public const string Cancelled = "Cancelled";

    public static readonly string[] Open = [Planned, Active];
}

/// <summary>
/// A production / output posting (production_outputs). Total, good, reject, rework and scrap are captured separately;
/// reject is never derived as planned − actual. Machine times are optional and only then enable OEE.
/// </summary>
[BsonIgnoreExtraElements]
public class ProductionOutput : BaseEntity
{
    [BsonElement("production_no")]
    public string ProductionNo { get; set; } = null!;

    [BsonElement("job_order_id")]
    public string JobOrderId { get; set; } = null!;

    [BsonElement("job_order_no")]
    public string? JobOrderNo { get; set; }

    [BsonElement("process_code")]
    public string? ProcessCode { get; set; }

    [BsonElement("stage_no")]
    public int? StageNo { get; set; }

    [BsonElement("product_code")]
    public string? ProductCode { get; set; }

    [BsonElement("product_name")]
    public string? ProductName { get; set; }

    [BsonElement("batch_no")]
    public string? BatchNo { get; set; }

    [BsonElement("uom")]
    public string? Uom { get; set; }

    [BsonElement("work_center_id")]
    public string? WorkCenterId { get; set; }

    [BsonElement("production_line")]
    public string? ProductionLine { get; set; }

    [BsonElement("machine_id")]
    public string? MachineId { get; set; }

    [BsonElement("shift")]
    public string? Shift { get; set; }

    [BsonElement("operator")]
    public string? Operator { get; set; }

    [BsonElement("planned_quantity")]
    public double? PlannedQuantity { get; set; }

    [BsonElement("total_quantity")]
    public double TotalQuantity { get; set; }

    [BsonElement("good_quantity")]
    public double GoodQuantity { get; set; }

    [BsonElement("reject_quantity")]
    public double RejectQuantity { get; set; }

    [BsonElement("rework_quantity")]
    public double ReworkQuantity { get; set; }

    [BsonElement("scrap_quantity")]
    public double ScrapQuantity { get; set; }

    /// <summary>Units that passed without any rework (First Pass Yield numerator).</summary>
    [BsonElement("first_pass_quantity")]
    public double? FirstPassQuantity { get; set; }

    [BsonElement("reject_reasons")]
    public List<string> RejectReasons { get; set; } = [];

    [BsonElement("ideal_cycle_time_seconds")]
    public double? IdealCycleTimeSeconds { get; set; }

    [BsonElement("planned_production_minutes")]
    public double? PlannedProductionMinutes { get; set; }

    [BsonElement("run_time_minutes")]
    public double? RunTimeMinutes { get; set; }

    [BsonElement("downtime_minutes")]
    public double? DowntimeMinutes { get; set; }

    [BsonElement("start_time")]
    public DateTime? StartTime { get; set; }

    [BsonElement("end_time")]
    public DateTime? EndTime { get; set; }

    /// <summary>FE / FD (PLC counter) / EXT (MES).</summary>
    [BsonElement("source")]
    public string? Source { get; set; }

    [BsonElement("device_event_id")]
    public string? DeviceEventId { get; set; }

    /// <summary>Pending, Posted, Rejected (external posting to ERP / MES).</summary>
    [BsonElement("posting_status")]
    public string? PostingStatus { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }
}

/// <summary>
/// One running SLA clock (sla_instances): a job, stage, queue, dwell, material-supply or issue SLA applied to a record.
/// </summary>
[BsonIgnoreExtraElements]
public class SlaInstance : BaseEntity
{
    [BsonElement("sla_master_id")]
    public string? SlaMasterId { get; set; }

    [BsonElement("sla_name")]
    public string? SlaName { get; set; }

    [BsonElement("sla_type")]
    public string SlaType { get; set; } = WipSlaTypes.JobCompletion;

    [BsonElement("job_order_id")]
    public string? JobOrderId { get; set; }

    [BsonElement("job_order_no")]
    public string? JobOrderNo { get; set; }

    [BsonElement("stage_no")]
    public int? StageNo { get; set; }

    [BsonElement("subject_ref")]
    public string? SubjectRef { get; set; }

    [BsonElement("target_minutes")]
    public double TargetMinutes { get; set; }

    [BsonElement("warning_threshold_percent")]
    public double WarningThresholdPercent { get; set; } = 80;

    [BsonElement("started_at")]
    public DateTime StartedAt { get; set; }

    [BsonElement("stopped_at")]
    public DateTime? StoppedAt { get; set; }

    [BsonElement("paused_minutes")]
    public double PausedMinutes { get; set; }

    [BsonElement("paused_at")]
    public DateTime? PausedAt { get; set; }

    [BsonElement("elapsed_minutes")]
    public double ElapsedMinutes { get; set; }

    [BsonElement("remaining_minutes")]
    public double RemainingMinutes { get; set; }

    [BsonElement("breach_minutes")]
    public double BreachMinutes { get; set; }

    /// <summary>Running, Warning, Breached, Met, MissedClosed, Excluded.</summary>
    [BsonElement("sla_state")]
    public string SlaState { get; set; } = "Running";

    [BsonElement("exclusion_reason")]
    public string? ExclusionReason { get; set; }

    [BsonElement("last_evaluated_at")]
    public DateTime? LastEvaluatedAt { get; set; }
}

public static class WipSlaTypes
{
    public const string JobCompletion = "JobCompletion";
    public const string Stage = "Stage";
    public const string Queue = "Queue";
    public const string Dwell = "Dwell";
    public const string MaterialSupply = "MaterialSupply";
    public const string IssueResolution = "IssueResolution";
    public const string Response = "Response";

    public static readonly string[] All = [JobCompletion, Stage, Queue, Dwell, MaterialSupply, IssueResolution, Response];

    public static string? Normalize(string? value) =>
        All.FirstOrDefault(s => string.Equals(s, value?.Trim().Replace(" ", ""), StringComparison.OrdinalIgnoreCase));
}
