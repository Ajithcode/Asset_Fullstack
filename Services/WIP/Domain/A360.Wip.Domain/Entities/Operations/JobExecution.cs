using A360.Domain.Entities;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.Wip.Domain.Entities;

/// <summary>
/// Full Job Order lifecycle (job_masters.lifecycle_status). The coarse <c>status</c> field that Report Analytics reads
/// (Not Started / In Progress / On Hold / Completed / Cancelled) is always derived from it with <see cref="ToAnalyticsStatus"/>.
/// Overdue and At Risk are schedule-health flags, never lifecycle states.
/// </summary>
public static class JobLifecycle
{
    public const string Draft = "Draft";
    public const string PendingApproval = "Pending Approval";
    public const string Released = "Released";
    public const string Scheduled = "Scheduled";
    public const string ReadyToStart = "Ready to Start";
    public const string InProgress = "In Progress";
    public const string PendingVerification = "Pending Verification";
    public const string Completed = "Completed";
    public const string Closed = "Closed";
    public const string OnHold = "On Hold";
    public const string Blocked = "Blocked";
    public const string Rework = "Rework";
    public const string Cancelled = "Cancelled";

    public static readonly string[] All =
        [Draft, PendingApproval, Released, Scheduled, ReadyToStart, InProgress, PendingVerification, Completed, Closed, OnHold, Blocked, Rework, Cancelled];

    /// <summary>States in which stage / task instances exist (the order has been released).</summary>
    public static readonly string[] ReleasedStates =
        [Released, Scheduled, ReadyToStart, InProgress, PendingVerification, Completed, Closed, OnHold, Blocked, Rework];

    /// <summary>States in which work may be executed on the shop floor.</summary>
    public static readonly string[] Executable = [ReadyToStart, InProgress, Rework];

    public static readonly string[] Terminal = [Closed, Cancelled];

    /// <summary>States that need a reason.</summary>
    public static readonly string[] NeedsReason = [OnHold, Blocked, Cancelled, Rework];

    private static readonly Dictionary<string, string[]> Moves = new()
    {
        [Draft] = [PendingApproval, Released, Cancelled],
        [PendingApproval] = [Released, Draft, Cancelled],
        [Released] = [Scheduled, ReadyToStart, OnHold, Blocked, Cancelled],
        [Scheduled] = [ReadyToStart, Released, OnHold, Blocked, Cancelled],
        [ReadyToStart] = [InProgress, Scheduled, OnHold, Blocked, Cancelled],
        [InProgress] = [PendingVerification, Completed, OnHold, Blocked, Rework, Cancelled],
        [PendingVerification] = [Completed, Rework, InProgress, OnHold, Blocked],
        [Rework] = [InProgress, PendingVerification, OnHold, Blocked, Cancelled],
        [OnHold] = [], // back to the state it was held from (see CanMove), or Cancelled
        [Blocked] = [], // same as On Hold
        [Completed] = [Closed, InProgress], // close, or reopen
        [Closed] = [],
        [Cancelled] = [Draft] // restore
    };

