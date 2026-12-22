using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Wip.Domain.Entities;

/// <summary>
/// A stage of a Process Master (e.g. PRC-003 → STG-03 Quality Check) with its routing to the next stage.
/// Stage numbers (STG-NN) and sequences are unique within a process. Status is Draft, Active or Inactive.
/// </summary>
[BsonIgnoreExtraElements]
public class ProcessStage : BaseEntity
{
    [BsonElement("process_master_id")]
    public string ProcessMasterId { get; set; } = null!;

    [BsonElement("process_code")]
    public string? ProcessCode { get; set; }

    [BsonElement("process_name")]
    public string? ProcessName { get; set; }

    // ---- Stage Details ----

    [BsonElement("stage_no")]
    public string StageNo { get; set; } = null!;

    [BsonElement("stage_name")]
    public string StageName { get; set; } = null!;

    /// <summary>Activity, Operation, Inspection, Recording or Closure.</summary>
    [BsonElement("stage_type")]
    public string StageType { get; set; } = "Activity";

    [BsonElement("sequence")]
    public int Sequence { get; set; }

    [BsonElement("planned_duration_minutes")]
    public int PlannedDurationMinutes { get; set; }

    /// <summary>e.g. QC Team.</summary>
    [BsonElement("owner_role")]
    public string? OwnerRole { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("tags")]
    public List<string> Tags { get; set; } = [];

    // ---- Entry / Exit Criteria ----

    /// <summary>Short entry criterion shown in the grid, e.g. "Work Completed".</summary>
    [BsonElement("entry_criteria")]
    public string? EntryCriteria { get; set; }

    /// <summary>Every condition that must hold to start the stage.</summary>
    [BsonElement("entry_conditions")]
    public List<StageCondition> EntryConditions { get; set; } = [];

    /// <summary>Short exit criterion shown in the grid, e.g. "QC Passed".</summary>
    [BsonElement("exit_criteria")]
    public string? ExitCriteria { get; set; }

    /// <summary>Every condition that must hold to move to the next stage.</summary>
    [BsonElement("exit_conditions")]
    public List<StageCondition> ExitConditions { get; set; } = [];

    // ---- Routing Logic (Next Stage) ----

    /// <summary>Auto, Conditional, Approval or End (last stage).</summary>
    [BsonElement("routing_type")]
    public string RoutingType { get; set; } = StageRoutingTypes.End;

    /// <summary>Auto: the stage always routed to.</summary>
    [BsonElement("next_stage_id")]
    public string? NextStageId { get; set; }

    [BsonElement("next_stage_no")]
    public string? NextStageNo { get; set; }

    [BsonElement("next_stage_name")]
    public string? NextStageName { get; set; }

    /// <summary>Conditional: evaluated in order; the first that matches wins, else the default rule.</summary>
    [BsonElement("routing_rules")]
    public List<StageRoutingRule> RoutingRules { get; set; } = [];

    // ---- Approvals ----

    /// <summary>Approval routing: the approval flow that must finish before moving on.</summary>
    [BsonElement("approval_flow_id")]
    public string? ApprovalFlowId { get; set; }

    [BsonElement("approval_flow_name")]
    public string? ApprovalFlowName { get; set; }

    [BsonElement("requires_approval")]
    public bool RequiresApproval { get; set; }

    [BsonElement("approvers")]
    public List<StageApprover> Approvers { get; set; } = [];

    // ---- Tasks & Checklist ----

    [BsonElement("tasks")]
    public List<StageTask> Tasks { get; set; } = [];

    [BsonElement("checklist_master_id")]
    public string? ChecklistMasterId { get; set; }

    [BsonElement("checklist")]
    public List<JobTemplateChecklistItem> Checklist { get; set; } = [];

    // ---- Notifications ----

    [BsonElement("notifications")]
    public List<StageNotification> Notifications { get; set; } = [];

    // ---- SLA & Escalation ----

    [BsonElement("sla_target_minutes")]
    public int SlaTargetMinutes { get; set; }

    [BsonElement("escalations")]
    public List<StageEscalation> Escalations { get; set; } = [];

    // ---- Execution (shop floor) ----
    // Optional settings the execution engine reads when an order is released on this process. Left blank, a stage
    // runs after the one before it, by hand, with no dwell / queue limits, and a failed Inspection puts the job on hold.

    /// <summary>Weight in the Weighted Stages progress method; blank weights share the remainder.</summary>
    [BsonElement("weight")]
    public double? Weight { get; set; }

