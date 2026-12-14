using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.Wip.Domain.Entities;

/// <summary>
/// An immutable snapshot of a process's routing (process_versions), taken from Process Master + Process Stage / Routing
/// when an order is released and the stages changed since the last snapshot. Job Orders pin one of these, so later
/// edits to the stages never change orders already running.
/// </summary>
[BsonIgnoreExtraElements]
public class ProcessVersion : BaseEntity
{
    [BsonElement("process_id")]
    public string ProcessId { get; set; } = null!;

    [BsonElement("process_code")]
    public string ProcessCode { get; set; } = null!;

    [BsonElement("process_name")]
    public string ProcessName { get; set; } = null!;

    [BsonElement("version")]
    public int Version { get; set; }

    [BsonElement("allow_parallel")]
    public bool AllowParallel { get; set; }

    [BsonElement("estimated_duration_minutes")]
    public int EstimatedDurationMinutes { get; set; }

    [BsonElement("sla_target_minutes")]
    public int SlaTargetMinutes { get; set; }

    [BsonElement("stages")]
    public List<RoutedStage> Stages { get; set; } = [];

    [BsonElement("notes")]
    public string? Notes { get; set; }

    /// <summary>The process's version label at snapshot time (e.g. "v2.1").</summary>
    [BsonElement("version_label")]
    public string? VersionLabel { get; set; }

    /// <summary>Hash of the routed stages; a new snapshot is only taken when it changes.</summary>
    [BsonElement("fingerprint")]
    public string? Fingerprint { get; set; }
}

public class ProcessVersionEntry
{
    [BsonElement("version")]
    public int Version { get; set; }

    [BsonElement("action")]
    public string Action { get; set; } = null!;

    [BsonElement("changed_by")]
    public string? ChangedBy { get; set; }

    [BsonElement("changed_at")]
    public DateTime ChangedAt { get; set; }

    [BsonElement("notes")]
    public string? Notes { get; set; }
}

/// <summary>One stage of a pinned process version: the Process Stage as released, with its routing resolved to stage numbers.</summary>
public class RoutedStage
{
    /// <summary>Unique within the process; routing refers to stages by this number.</summary>
    [BsonElement("stage_no")]
    public int StageNo { get; set; }

    [BsonElement("stage_name")]
    public string StageName { get; set; } = null!;

    /// <summary>See <see cref="ProcessStageTypes"/>.</summary>
    [BsonElement("stage_type")]
    public string StageType { get; set; } = ProcessStageTypes.Operation;

    [BsonElement("sequence")]
    public int Sequence { get; set; }

    [BsonElement("planned_duration_minutes")]
    public int PlannedDurationMinutes { get; set; }

    /// <summary>Weight in the Weighted Stages progress method; blank weights share the remainder equally.</summary>
    [BsonElement("weight")]
    public double? Weight { get; set; }

    [BsonElement("entry_criteria")]
    public string? EntryCriteria { get; set; }

    [BsonElement("exit_criteria")]
    public string? ExitCriteria { get; set; }

    /// <summary>Automatic, Manual or Conditional.</summary>
    [BsonElement("routing_type")]
    public string RoutingType { get; set; } = ProcessRoutingTypes.Manual;

    /// <summary>Next stage on pass / normal completion. Null = the next stage by sequence (or the end).</summary>
    [BsonElement("next_stage_on_pass")]
    public int? NextStageOnPass { get; set; }

    /// <summary>What happens on failure / rejection: RouteToStage, Hold or Scrap. Mandatory for quality stages.</summary>
    [BsonElement("fail_action")]
    public string? FailAction { get; set; }

    [BsonElement("next_stage_on_fail")]
    public int? NextStageOnFail { get; set; }

    /// <summary>Stages that must complete first. Empty = the previous stage by sequence. Stages sharing prerequisites run in parallel.</summary>
    [BsonElement("depends_on")]
    public List<int> DependsOn { get; set; } = [];

    [BsonElement("work_center_id")]
    public string? WorkCenterId { get; set; }

    [BsonElement("station_id")]
    public string? StationId { get; set; }

    /// <summary>Tracking – geofence / zone id where the item is expected to arrive for this stage.</summary>
    [BsonElement("expected_entry_zone_id")]
    public string? ExpectedEntryZoneId { get; set; }

    [BsonElement("expected_exit_zone_id")]
    public string? ExpectedExitZoneId { get; set; }

    [BsonElement("tasks")]
    public List<RoutedStageTask> Tasks { get; set; } = [];

