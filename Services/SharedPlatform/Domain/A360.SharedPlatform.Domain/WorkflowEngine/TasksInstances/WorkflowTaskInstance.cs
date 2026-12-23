using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.WorkflowEngine.TasksInstances;

/// <summary>
/// A task created by hand under a workflow (Tasks / Instances › Create Task), e.g. "Maintenance WO Approval / Manager
/// Approval" for AST-000245 "Chiller – 300 TR", assigned to one person with an SLA due time.
/// Status (BaseEntity): Pending, In Progress, Completed or Cancelled; an open task past its SLA due time shows as Overdue.
/// </summary>
public sealed class WorkflowTaskInstance : BaseEntity
{
    /// <summary>WI-000001 …</summary>
    [BsonElement("number")]
    public string Number { get; set; } = null!;

    /// <summary>The workflow picked from Workflow Builder; none when the name was typed.</summary>
    [BsonElement("workflow_id")]
    public string? WorkflowId { get; set; }

    [BsonElement("workflow_code")]
    public string? WorkflowCode { get; set; }

    [BsonElement("workflow_name")]
    public string WorkflowName { get; set; } = null!;

    /// <summary>e.g. "Manager Approval".</summary>
    [BsonElement("task_name")]
    public string TaskName { get; set; } = null!;

    /// <summary>e.g. "Maintenance".</summary>
    [BsonElement("module")]
    public string? Module { get; set; }

    /// <summary>Low, Medium, High, Critical.</summary>
    [BsonElement("priority")]
    public string Priority { get; set; } = WorkflowTaskInstancePriorities.Medium;

    /// <summary>Code of the record it is about, e.g. AST-000245.</summary>
    [BsonElement("related_code")]
    public string? RelatedCode { get; set; }

    /// <summary>e.g. "Chiller – 300 TR".</summary>
    [BsonElement("related_name")]
    public string? RelatedName { get; set; }

    /// <summary>User id or user name of the assignee.</summary>
    [BsonElement("assignee")]
    public string Assignee { get; set; } = null!;

    [BsonElement("assignee_name")]
    public string? AssigneeName { get; set; }

    /// <summary>Lower-case assignee, for "my tasks".</summary>
    [BsonElement("assignee_key")]
    public string AssigneeKey { get; set; } = null!;

    [BsonElement("sla_due_at")]
    public DateTime SlaDueAt { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("started_at")]
    public DateTime? StartedAt { get; set; }

    [BsonElement("completed_at")]
    public DateTime? CompletedAt { get; set; }

    [BsonElement("completed_by")]
    public string? CompletedBy { get; set; }

    /// <summary>The assignee's role when it was assigned.</summary>
    [BsonElement("assignee_role")]
    public string? AssigneeRole { get; set; }

    /// <summary>The work order it belongs to, e.g. WO-000123.</summary>
    [BsonElement("work_order")]
    public string? WorkOrder { get; set; }

    /// <summary>The steps it goes through, first to last; empty on tasks from before stages existed.</summary>
    [BsonElement("stages")]
    public List<string> Stages { get; set; } = [];

    /// <summary>The stage in progress.</summary>
    [BsonElement("stage_index")]
    public int StageIndex { get; set; }

    /// <summary>When each stage was done, in order.</summary>
    [BsonElement("stage_log")]
    public List<WorkflowStageDone> StageLog { get; set; } = [];

    [BsonElement("attachments")]
    public List<WorkflowAttachment> Attachments { get; set; } = [];

    [BsonElement("comments")]
    public List<WorkflowComment> Comments { get; set; } = [];

    [BsonElement("revision")]
    public long Revision { get; set; } = 1;

    public bool IsOpen => Status is WorkflowTaskInstanceStatus.Pending or WorkflowTaskInstanceStatus.InProgress;

    public bool IsOverdue(DateTime now) => IsOpen && SlaDueAt < now;
}

public sealed class WorkflowStageDone
{
    [BsonElement("stage")]
    public string Stage { get; set; } = null!;

    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("by")]
    public string? By { get; set; }
}

public static class WorkflowTaskStages
{
    public const string Created = "Task Created";
    public const string Review = "Final Review";
    public const string Closed = "Closed";

    public static List<string> For(string task) => [Created, task, Review, Closed];
}

public static class WorkflowTaskInstanceStatus
{
    public const string Pending = "Pending";
    public const string InProgress = "In Progress";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";

    /// <summary>Not stored: an open task past its SLA due time.</summary>
    public const string Overdue = "Overdue";

    public static readonly string[] All = [Pending, InProgress, Completed, Cancelled];
}

public static class WorkflowTaskInstancePriorities
{
    public const string Low = "Low";
    public const string Medium = "Medium";
    public const string High = "High";
    public const string Critical = "Critical";

    public static readonly string[] All = [Low, Medium, High, Critical];
}
