using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.WorkflowEngine.TasksInstances;

/// <summary>
/// One run of a workflow version for one record (e.g. one asset movement request). Status: Running, Completed,
/// Rejected or Cancelled. <see cref="Revision"/> goes up with every change so two decisions can't both move the run.
/// </summary>
public sealed class WorkflowInstance : BaseEntity
{
    [BsonElement("number")]
    public string Number { get; set; } = null!;

    [BsonElement("definition_id")]
    public string DefinitionId { get; set; } = null!;

    [BsonElement("definition_code")]
    public string DefinitionCode { get; set; } = null!;

    [BsonElement("workflow_name")]
    public string WorkflowName { get; set; } = null!;

    [BsonElement("version")]
    public int Version { get; set; }

    [BsonElement("version_id")]
    public string VersionId { get; set; } = null!;

    [BsonElement("source_module")]
    public string? SourceModule { get; set; }

    [BsonElement("record_type")]
    public string? RecordType { get; set; }

    /// <summary>The record's id in its module; one running run per module + record type + id.</summary>
    [BsonElement("source_id")]
    public string? SourceId { get; set; }

    [BsonElement("source_number")]
    public string? SourceNumber { get; set; }

    [BsonElement("title")]
    public string? Title { get; set; }

    /// <summary>Front-end path of the record.</summary>
    [BsonElement("link")]
    public string? Link { get; set; }

    [BsonElement("priority")]
    public string? Priority { get; set; }

    /// <summary>The workflow's type when the run started (see <see cref="WorkflowBuilder.WorkflowTypes"/>).</summary>
    [BsonElement("workflow_type")]
    public string? WorkflowType { get; set; }

    /// <summary>What is asked for (the New Approval Request form's Description).</summary>
    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>When the requester needs the decision (date).</summary>
    [BsonElement("required_by")]
    public DateTime? RequiredBy { get; set; }

    /// <summary>Estimated cost of what is asked for; also in <see cref="Data"/> as "estimatedCost" for conditions.</summary>
    [BsonElement("estimated_cost")]
    public decimal? EstimatedCost { get; set; }

    /// <summary>Values the conditions read (amount, site, category, ...); keys match case-insensitively. Decisions may add to them.</summary>
    [BsonElement("data")]
    public Dictionary<string, string?> Data { get; set; } = [];

    [BsonElement("current_step_key")]
    public string? CurrentStepKey { get; set; }

    [BsonElement("current_step_name")]
    public string? CurrentStepName { get; set; }

    /// <summary>Counts every entry into a people step; tasks of one entry share it.</summary>
    [BsonElement("activation")]
    public int Activation { get; set; }

    [BsonElement("outcome")]
    public string? Outcome { get; set; }

    [BsonElement("started_by")]
    public string? StartedBy { get; set; }

    /// <summary>Every key the starter is known by (user id, sign-in id, user name, email).</summary>
    [BsonElement("started_by_keys")]
    public List<string> StartedByKeys { get; set; } = [];

    [BsonElement("started_at")]
    public DateTime StartedAt { get; set; }

    [BsonElement("completed_at")]
    public DateTime? CompletedAt { get; set; }

    [BsonElement("revision")]
    public long Revision { get; set; }

    /// <summary>Code of the asset it is about, when there is one.</summary>
    [BsonElement("asset_code")]
    public string? AssetCode { get; set; }

    [BsonElement("location")]
    public string? Location { get; set; }

    /// <summary>The approver sent it back; it waits for the requester.</summary>
    [BsonElement("sent_back")]
    public bool SentBack { get; set; }

    /// <summary>Waiting at a Timer step until then.</summary>
    [BsonElement("resume_at")]
    public DateTime? ResumeAt { get; set; }

    [BsonElement("attachments")]
    public List<WorkflowAttachment> Attachments { get; set; } = [];

    [BsonElement("comments")]
    public List<WorkflowComment> Comments { get; set; } = [];

    [BsonElement("history")]
    public List<WorkflowHistoryEntry> History { get; set; } = [];
}

public sealed class WorkflowHistoryEntry
{
    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("step_key")]
    public string? StepKey { get; set; }

    [BsonElement("step_name")]
    public string? StepName { get; set; }

    /// <summary>See <see cref="WorkflowHistoryActions"/>.</summary>
    [BsonElement("action")]
    public string Action { get; set; } = null!;

    /// <summary>For <see cref="WorkflowHistoryActions.Decided"/>: the outcome given.</summary>
    [BsonElement("outcome")]
    [BsonIgnoreIfNull]
    public string? Outcome { get; set; }

    [BsonElement("by")]
    public string? By { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }
}

public static class WorkflowInstanceStatus
{
    public const string Running = "Running";
    public const string Completed = "Completed";
    public const string Rejected = "Rejected";
    public const string Cancelled = "Cancelled";

    public static readonly string[] All = [Running, Completed, Rejected, Cancelled];

    /// <summary>What an End step may finish a run as.</summary>
    public static readonly string[] EndResults = [Completed, Rejected];
}

public static class WorkflowHistoryActions
{
    public const string Started = "Started";
    public const string Entered = "Entered";
    public const string Decided = "Decided";
    public const string Routed = "Routed";
    public const string Reassigned = "Reassigned";
    public const string Escalated = "Escalated";
    public const string Finished = "Finished";
    public const string Cancelled = "Cancelled";
    public const string SentBack = "SentBack";
    public const string Resubmitted = "Resubmitted";

    /// <summary>Waiting at a Timer step.</summary>
    public const string Waiting = "Waiting";

    /// <summary>Something the run should remember, e.g. an SLA calendar that could not be used.</summary>
    public const string Note = "Note";
}