    /// <summary>Stage numbers (STG-NN) that must finish first; blank = the previous stage by sequence. Stages with the same prerequisites run in parallel.</summary>
    [BsonElement("depends_on")]
    public List<string> DependsOn { get; set; } = [];

    /// <summary>On a failed result: RouteToStage (rework), Hold or Scrap. Blank on an Inspection stage = Hold.</summary>
    [BsonElement("fail_action")]
    public string? FailAction { get; set; }

    /// <summary>RouteToStage: the stage number failed work goes back to.</summary>
    [BsonElement("rework_stage_no")]
    public string? ReworkStageNo { get; set; }

    [BsonElement("rework_limit")]
    public int? ReworkLimit { get; set; }

    [BsonElement("work_center_id")]
    public string? WorkCenterId { get; set; }

    [BsonElement("station_id")]
    public string? StationId { get; set; }

    /// <summary>Tracking zone where work arrives for this stage / leaves it.</summary>
    [BsonElement("expected_entry_zone_id")]
    public string? ExpectedEntryZoneId { get; set; }

    [BsonElement("expected_exit_zone_id")]
    public string? ExpectedExitZoneId { get; set; }

    [BsonElement("required_skills")]
    public List<string> RequiredSkills { get; set; } = [];

    /// <summary>Permit types (e.g. Hot Work) that must be Active for the job before this stage starts.</summary>
    [BsonElement("required_permit_types")]
    public List<string> RequiredPermitTypes { get; set; } = [];

    [BsonElement("capacity")]
    public int? Capacity { get; set; }

    [BsonElement("min_dwell_minutes")]
    public int? MinDwellMinutes { get; set; }

    [BsonElement("max_dwell_minutes")]
    public int? MaxDwellMinutes { get; set; }

    /// <summary>Longest wait between arriving and starting (Queue SLA).</summary>
    [BsonElement("max_queue_minutes")]
    public int? MaxQueueMinutes { get; set; }

    [BsonElement("requires_evidence")]
    public bool RequiresEvidence { get; set; }

    /// <summary>Starting this stage out of sequence needs an approver.</summary>
    [BsonElement("override_requires_approval")]
    public bool OverrideRequiresApproval { get; set; } = true;

    /// <summary>Device event types allowed to start the stage (e.g. BarcodeScan). Zone entry only queues work.</summary>
    [BsonElement("start_on_events")]
    public List<string> StartOnEvents { get; set; } = [];

    /// <summary>Device event types allowed to complete the stage (e.g. MachineCycleComplete, TestPass).</summary>
    [BsonElement("complete_on_events")]
    public List<string> CompleteOnEvents { get; set; } = [];

    // ---- History ----

    [BsonElement("history")]
    public List<StageHistoryEntry> History { get; set; } = [];

    [BsonElement("deleted_at")]
    public DateTime? DeletedAt { get; set; }
}

[BsonIgnoreExtraElements]
public class StageCondition
{
    [BsonElement("text")]
    public string Text { get; set; } = null!;

    [BsonElement("is_mandatory")]
    public bool IsMandatory { get; set; } = true;
}

[BsonIgnoreExtraElements]
public class StageRoutingRule
{
    [BsonElement("sequence")]
    public int Sequence { get; set; }

    /// <summary>Label shown next to the target, e.g. "If Pass".</summary>
    [BsonElement("label")]
    public string? Label { get; set; }

    /// <summary>What is checked, e.g. "Inspection Result".</summary>
    [BsonElement("field")]
    public string? Field { get; set; }

    /// <summary>equals, not_equals, greater_than, less_than, contains.</summary>
    [BsonElement("operator")]
    public string? Operator { get; set; }

    [BsonElement("value")]
    public string? Value { get; set; }

    [BsonElement("next_stage_id")]
    public string? NextStageId { get; set; }

    [BsonElement("next_stage_no")]
    public string? NextStageNo { get; set; }

    [BsonElement("next_stage_name")]
    public string? NextStageName { get; set; }

    /// <summary>Used when no other rule matches.</summary>
    [BsonElement("is_default")]
    public bool IsDefault { get; set; }
}

[BsonIgnoreExtraElements]
public class StageApprover
{
    [BsonElement("level")]
    public int Level { get; set; }

    [BsonElement("role")]
    public string? Role { get; set; }

    [BsonElement("user_id")]
    public string? UserId { get; set; }

    [BsonElement("user_name")]
    public string? UserName { get; set; }
}

[BsonIgnoreExtraElements]
public class StageTask
{
    [BsonElement("sequence")]
    public int Sequence { get; set; }

