using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.WorkflowEngine.WorkflowBuilder;

/// <summary>
/// A workflow's design: steps (boxes on the builder canvas) joined by transitions (arrows). A run starts at the one
/// Start step, passes Condition steps on its own, stops at Approval / Task steps until people act, and finishes at an
/// End step.
/// </summary>
public sealed class WorkflowGraph
{
    [BsonElement("steps")]
    public List<WorkflowStep> Steps { get; set; } = [];

    [BsonElement("transitions")]
    public List<WorkflowTransition> Transitions { get; set; } = [];

    public WorkflowStep? Step(string? key) =>
        key is null ? null : Steps.FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase));

    [BsonIgnore]
    public WorkflowStep? StartStep => Steps.FirstOrDefault(s => s.Type == WorkflowStepTypes.Start);

    public IEnumerable<WorkflowTransition> From(string key) =>
        Transitions.Where(t => string.Equals(t.From, key, StringComparison.OrdinalIgnoreCase));
}

public sealed class WorkflowStep
{
    /// <summary>Unique within the workflow; transitions refer to it.</summary>
    [BsonElement("key")]
    public string Key { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    /// <summary>See <see cref="WorkflowStepTypes"/>.</summary>
    [BsonElement("type")]
    public string Type { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>Who acts on an Approval / Task step.</summary>
    [BsonElement("assignees")]
    public List<WorkflowAssignee> Assignees { get; set; } = [];

    /// <summary>Approval steps: Any (first decision counts) or All (every assignee approves; one rejection rejects).</summary>
    [BsonElement("approval_mode")]
    public string? ApprovalMode { get; set; }

    /// <summary>Task steps: the outcomes the assignee may choose (default Done). Approval steps always have Approved / Rejected.</summary>
    [BsonElement("outcomes")]
    public List<string> Outcomes { get; set; } = [];

    /// <summary>Approval steps: whether the person who started the workflow may decide it (off by default).</summary>
    [BsonElement("allow_requester_decision")]
    public bool AllowRequesterDecision { get; set; }

    /// <summary>Hours from assignment until the task is due; none = no SLA.</summary>
    [BsonElement("sla_hours")]
    public double? SlaHours { get; set; }

    /// <summary>
    /// Working calendar (Calendar Engine code) the SLA counts in: SLA and escalation hours are then working hours, so
    /// nights, weekends and holidays don't count. None = every hour (24×7).
    /// </summary>
    [BsonElement("sla_calendar_code")]
    public string? SlaCalendarCode { get; set; }

    /// <summary>What happens when a task of this step is still open after its due time.</summary>
    [BsonElement("escalations")]
    public List<WorkflowEscalationLevel> Escalations { get; set; } = [];

    /// <summary>End steps: Completed or Rejected, which becomes the run's status.</summary>
    [BsonElement("end_result")]
    public string? EndResult { get; set; }

    [BsonElement("x")]
    public double X { get; set; }

    [BsonElement("y")]
    public double Y { get; set; }

    /// <summary>The outcomes a person can give on this step.</summary>
    [BsonIgnore]
    public IReadOnlyList<string> AllowedOutcomes => Type switch
    {
        WorkflowStepTypes.Approval => WorkflowOutcomes.ApprovalOutcomes,
        WorkflowStepTypes.Task => Outcomes.Count > 0 ? Outcomes : [WorkflowOutcomes.Done],
        _ => []
    };
}

public sealed class WorkflowAssignee
{
    /// <summary>See <see cref="WorkflowAssigneeTypes"/>.</summary>
    [BsonElement("type")]
    public string Type { get; set; } = null!;

    /// <summary>Role name, user id / user name, or the run's data field holding a user; empty for Requester.</summary>
    [BsonElement("value")]
    public string? Value { get; set; }
}

public sealed class WorkflowEscalationLevel
{
    /// <summary>Hours after the due time (0 = as soon as it is overdue).</summary>
    [BsonElement("after_hours")]
    public double AfterHours { get; set; }

    /// <summary>Notify (tell the targets) or Reassign (the targets take the task over).</summary>
    [BsonElement("action")]
    public string Action { get; set; } = WorkflowEscalationActions.Notify;

    [BsonElement("to")]
    public List<WorkflowAssignee> To { get; set; } = [];
}

public sealed class WorkflowTransition
{
    [BsonElement("from")]
    public string From { get; set; } = null!;

    [BsonElement("to")]
    public string To { get; set; } = null!;

    /// <summary>Taken only for this outcome of an Approval / Task step; empty = any outcome.</summary>
    [BsonElement("outcome")]
    public string? Outcome { get; set; }

    /// <summary>Taken only when the run's data matches; empty = always (the default route).</summary>
    [BsonElement("condition")]
    public WorkflowCondition? Condition { get; set; }

    [BsonElement("label")]
    public string? Label { get; set; }
}

public sealed class WorkflowCondition
{
    /// <summary>A key of the run's data, e.g. "amount" or "destinationSite".</summary>
    [BsonElement("field")]
    public string Field { get; set; } = null!;

    /// <summary>See <see cref="WorkflowConditionOperators"/>.</summary>
    [BsonElement("operator")]
    public string Operator { get; set; } = WorkflowConditionOperators.Equal;

    [BsonElement("value")]
    public string? Value { get; set; }
}

public static class WorkflowStepTypes
{
    public const string Start = "Start";
    public const string Approval = "Approval";
    public const string Task = "Task";
    public const string Condition = "Condition";
    public const string End = "End";

    public static readonly string[] All = [Start, Approval, Task, Condition, End];

    /// <summary>Steps where the run waits for people.</summary>
    public static bool IsHuman(string? type) => type is Approval or Task;
}

public static class WorkflowAssigneeTypes
{
    public const string Role = "Role";
    public const string User = "User";
    public const string Requester = "Requester";
    public const string DataField = "DataField";

    /// <summary>Escalation templates only: whoever has the task at the time (e.g. a reminder to them).</summary>
    public const string CurrentAssignee = "Assignee";

    public static readonly string[] All = [Role, User, Requester, DataField];
}

public static class WorkflowApprovalModes
{
    public const string Any = "Any";
    public const string All = "All";

    public static readonly string[] Values = [Any, All];
}

public static class WorkflowOutcomes
{
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public const string Done = "Done";

    public static readonly string[] ApprovalOutcomes = [Approved, Rejected];
}

public static class WorkflowEscalationActions
{
    public const string Notify = "Notify";
    public const string Reassign = "Reassign";

    public static readonly string[] All = [Notify, Reassign];
}

public static class WorkflowConditionOperators
{
    public const string Equal = "eq";
    public const string NotEqual = "ne";
    public const string GreaterThan = "gt";
    public const string GreaterOrEqual = "gte";
    public const string LessThan = "lt";
    public const string LessOrEqual = "lte";
    public const string Contains = "contains";
    public const string In = "in";
    public const string Exists = "exists";
    public const string NotExists = "notExists";

    public static readonly string[] All = [Equal, NotEqual, GreaterThan, GreaterOrEqual, LessThan, LessOrEqual, Contains, In, Exists, NotExists];
}
