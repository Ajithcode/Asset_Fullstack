using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.WorkflowEngine.Approvals;

/// <summary>
/// Work waiting for people on an Approval or Task step of a run. Anyone among <see cref="AssignedUsers"/> or holding one
/// of <see cref="AssignedRoles"/> may act. Status: Open, Completed or Cancelled (the step ended another way).
/// </summary>
public sealed class WorkflowTask : BaseEntity
{
    [BsonElement("number")]
    public string Number { get; set; } = null!;

    [BsonElement("instance_id")]
    public string InstanceId { get; set; } = null!;

    [BsonElement("instance_number")]
    public string InstanceNumber { get; set; } = null!;

    [BsonElement("definition_code")]
    public string DefinitionCode { get; set; } = null!;

    [BsonElement("workflow_name")]
    public string WorkflowName { get; set; } = null!;

    [BsonElement("step_key")]
    public string StepKey { get; set; } = null!;

    [BsonElement("step_name")]
    public string StepName { get; set; } = null!;

    /// <summary>Approval or Task.</summary>
    [BsonElement("kind")]
    public string Kind { get; set; } = null!;

    /// <summary>The run's step entry this task belongs to.</summary>
    [BsonElement("activation")]
    public int Activation { get; set; }

    /// <summary>Position among the tasks of one entry (All mode makes one task per assignee).</summary>
    [BsonElement("slot")]
    public int Slot { get; set; }

    [BsonElement("approval_mode")]
    public string? ApprovalMode { get; set; }

    [BsonElement("outcomes")]
    public List<string> Outcomes { get; set; } = [];

    [BsonElement("allow_requester_decision")]
    public bool AllowRequesterDecision { get; set; }

    [BsonElement("assigned_users")]
    public List<string> AssignedUsers { get; set; } = [];

    [BsonElement("assigned_roles")]
    public List<string> AssignedRoles { get; set; } = [];

    /// <summary>"user:{key}" and "role:{name}" in lower case, for finding a person's tasks; kept by <see cref="SetAssignees"/>.</summary>
    [BsonElement("assignee_keys")]
    public List<string> AssigneeKeys { get; set; } = [];

    [BsonElement("title")]
    public string? Title { get; set; }

    [BsonElement("source_module")]
    public string? SourceModule { get; set; }

    [BsonElement("record_type")]
    public string? RecordType { get; set; }

    [BsonElement("source_id")]
    public string? SourceId { get; set; }

    [BsonElement("source_number")]
    public string? SourceNumber { get; set; }

    [BsonElement("link")]
    public string? Link { get; set; }

    [BsonElement("priority")]
    public string? Priority { get; set; }

    [BsonElement("requested_by")]
    public string? RequestedBy { get; set; }

    [BsonElement("requested_by_keys")]
    public List<string> RequestedByKeys { get; set; } = [];

    [BsonElement("assigned_at")]
    public DateTime AssignedAt { get; set; }

    [BsonElement("due_at")]
    public DateTime? DueAt { get; set; }

    /// <summary>The working calendar the SLA counts in (copied from the step); null = every hour.</summary>
    [BsonElement("calendar_code")]
    public string? CalendarCode { get; set; }

    /// <summary>The SLA rule the task's SLA came from (SLA &amp; Escalation); null when the step set its own or there is none.</summary>
    [BsonElement("sla_rule_code")]
    public string? SlaRuleCode { get; set; }

    /// <summary>
    /// When the task turns At Risk, worked out in the calendar's working time when the task was made. Null for 24×7
    /// tasks: they use the share of <see cref="DueAt"/> − <see cref="AssignedAt"/> instead.
    /// </summary>
    [BsonElement("at_risk_at")]
    public DateTime? AtRiskAt { get; set; }

    /// <summary>See <see cref="WorkflowSlaStates"/>.</summary>
    [BsonElement("sla_state")]
    public string SlaState { get; set; } = WorkflowSlaStates.None;

    [BsonElement("breached_at")]
    public DateTime? BreachedAt { get; set; }

    /// <summary>The step's escalation levels with their targets resolved when the task was made.</summary>
    [BsonElement("escalations")]
    public List<WorkflowTaskEscalation> Escalations { get; set; } = [];

    /// <summary>How many escalation levels have been applied.</summary>
    [BsonElement("escalation_level")]
    public int EscalationLevel { get; set; }

    /// <summary>What the assignee may do (copied from the step; empty = everything).</summary>
    [BsonElement("actions")]
    public List<string> Actions { get; set; } = [];

    /// <summary>False: only people who manage workflows may hand it on.</summary>
    [BsonElement("allow_reassignment")]
    public bool AllowReassignment { get; set; } = true;

    /// <summary>When to remind the assignees, and when that was done.</summary>
    [BsonElement("remind_at")]
    public DateTime? RemindAt { get; set; }

    [BsonElement("reminded_at")]
    public DateTime? RemindedAt { get; set; }

    /// <summary>False: nobody is told when it becomes overdue (its SLA rule says so).</summary>
    [BsonElement("notify_on_breach")]
    public bool NotifyOnBreach { get; set; } = true;

    /// <summary>False: the next level is applied by hand only.</summary>
    [BsonElement("auto_escalate")]
    public bool AutoEscalate { get; set; } = true;

    /// <summary>Channels for overdue and escalation messages (its SLA rule's); none = in-app.</summary>
    [BsonElement("alert_channels")]
    public List<string> AlertChannels { get; set; } = [];

    /// <summary>Told besides the assignees when it becomes overdue.</summary>
    [BsonElement("alert_users")]
    public List<string> AlertUsers { get; set; } = [];

    [BsonElement("alert_roles")]
    public List<string> AlertRoles { get; set; } = [];

    /// <summary>The SLA alert was dealt with (the task itself may still be open).</summary>
    [BsonElement("alert_resolved_at")]
    public DateTime? AlertResolvedAt { get; set; }

    [BsonElement("alert_resolved_by")]
    public string? AlertResolvedBy { get; set; }

    [BsonElement("alert_note")]
    public string? AlertNote { get; set; }

    [BsonElement("outcome")]
    public string? Outcome { get; set; }

    [BsonElement("completed_by")]
    public string? CompletedBy { get; set; }

    [BsonElement("completed_at")]
    public DateTime? CompletedAt { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    public void SetAssignees(IEnumerable<string> users, IEnumerable<string> roles)
    {
        AssignedUsers = Distinct(users);
        AssignedRoles = Distinct(roles);
        AssigneeKeys = KeysOf(AssignedUsers, AssignedRoles);
    }

    public static List<string> KeysOf(IEnumerable<string> users, IEnumerable<string> roles) =>
        users.Select(UserKey).Concat(roles.Select(RoleKey)).Distinct().ToList();

    public static string UserKey(string user) => "user:" + user.Trim().ToLowerInvariant();

    public static string RoleKey(string role) => "role:" + role.Trim().ToLowerInvariant();

    private static List<string> Distinct(IEnumerable<string> values) =>
        values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

public static class WorkflowTaskStatus
{
    public const string Open = "Open";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";

    public static readonly string[] All = [Open, Completed, Cancelled];
}
