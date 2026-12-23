using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IssueExceptionEngine.Investigation;

/// <summary>
/// The investigation of one record (one at a time per record): who investigates, what kind, how severe, notes,
/// findings and evidence. Status: Investigation, In Progress, Awaiting Input, Analysis, Audit, Completed, Cancelled.
/// </summary>
public sealed class IssueInvestigation : BaseEntity
{
    /// <summary>INV- and the record's number, e.g. INV-100478.</summary>
    [BsonElement("number")]
    public string Number { get; set; } = null!;

    [BsonElement("record")]
    public IssueRecordRef Record { get; set; } = new();

    [BsonElement("owner")]
    public IssuePerson Owner { get; set; } = new();

    /// <summary>Technical, Process, Safety …</summary>
    [BsonElement("investigation_type")]
    public string InvestigationType { get; set; } = null!;

    [BsonElement("severity")]
    public string Severity { get; set; } = IssuePriorities.Medium;

    /// <summary>What is being done now: Evidence Collection, Data Analysis, Hypothesis Testing, Review.</summary>
    [BsonElement("current_phase")]
    public string? CurrentPhase { get; set; }

    [BsonElement("preliminary")]
    public IssuePreliminary? Preliminary { get; set; }

    [BsonElement("notes")]
    public string? Notes { get; set; }

    /// <summary>What was found (Analysis &amp; Evidence).</summary>
    [BsonElement("findings")]
    public string? Findings { get; set; }

    [BsonElement("evidence")]
    public List<IssueAttachment> Evidence { get; set; } = [];

    /// <summary>Not completed or cancelled (one open investigation per record).</summary>
    [BsonElement("is_open")]
    public bool IsOpen { get; set; } = true;

    [BsonElement("started_at")]
    public DateTime StartedAt { get; set; }

    [BsonElement("completed_at")]
    public DateTime? CompletedAt { get; set; }
}

/// <summary>The Preliminary Analysis panel: how the asset was found.</summary>
public sealed class IssuePreliminary
{
    [BsonElement("operating_state")]
    public string? OperatingState { get; set; }

    [BsonElement("fault_code")]
    public string? FaultCode { get; set; }

    [BsonElement("temperature")]
    public string? Temperature { get; set; }

    [BsonElement("pressure")]
    public string? Pressure { get; set; }

    [BsonElement("run_hours")]
    public string? RunHours { get; set; }

    [BsonElement("observation")]
    public string? Observation { get; set; }
}

/// <summary>A copy of the record's key facts, so lists need no join.</summary>
public sealed class IssueRecordRef
{
    [BsonElement("record_id")]
    public string RecordId { get; set; } = null!;

    [BsonElement("number")]
    public string Number { get; set; } = null!;

    [BsonElement("title")]
    public string Title { get; set; } = null!;

    [BsonElement("type")]
    public string Type { get; set; } = null!;

    [BsonElement("priority")]
    public string Priority { get; set; } = null!;

    [BsonElement("asset")]
    public string? Asset { get; set; }

    public static IssueRecordRef Of(IssueRecord record) => new()
    {
        RecordId = record.Id, Number = record.Number, Title = record.Title, Type = record.Type, Priority = record.Priority, Asset = record.Asset
    };
}

public static class IssueInvestigationStatus
{
    public const string Investigation = "Investigation";
    public const string InProgress = "In Progress";
    public const string AwaitingInput = "Awaiting Input";
    public const string Analysis = "Analysis";
    public const string Audit = "Audit";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";

    public static readonly string[] All = [Investigation, InProgress, AwaitingInput, Analysis, Audit, Completed, Cancelled];

    public static bool IsOpen(string? status) => status is not (Completed or Cancelled);
}