    public static string? Normalize(string? value)
    {
        var text = value?.Trim().Replace("_", " ").Replace("-", " ");
        return All.FirstOrDefault(s => string.Equals(s, text, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.Replace(" ", string.Empty), text?.Replace(" ", string.Empty), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Whether an order may move from one state to another. On Hold / Blocked may only return to the state they
    /// interrupted (<paramref name="resumeTo"/>) or be cancelled.
    /// </summary>
    public static bool CanMove(string from, string to, string? resumeTo = null)
    {
        if (from is OnHold or Blocked)
        {
            return to == Cancelled || to == (resumeTo ?? InProgress) || (from == Blocked && to == OnHold) || (from == OnHold && to == Blocked);
        }

        return Moves.TryGetValue(from, out var allowed) && allowed.Contains(to);
    }

    public static IReadOnlyList<string> NextStates(string from, string? resumeTo = null) =>
        All.Where(to => to != from && CanMove(from, to, resumeTo)).ToList();

    /// <summary>The coarse status Report Analytics understands.</summary>
    public static string ToAnalyticsStatus(string lifecycle) => lifecycle switch
    {
        InProgress or PendingVerification or Rework => JobOrderStatuses.InProgress,
        OnHold or Blocked => JobOrderStatuses.OnHold,
        Completed or Closed => JobOrderStatuses.Completed,
        Cancelled => JobOrderStatuses.Cancelled,
        _ => JobOrderStatuses.NotStarted
    };

    /// <summary>Lifecycle state for orders written before lifecycle_status existed.</summary>
    public static string FromAnalyticsStatus(string? status) => JobOrderStatuses.Normalize(status) switch
    {
        JobOrderStatuses.InProgress => InProgress,
        JobOrderStatuses.OnHold => OnHold,
        JobOrderStatuses.Completed => Completed,
        JobOrderStatuses.Cancelled => Cancelled,
        _ => Draft
    };
}

public static class ScheduleHealth
{
    public const string OnTrack = "On Track";
    public const string AtRisk = "At Risk";
    public const string Overdue = "Overdue";
    public const string Done = "Done";

    public static readonly string[] All = [OnTrack, AtRisk, Overdue];
}

/// <summary>How a Job Order's progress is calculated (configured on the Job Master).</summary>
public static class ProgressMethods
{
    public const string WeightedStages = "WeightedStages";
    public const string Quantity = "Quantity";
    public const string Tasks = "Tasks";
    public const string Manual = "Manual";

    public static readonly string[] All = [WeightedStages, Quantity, Tasks, Manual];

    public static string? Normalize(string? value) =>
        All.FirstOrDefault(s => string.Equals(s, value?.Trim().Replace(" ", ""), StringComparison.OrdinalIgnoreCase));
}

public static class JobCreationTriggers
{
    public const string Manual = "Manual";
    public const string Scheduled = "Scheduled";
    public const string ErpMes = "ERP/MES";
    public const string DeviceEvent = "DeviceEvent";

    public static readonly string[] All = [Manual, Scheduled, ErpMes, DeviceEvent];

    public static string? Normalize(string? value) =>
        All.FirstOrDefault(s => string.Equals(s.Replace("/", ""), value?.Trim().Replace("/", "").Replace(" ", ""), StringComparison.OrdinalIgnoreCase));
}

public static class StageStatuses
{
    public const string Pending = "Pending";
    public const string Queued = "Queued";        // physically arrived, not started
    public const string InProgress = "In Progress";
    public const string Completed = "Completed";
    public const string Failed = "Failed";
    public const string Rework = "Rework";
    public const string Skipped = "Skipped";
    public const string OnHold = "On Hold";

    public static readonly string[] All = [Pending, Queued, InProgress, Completed, Failed, Rework, Skipped, OnHold];
    public static readonly string[] Done = [Completed, Skipped];
}

/// <summary>Where a piece of data came from: FE frontend, BE backend, FD field device, CM cross-module, EXT external system.</summary>
public static class EventSources
{
    public const string Frontend = "FE";
    public const string Backend = "BE";
    public const string FieldDevice = "FD";
    public const string CrossModule = "CM";
    public const string External = "EXT";

    public static readonly string[] All = [Frontend, Backend, FieldDevice, CrossModule, External];

    public static string Normalize(string? value) =>
        All.FirstOrDefault(s => string.Equals(s, value?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Frontend;
}

/// <summary>
/// The execution of one process stage for one Job Order (job_stage_instances). Created on release from the pinned
/// process version; never shared between orders.
/// </summary>
[BsonIgnoreExtraElements]
public class JobStageInstance : BaseEntity
{
    [BsonElement("job_order_id")]
    public string JobOrderId { get; set; } = null!;

    [BsonElement("job_order_no")]
    public string JobOrderNo { get; set; } = null!;

    [BsonElement("process_version_id")]
    public string? ProcessVersionId { get; set; }

    [BsonElement("stage_no")]
    public int StageNo { get; set; }

    [BsonElement("stage_name")]
    public string StageName { get; set; } = null!;

    [BsonElement("stage_type")]
    public string StageType { get; set; } = ProcessStageTypes.Operation;

    [BsonElement("sequence")]
    public int Sequence { get; set; }

    [BsonElement("weight")]
    public double Weight { get; set; }

    [BsonElement("depends_on")]
    public List<int> DependsOn { get; set; } = [];

    [BsonElement("work_center_id")]
    public string? WorkCenterId { get; set; }

    [BsonElement("station_id")]
    public string? StationId { get; set; }

    [BsonElement("planned_duration_minutes")]
    public int PlannedDurationMinutes { get; set; }

    [BsonElement("planned_start")]
    public DateTime? PlannedStart { get; set; }

    [BsonElement("planned_end")]
    public DateTime? PlannedEnd { get; set; }

    [BsonElement("arrived_at")]
    public DateTime? ArrivedAt { get; set; }

    [BsonElement("actual_start")]
    public DateTime? ActualStart { get; set; }

    [BsonElement("actual_end")]
    public DateTime? ActualEnd { get; set; }

    [BsonElement("assigned_to")]
    public string? AssignedTo { get; set; }

    [BsonElement("assigned_resource_ids")]
    public List<string> AssignedResourceIds { get; set; } = [];

    /// <summary>0–100; quantity- or task-driven.</summary>
    [BsonElement("completion_percentage")]
    public double CompletionPercentage { get; set; }

    [BsonElement("good_quantity")]
    public double GoodQuantity { get; set; }

    [BsonElement("reject_quantity")]
    public double RejectQuantity { get; set; }

    [BsonElement("rework_count")]
    public int ReworkCount { get; set; }

    [BsonElement("result")]
    public string? Result { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    /// <summary>Copy of the stage definition (routing, dwell limits, tasks, permits, device rules) as released.</summary>
    [BsonElement("definition")]
    public RoutedStage Definition { get; set; } = new();
}

/// <summary>The execution of one task within a stage instance for one Job Order (job_task_instances).</summary>
[BsonIgnoreExtraElements]
public class JobTaskInstance : BaseEntity
{
    [BsonElement("job_order_id")]
    public string JobOrderId { get; set; } = null!;

    [BsonElement("stage_instance_id")]
    public string? StageInstanceId { get; set; }

    [BsonElement("stage_no")]
    public int StageNo { get; set; }

    [BsonElement("sequence")]
    public int Sequence { get; set; }

    [BsonElement("task_master_id")]
    public string? TaskMasterId { get; set; }

    [BsonElement("task_name")]
    public string TaskName { get; set; } = null!;

    [BsonElement("is_mandatory")]
    public bool IsMandatory { get; set; } = true;

    [BsonElement("execution_method")]
    public string ExecutionMethod { get; set; } = "ManualConfirmation";

    [BsonElement("requires_evidence")]
    public bool RequiresEvidence { get; set; }

    [BsonElement("estimated_duration_minutes")]
    public int? EstimatedDurationMinutes { get; set; }

    [BsonElement("assigned_to")]
    public string? AssignedTo { get; set; }

    [BsonElement("started_at")]
    public DateTime? StartedAt { get; set; }

    [BsonElement("completed_at")]
    public DateTime? CompletedAt { get; set; }

    [BsonElement("completed_by")]
    public string? CompletedBy { get; set; }

    [BsonElement("completion_source")]
    public string? CompletionSource { get; set; }

    [BsonElement("evidence_urls")]
    public List<string> EvidenceUrls { get; set; } = [];

    [BsonElement("result")]
    public string? Result { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }
}

/// <summary>
/// One state change of a job, stage, task, item or output (job_execution_events). The Progress Log is read from here.
/// Device-driven changes keep the original device event id so wrong transitions can be traced back.
/// </summary>
[BsonIgnoreExtraElements]
public class JobExecutionEvent : BaseEntity
{
    [BsonElement("job_order_id")]
    public string? JobOrderId { get; set; }

    [BsonElement("job_order_no")]
    public string? JobOrderNo { get; set; }

    /// <summary>See <see cref="ExecutionEventTypes"/>.</summary>
    [BsonElement("event_type")]
    public string EventType { get; set; } = null!;

    [BsonElement("stage_no")]
    public int? StageNo { get; set; }

    [BsonElement("stage_name")]
    public string? StageName { get; set; }

    [BsonElement("task_instance_id")]
    public string? TaskInstanceId { get; set; }

    [BsonElement("wip_item_id")]
    public string? WipItemId { get; set; }

    [BsonElement("from_state")]
    public string? FromState { get; set; }

    [BsonElement("to_state")]
    public string? ToState { get; set; }

    [BsonElement("previous_progress")]
    public double? PreviousProgress { get; set; }

    [BsonElement("new_progress")]
    public double? NewProgress { get; set; }

    [BsonElement("quantity")]
    public double? Quantity { get; set; }

    /// <summary>FE / BE / FD / CM / EXT.</summary>
    [BsonElement("source")]
    public string Source { get; set; } = EventSources.Frontend;

    [BsonElement("device_id")]
    public string? DeviceId { get; set; }

    [BsonElement("device_event_id")]
    public string? DeviceEventId { get; set; }

    [BsonElement("station_id")]
    public string? StationId { get; set; }

    /// <summary>When it happened (device / user clock).</summary>
    [BsonElement("event_time")]
    public DateTime EventTime { get; set; }

    /// <summary>When the backend received it.</summary>
    [BsonElement("received_time")]
    public DateTime ReceivedTime { get; set; }

    [BsonElement("performed_by")]
    public string? PerformedBy { get; set; }

    [BsonElement("reason")]
    public string? Reason { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    [BsonElement("evidence_urls")]
    public List<string> EvidenceUrls { get; set; } = [];

    [BsonElement("data")]
    public BsonDocument? Data { get; set; }
}

public static class ExecutionEventTypes
{
    public const string JobCreated = "JobCreated";
    public const string JobTransition = "JobTransition";
    public const string JobReleased = "JobReleased";
    public const string StageArrived = "StageArrived";
    public const string StageStarted = "StageStarted";
    public const string StageCompleted = "StageCompleted";
    public const string StageFailed = "StageFailed";
    public const string StageOverride = "StageOverride";
    public const string TaskCompleted = "TaskCompleted";
    public const string TaskReopened = "TaskReopened";
    public const string ProgressUpdated = "ProgressUpdated";
    public const string ProgressOverride = "ProgressOverride";
    public const string OutputRecorded = "OutputRecorded";
    public const string MaterialConsumed = "MaterialConsumed";
    public const string ItemScanned = "ItemScanned";
    public const string ItemLinked = "ItemLinked";
    public const string ItemUnlinked = "ItemUnlinked";
    public const string ItemMoved = "ItemMoved";
    public const string IssueReported = "IssueReported";
    public const string RoutingException = "RoutingException";
    public const string PermitCheck = "PermitCheck";
}