    [BsonElement("required_skills")]
    public List<string> RequiredSkills { get; set; } = [];

    [BsonElement("required_materials")]
    public List<JobTemplateMaterial> RequiredMaterials { get; set; } = [];

    [BsonElement("required_permit_types")]
    public List<string> RequiredPermitTypes { get; set; } = [];

    [BsonElement("capacity")]
    public int? Capacity { get; set; }

    [BsonElement("min_dwell_minutes")]
    public int? MinDwellMinutes { get; set; }

    [BsonElement("max_dwell_minutes")]
    public int? MaxDwellMinutes { get; set; }

    /// <summary>Maximum queue wait before processing starts (Queue SLA).</summary>
    [BsonElement("max_queue_minutes")]
    public int? MaxQueueMinutes { get; set; }

    [BsonElement("sla_minutes")]
    public int? SlaMinutes { get; set; }

    [BsonElement("rework_limit")]
    public int? ReworkLimit { get; set; }

    [BsonElement("requires_evidence")]
    public bool RequiresEvidence { get; set; }

    [BsonElement("override_requires_approval")]
    public bool OverrideRequiresApproval { get; set; } = true;

    /// <summary>Normalized device event types allowed to start this stage (e.g. ZoneEnter does NOT start work by default).</summary>
    [BsonElement("start_on_events")]
    public List<string> StartOnEvents { get; set; } = [];

    /// <summary>Normalized device event types allowed to complete this stage (e.g. MachineCycleComplete, TestPass).</summary>
    [BsonElement("complete_on_events")]
    public List<string> CompleteOnEvents { get; set; } = [];
}

public class RoutedStageTask
{
    [BsonElement("sequence")]
    public int Sequence { get; set; }

    [BsonElement("task_master_id")]
    public string? TaskMasterId { get; set; }

    [BsonElement("task_name")]
    public string TaskName { get; set; } = null!;

    [BsonElement("is_mandatory")]
    public bool IsMandatory { get; set; } = true;

    [BsonElement("estimated_duration_minutes")]
    public int? EstimatedDurationMinutes { get; set; }

    /// <summary>ManualConfirmation, Checklist, BarcodeScan, RfidDetection, IotEvent, MachineSignal, ExternalApi.</summary>
    [BsonElement("execution_method")]
    public string ExecutionMethod { get; set; } = "ManualConfirmation";

    [BsonElement("checklist_master_id")]
    public string? ChecklistMasterId { get; set; }

    [BsonElement("requires_evidence")]
    public bool RequiresEvidence { get; set; }
}

public static class ProcessStatuses
{
    public const string Draft = "Draft";
    public const string Published = "Published";
    public const string Retired = "Retired";

    public static readonly string[] All = [Draft, Published, Retired];

    public static string? Normalize(string? value) =>
        All.FirstOrDefault(s => string.Equals(s, value?.Trim(), StringComparison.OrdinalIgnoreCase));
}

public static class ProcessStageTypes
{
    public const string Operation = "Operation";
    public const string Inspection = "Inspection";
    public const string QualityGate = "Quality Gate";
    public const string Test = "Test";
    public const string Transport = "Transport";
    public const string Buffer = "Buffer";
    public const string Packing = "Packing";
    public const string Approval = "Approval";

    public static readonly string[] All = [Operation, Inspection, QualityGate, Test, Transport, Buffer, Packing, Approval];

    /// <summary>Stages that can fail and therefore must say where a failed item goes.</summary>
    public static readonly string[] Quality = [Inspection, QualityGate, Test];

    public static string? Normalize(string? value) =>
        All.FirstOrDefault(s => string.Equals(s.Replace(" ", ""), value?.Trim().Replace(" ", ""), StringComparison.OrdinalIgnoreCase));
}

public static class ProcessRoutingTypes
{
    public const string Automatic = "Automatic";
    public const string Manual = "Manual";
    public const string Conditional = "Conditional";

    public static readonly string[] All = [Automatic, Manual, Conditional];

    public static string? Normalize(string? value) =>
        All.FirstOrDefault(s => string.Equals(s, value?.Trim(), StringComparison.OrdinalIgnoreCase));
}

public static class StageFailActions
{
    public const string RouteToStage = "RouteToStage";
    public const string Hold = "Hold";
    public const string Scrap = "Scrap";

    public static readonly string[] All = [RouteToStage, Hold, Scrap];

    public static string? Normalize(string? value) =>
        All.FirstOrDefault(s => string.Equals(s, value?.Trim(), StringComparison.OrdinalIgnoreCase));
}
