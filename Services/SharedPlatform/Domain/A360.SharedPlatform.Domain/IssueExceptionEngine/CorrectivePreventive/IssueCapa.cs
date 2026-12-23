using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IssueExceptionEngine.CorrectivePreventive;

/// <summary>
/// A corrective action (fixes this issue) or preventive action (stops it coming back) for a record, optionally
/// following its RCA. Status: Open, In Progress, Completed, Verified, Cancelled; overdue when the due date passes first.
/// </summary>
public sealed class IssueCapa : BaseEntity
{
    /// <summary>CAPA- and the record's number (CAPA-100478, then CAPA-100478-2 …).</summary>
    [BsonElement("number")]
    public string Number { get; set; } = null!;

    [BsonElement("record")]
    public IssueRecordRef Record { get; set; } = new();

    [BsonElement("root_cause_id")]
    public string? RootCauseId { get; set; }

    [BsonElement("root_cause_number")]
    public string? RootCauseNumber { get; set; }

    [BsonElement("title")]
    public string Title { get; set; } = null!;

    /// <summary>Corrective or Preventive.</summary>
    [BsonElement("capa_type")]
    public string CapaType { get; set; } = IssueCapaTypes.Corrective;

    [BsonElement("priority")]
    public string Priority { get; set; } = IssuePriorities.Medium;

    [BsonElement("owner")]
    public IssuePerson Owner { get; set; } = new();

    [BsonElement("due_date")]
    public DateTime DueDate { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("tasks")]
    public List<IssueCapaTask> Tasks { get; set; } = [];

    [BsonElement("completion_notes")]
    public string? CompletionNotes { get; set; }

    [BsonElement("completed_at")]
    public DateTime? CompletedAt { get; set; }

    [BsonElement("completed_by")]
    public string? CompletedBy { get; set; }
}

/// <summary>One step of a CAPA (Actions &amp; Tasks).</summary>
public sealed class IssueCapaTask
{
    [BsonElement("id")]
    public string Id { get; set; } = null!;

    [BsonElement("label")]
    public string Label { get; set; } = null!;

    [BsonElement("owner")]
    public IssuePerson Owner { get; set; } = new();

    [BsonElement("done")]
    public bool Done { get; set; }

    [BsonElement("done_at")]
    public DateTime? DoneAt { get; set; }

    [BsonElement("done_by")]
    public string? DoneBy { get; set; }
}

public static class IssueCapaTypes
{
    public const string Corrective = "Corrective";
    public const string Preventive = "Preventive";

    public static readonly string[] All = [Corrective, Preventive];
}

public static class IssueCapaStatus
{
    public const string Open = "Open";
    public const string InProgress = "In Progress";
    public const string Completed = "Completed";
    public const string Verified = "Verified";
    public const string Cancelled = "Cancelled";

    public static readonly string[] All = [Open, InProgress, Completed, Verified, Cancelled];

    /// <summary>Done or dropped: it no longer holds the record's closure.</summary>
    public static bool IsDone(string? status) => status is Completed or Verified or Cancelled;
}
