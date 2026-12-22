using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Wip.Domain.Entities;

/// <summary>
/// A Job Order (Instance): one run of a Job Master (Template) on an asset at a location.
/// Stored in job_masters with the field names the Report Analytics production dashboards read
/// (job_id = Job Order No., job_name, asset_id, location_id, priority, planned_start_date, planned_end_date,
/// actual_start_date, actual_end_date, progress_percentage, status), so every order counts as a production order there.
/// The template's tasks, resources, materials and permits are copied in at creation, so later template edits
/// do not change orders already raised.
/// </summary>
[BsonIgnoreExtraElements]
public class JobOrder : BaseEntity
{
    /// <summary>Job Order No., e.g. JO-000784.</summary>
    [BsonElement("job_id")]
    public string JobOrderNo { get; set; } = null!;

    [BsonElement("job_name")]
    public string JobName { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>Project.ProjectCode, when the job belongs to a project.</summary>
    [BsonElement("project_id")]
    public string? ProjectId { get; set; }

    // ---- Template (copied at creation) ----

    [BsonElement("template_id")]
    public string? TemplateId { get; set; }

    [BsonElement("template_code")]
    public string? TemplateCode { get; set; }

    [BsonElement("template_name")]
    public string? TemplateName { get; set; }

    [BsonElement("template_version")]
    public string? TemplateVersion { get; set; }

    [BsonElement("category")]
    public string? Category { get; set; }

    [BsonElement("operation_type")]
    public string? OperationType { get; set; }

    /// <summary>The template's Job Type (Standard, WIP, Service, Inspection); analytics reads it as work_type.</summary>
    [BsonElement("work_type")]
    public string? WorkType { get; set; }

    [BsonElement("estimated_duration_minutes")]
    public int EstimatedDurationMinutes { get; set; }

    [BsonElement("sla_target_minutes")]
    public int SlaTargetMinutes { get; set; }

    // ---- Where / what ----

    /// <summary>The first linked asset (e.g. CNC-00123); analytics links orders to assets through it.</summary>
    [BsonElement("asset_id")]
    public string? AssetId { get; set; }

    [BsonElement("linked_assets")]
    public List<string> LinkedAssets { get; set; } = [];

    /// <summary>The template's Linked Asset Type.</summary>
    [BsonElement("asset_category")]
    public string? AssetCategory { get; set; }

    [BsonElement("location_id")]
    public string? LocationId { get; set; }

    /// <summary>Location / Area as shown, e.g. Production Line A.</summary>
    [BsonElement("location_name")]
    public string? LocationName { get; set; }

    // ---- Planning / execution ----

    [BsonElement("priority")]
    public string Priority { get; set; } = "Medium";

    [BsonElement("planned_start_date")]
    public DateTime? PlannedStartDate { get; set; }

    /// <summary>Due Date.</summary>
    [BsonElement("planned_end_date")]
    public DateTime? PlannedEndDate { get; set; }

    [BsonElement("actual_start_date")]
    public DateTime? ActualStartDate { get; set; }

    [BsonElement("actual_end_date")]
    public DateTime? ActualEndDate { get; set; }

    [BsonElement("assigned_to")]
    public string? AssignedTo { get; set; }

    [BsonElement("supervisor_id")]
    public string? SupervisorId { get; set; }

    /// <summary>When AssignedTo was first set (server-owned).</summary>
    [BsonElement("assigned_at")]
    public DateTime? AssignedAt { get; set; }

    /// <summary>Team the order is assigned to, e.g. Production Team – A.</summary>
    [BsonElement("team")]
    public string? Team { get; set; }

    /// <summary>Supporting team / members, e.g. "3 Members".</summary>
    [BsonElement("supporting_team")]
    public string? SupportingTeam { get; set; }

    [BsonElement("tools")]
    public List<string> Tools { get; set; } = [];

    /// <summary>Display name of the linked asset (asset_id holds the code).</summary>
    [BsonElement("asset_name")]
    public string? AssetName { get; set; }

    /// <summary>Work order reference (e.g. WO-2025-0142) the job was raised against.</summary>
    [BsonElement("work_order_ref")]
    public string? WorkOrderRef { get; set; }

    /// <summary>Issue (IssueMaster.IssueId) the job was raised for.</summary>
    [BsonElement("linked_issue_id")]
    public string? LinkedIssueId { get; set; }

    [BsonElement("progress_percentage")]
    public double ProgressPercentage { get; set; }

    [BsonElement("hold_reason")]
    public string? HoldReason { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    // ---- Snapshot of the template's tabs ----

    [BsonElement("tasks")]
    public List<JobOrderTask> Tasks { get; set; } = [];

    [BsonElement("resources")]
    public List<JobTemplateResource> Resources { get; set; } = [];

    [BsonElement("materials")]
    public List<JobTemplateMaterial> Materials { get; set; } = [];

    [BsonElement("permits")]
    public List<JobTemplatePermit> Permits { get; set; } = [];

    [BsonElement("allow_ad_hoc_tasks")]
    public bool AllowAdHocTasks { get; set; }

    [BsonElement("status_history")]
    public List<JobOrderStatusEntry> StatusHistory { get; set; } = [];

    // ---- Lifecycle & routing (WIP / Operations execution) ----

    /// <summary>Full lifecycle (see <see cref="JobLifecycle"/>); <c>status</c> is always derived from it for analytics.</summary>
    [BsonElement("lifecycle_status")]
    public string? LifecycleStatus { get; set; }

    /// <summary>The state an On Hold / Blocked order returns to.</summary>
    [BsonElement("resume_to_status")]
    public string? ResumeToStatus { get; set; }

    [BsonElement("process_master_id")]
    public string? ProcessMasterId { get; set; }

    [BsonElement("process_code")]
    public string? ProcessCode { get; set; }

    /// <summary>The immutable process_versions record pinned at release.</summary>
    [BsonElement("process_version_id")]
    public string? ProcessVersionId { get; set; }

    [BsonElement("process_version")]
    public int? ProcessVersion { get; set; }

    [BsonElement("progress_method")]
    public string? ProgressMethod { get; set; }

    [BsonElement("progress_override")]
    public bool ProgressOverride { get; set; }

    [BsonElement("progress_override_reason")]
    public string? ProgressOverrideReason { get; set; }

    [BsonElement("released_at")]
    public DateTime? ReleasedAt { get; set; }

    [BsonElement("released_by")]
    public string? ReleasedBy { get; set; }

    [BsonElement("approved_at")]
    public DateTime? ApprovedAt { get; set; }

    [BsonElement("approved_by")]
    public string? ApprovedBy { get; set; }

    [BsonElement("closed_at")]
    public DateTime? ClosedAt { get; set; }

    [BsonElement("closed_by")]
    public string? ClosedBy { get; set; }

    [BsonElement("cancellation_reason")]
    public string? CancellationReason { get; set; }

    [BsonElement("execution_mode")]
    public string? ExecutionMode { get; set; }

    // ---- External / hierarchy ----

    [BsonElement("external_order_no")]
    public string? ExternalOrderNo { get; set; }

    /// <summary>ERP, MES, WMS …</summary>
    [BsonElement("external_system")]
    public string? ExternalSystem { get; set; }

    [BsonElement("parent_job_id")]
    public string? ParentJobId { get; set; }

    // ---- Product / quantities (field names Report Analytics reads) ----

    [BsonElement("product_code")]
    public string? ProductCode { get; set; }

    [BsonElement("product_name")]
    public string? ProductName { get; set; }

    [BsonElement("batch_no")]
    public string? BatchNo { get; set; }

    [BsonElement("planned_quantity")]
    public double? PlannedQuantity { get; set; }

    [BsonElement("uom")]
    public string? Uom { get; set; }

    /// <summary>Good units (analytics: completed_quantity).</summary>
    [BsonElement("completed_quantity")]
    public double GoodQuantity { get; set; }

    [BsonElement("rejected_quantity")]
    public double RejectQuantity { get; set; }

    [BsonElement("rework_quantity")]
    public double ReworkQuantity { get; set; }

    [BsonElement("scrap_quantity")]
    public double ScrapQuantity { get; set; }

    // ---- Where it is now ----

    [BsonElement("current_stage_no")]
    public int? CurrentStageNo { get; set; }

    /// <summary>Current stage name (analytics: stage).</summary>
    [BsonElement("stage")]
    public string? CurrentStageName { get; set; }

    [BsonElement("work_center")]
    public string? WorkCenterId { get; set; }

    [BsonElement("production_line")]
    public string? ProductionLine { get; set; }

    [BsonElement("plant")]
    public string? Plant { get; set; }

    [BsonElement("station_id")]
    public string? StationId { get; set; }

    [BsonElement("estimated_completion")]
    public DateTime? EstimatedCompletion { get; set; }

    [BsonElement("deleted_at")]
    public DateTime? DeletedAt { get; set; }
}

/// <summary>A task of the order, copied from the template, with its completion.</summary>
public class JobOrderTask : JobTemplateTask
{
    [BsonElement("is_completed")]
    public bool IsCompleted { get; set; }

    [BsonElement("completed_at")]
    public DateTime? CompletedAt { get; set; }

    [BsonElement("completed_by")]
    public string? CompletedBy { get; set; }

    [BsonElement("is_ad_hoc")]
    public bool IsAdHoc { get; set; }
}

public class JobOrderStatusEntry
{
    [BsonElement("status")]
    public string Status { get; set; } = null!;

    [BsonElement("changed_by")]
    public string? ChangedBy { get; set; }

    [BsonElement("changed_at")]
    public DateTime ChangedAt { get; set; }

    [BsonElement("notes")]
    public string? Notes { get; set; }
}

/// <summary>Job Order statuses; the Production analytics recognise each of them.</summary>
public static class JobOrderStatuses
{
    public const string NotStarted = "Not Started";
    public const string InProgress = "In Progress";
    public const string OnHold = "On Hold";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";

    public static readonly string[] All = [NotStarted, InProgress, OnHold, Completed, Cancelled];

    /// <summary>Statuses an order can no longer be worked in.</summary>
    public static readonly string[] Closed = [Completed, Cancelled];

    public static string? Normalize(string? value)
    {
        var text = value?.Trim().Replace("_", " ").Replace("-", " ");
        return All.FirstOrDefault(status => string.Equals(status, text, StringComparison.OrdinalIgnoreCase)
            || string.Equals(status.Replace(" ", string.Empty), text, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>"Overdue" is shown on the screen but derived from the due date; it is never stored.</summary>
    public const string Overdue = "Overdue";

    /// <summary>The statuses an order in <paramref name="from"/> may move to.</summary>
    public static IReadOnlyList<string> AllowedFrom(string? from)
    {
        var current = Normalize(from) ?? NotStarted;
        return All.Where(to => to != current && CanMove(current, to)).ToList();
    }

    /// <summary>Whether an order may move from one status to another.</summary>
    public static bool CanMove(string? from, string to) => (Normalize(from) ?? NotStarted) switch
    {
        NotStarted => to is InProgress or OnHold or Cancelled,
        InProgress => to is OnHold or Completed or Cancelled,
        OnHold => to is InProgress or Cancelled,
        Completed => to is InProgress, // reopen
        Cancelled => to is NotStarted, // restore
        _ => false
    };
}
