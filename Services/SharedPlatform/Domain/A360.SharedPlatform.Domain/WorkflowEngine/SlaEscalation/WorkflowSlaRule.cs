using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.WorkflowEngine.SlaEscalation;

/// <summary>
/// SLA &amp; Escalation › SLA rule (policy): the SLA target of every task of one workflow, unless the step sets its own
/// SLA in Workflow Builder. Optionally counts in a working calendar and escalates along a template. Status Active or
/// Inactive; one active rule per workflow.
/// </summary>
public sealed class WorkflowSlaRule : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    /// <summary>Policy Name, e.g. "Critical Breakdown SLA".</summary>
    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>Applicable Module.</summary>
    [BsonElement("module")]
    public string Module { get; set; } = null!;

    [BsonElement("workflow_id")]
    public string WorkflowId { get; set; } = null!;

    [BsonElement("workflow_code")]
    public string WorkflowCode { get; set; } = null!;

    [BsonElement("workflow_name")]
    public string WorkflowName { get; set; } = null!;

    /// <summary>SLA Target (hours) from assignment until a task is due.</summary>
    [BsonElement("sla_hours")]
    public double SlaHours { get; set; }

    [BsonElement("escalation_template_code")]
    public string? EscalationTemplateCode { get; set; }

    /// <summary>Working calendar (Calendar Engine) the hours count in; none = every hour.</summary>
    [BsonElement("calendar_code")]
    public string? CalendarCode { get; set; }

    /// <summary>Tasks turn At Risk at this share of the target; none = the engine's setting.</summary>
    [BsonElement("warn_at_percent")]
    public int? WarnAtPercent { get; set; }

    /// <summary>False: the levels are kept but not applied by themselves.</summary>
    [BsonElement("auto_escalation")]
    public bool AutoEscalation { get; set; } = true;

    /// <summary>Tell people when a task becomes overdue.</summary>
    [BsonElement("notify_on_breach")]
    public bool NotifyOnBreach { get; set; } = true;

    /// <summary>InApp, Email, Sms; none = in-app.</summary>
    [BsonElement("channels")]
    public List<string> Channels { get; set; } = [];

    /// <summary>Who is told besides the assignees: roles, or "Line Manager" (the requester's).</summary>
    [BsonElement("recipients")]
    public List<string> Recipients { get; set; } = [];

    /// <summary>The rule's own ladder; when set it is used instead of the template.</summary>
    [BsonElement("levels")]
    public List<WorkflowSlaRuleLevel> Levels { get; set; } = [];

    /// <summary>Picture on the policy list.</summary>
    [BsonElement("icon")]
    public string? Icon { get; set; }
}

/// <summary>A level of a rule's own ladder: this role is told once the level before it has ended.</summary>
public sealed class WorkflowSlaRuleLevel
{
    /// <summary>"Assignee" (whoever has the task) for them, else a role name.</summary>
    public const string Assignee = "Assignee";
    public const string LineManager = "Line Manager";

    [BsonElement("role")]
    public string Role { get; set; } = null!;

    /// <summary>Hours after assignment when the level ends and the next begins; none on the last level.</summary>
    [BsonElement("up_to_hours")]
    public double? UpToHours { get; set; }

    public static WorkflowAssignee Target(string role) =>
        role.Equals(Assignee, StringComparison.OrdinalIgnoreCase) ? new WorkflowAssignee { Type = WorkflowAssigneeTypes.CurrentAssignee }
        : role.Equals(LineManager, StringComparison.OrdinalIgnoreCase) ? new WorkflowAssignee { Type = WorkflowAssigneeTypes.Manager }
        : new WorkflowAssignee { Type = WorkflowAssigneeTypes.Role, Value = role };
}

/// <summary>
/// SLA &amp; Escalation › Escalation template: a ladder of levels, e.g. L1 Assignee (0–4 h) → L2 Team Lead (4–8 h) →
/// L3 Manager (8–16 h). Each level applies once its hours since the task was assigned have passed. Status Active or
/// Inactive (inactive ones can't be picked for new rules).
/// </summary>
public sealed class WorkflowEscalationTemplate : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    /// <summary>e.g. "5-Level Operations Ladder".</summary>
    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("levels")]
    public List<WorkflowEscalationTemplateLevel> Levels { get; set; } = [];
}

public sealed class WorkflowEscalationTemplateLevel
{
    /// <summary>1, 2, 3 … in order of <see cref="FromHours"/>.</summary>
    [BsonElement("level")]
    public int Level { get; set; }

    /// <summary>e.g. "Team Lead".</summary>
    [BsonElement("name")]
    public string Name { get; set; } = null!;

    /// <summary>Hours after assignment when the level applies (counted in the rule's calendar when it has one).</summary>
    [BsonElement("from_hours")]
    public double FromHours { get; set; }

    /// <summary>Where the level ends (shown on the ladder); the next level's start applies anyway.</summary>
    [BsonElement("to_hours")]
    public double? ToHours { get; set; }

    /// <summary>Notify (tell the targets) or Reassign (they take the task over).</summary>
    [BsonElement("action")]
    public string Action { get; set; } = WorkflowEscalationActions.Notify;

    /// <summary>Role, User, Requester, DataField, or Assignee (whoever has the task).</summary>
    [BsonElement("to")]
    public List<WorkflowAssignee> To { get; set; } = [];
}

public static class WorkflowSlaRuleStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];
}