    [BsonElement("task_master_id")]
    public string? TaskMasterId { get; set; }

    [BsonElement("task_code")]
    public string? TaskCode { get; set; }

    [BsonElement("task_name")]
    public string TaskName { get; set; } = null!;

    [BsonElement("estimated_minutes")]
    public int EstimatedMinutes { get; set; }

    [BsonElement("is_mandatory")]
    public bool IsMandatory { get; set; } = true;

    /// <summary>ManualConfirmation (default), Checklist, BarcodeScan, RfidDetection, IotEvent, MachineSignal, ExternalApi.</summary>
    [BsonElement("execution_method")]
    public string? ExecutionMethod { get; set; }

    [BsonElement("requires_evidence")]
    public bool RequiresEvidence { get; set; }
}

[BsonIgnoreExtraElements]
public class StageNotification
{
    /// <summary>On Start, On Complete, On Delay, On Escalation, On Rejection.</summary>
    [BsonElement("event")]
    public string Event { get; set; } = null!;

    /// <summary>Roles or users to tell.</summary>
    [BsonElement("recipients")]
    public List<string> Recipients { get; set; } = [];

    /// <summary>In-App, Email, SMS, Push.</summary>
    [BsonElement("channels")]
    public List<string> Channels { get; set; } = [];

    [BsonElement("is_enabled")]
    public bool IsEnabled { get; set; } = true;
}

[BsonIgnoreExtraElements]
public class StageEscalation
{
    [BsonElement("level")]
    public int Level { get; set; }

    /// <summary>Minutes past the SLA target, e.g. 15.</summary>
    [BsonElement("after_minutes")]
    public int AfterMinutes { get; set; }

    /// <summary>e.g. QC Lead.</summary>
    [BsonElement("escalate_to")]
    public string EscalateTo { get; set; } = null!;
}

[BsonIgnoreExtraElements]
public class StageHistoryEntry
{
    [BsonElement("action")]
    public string Action { get; set; } = null!;

    [BsonElement("notes")]
    public string? Notes { get; set; }

    [BsonElement("changed_by")]
    public string? ChangedBy { get; set; }

    [BsonElement("changed_at")]
    public DateTime ChangedAt { get; set; }
}

public static class StageRoutingTypes
{
    public const string Auto = "Auto";
    public const string Conditional = "Conditional";
    public const string Approval = "Approval";
    public const string End = "End";

    public static readonly string[] All = [Auto, Conditional, Approval, End];

    /// <summary>The Routing Mode labels the stage screen shows (Automatic / Conditional / Approval Based / End).</summary>
    public static string Label(string? type) => (Normalize(type) ?? type) switch
    {
        Auto => "Automatic",
        Approval => "Approval Based",
        var other => other ?? End
    };

    /// <summary>Canonical routing type; the screen's labels (Automatic, Approval Based, …) are accepted as aliases.</summary>
    public static string? Normalize(string? value)
    {
        var text = value?.Trim().Replace("_", " ").Replace("-", " ");

        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        if (text.Equals("Automatic", StringComparison.OrdinalIgnoreCase) || text.Equals("Auto Route", StringComparison.OrdinalIgnoreCase))
        {
            return Auto;
        }

        if (text.Equals("Approval Based", StringComparison.OrdinalIgnoreCase) || text.Equals("ApprovalBased", StringComparison.OrdinalIgnoreCase)
            || text.Equals("After Approval", StringComparison.OrdinalIgnoreCase))
        {
            return Approval;
        }

        if (text.Equals("End Process", StringComparison.OrdinalIgnoreCase) || text.Equals("None", StringComparison.OrdinalIgnoreCase))
        {
            return End;
        }

        return All.FirstOrDefault(t => string.Equals(t, text, StringComparison.OrdinalIgnoreCase));
    }
}

public static class ProcessStageDefaults
{
    public const string StagePrefix = "STG-";

    public static readonly string[] StageTypes = ["Activity", "Operation", "Inspection", "Recording", "Closure"];

    public static readonly string[] OwnerRoles = ["Planner", "Production Team", "QC Team", "Supervisor", "Operations Team"];

    public static readonly string[] NotificationEvents = ["On Start", "On Complete", "On Delay", "On Escalation", "On Rejection"];

    public static readonly string[] NotificationChannels = ["In-App", "Email", "SMS", "Push"];

    public static readonly string[] RuleOperators = ["equals", "not_equals", "greater_than", "less_than", "contains"];
}
