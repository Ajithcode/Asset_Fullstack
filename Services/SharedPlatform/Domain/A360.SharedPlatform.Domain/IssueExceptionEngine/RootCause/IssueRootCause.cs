using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IssueExceptionEngine.RootCause;

/// <summary>
/// The root cause analysis (RCA) of one record: the root cause, the 5 whys, the cause &amp; effect (fishbone) causes by
/// category and the contributing factors. Status: Open, In Progress, Under Review, Completed.
/// </summary>
public sealed class IssueRootCause : BaseEntity
{
    /// <summary>RCA- and the record's number, e.g. RCA-100478.</summary>
    [BsonElement("number")]
    public string Number { get; set; } = null!;

    [BsonElement("record")]
    public IssueRecordRef Record { get; set; } = new();

    [BsonElement("owner")]
    public IssuePerson Owner { get; set; } = new();

    [BsonElement("root_cause")]
    public string RootCauseText { get; set; } = null!;

    /// <summary>5 Whys as question and answer, in order (at most 10); <see cref="FiveWhys"/> holds the same as text.</summary>
    [BsonElement("whys")]
    public List<IssueWhy> Whys { get; set; } = [];

    [BsonElement("downtime")]
    public string? Downtime { get; set; }

    [BsonElement("production_impact")]
    public string? ProductionImpact { get; set; }

    /// <summary>Low, Medium, High, or in words ("Low (with CAPA)").</summary>
    [BsonElement("recurrence_risk")]
    public string? RecurrenceRisk { get; set; }

    /// <summary>5 Whys, in order (at most 10).</summary>
    [BsonElement("five_whys")]
    public List<string> FiveWhys { get; set; } = [];

    /// <summary>Fishbone / Ishikawa: causes per category (Man, Machine, Method, Material, Measurement, Environment).</summary>
    [BsonElement("fishbone")]
    public List<IssueFishboneBranch> Fishbone { get; set; } = [];

    [BsonElement("contributing_factors")]
    public List<string> ContributingFactors { get; set; } = [];

    [BsonElement("completed_at")]
    public DateTime? CompletedAt { get; set; }
}

public sealed class IssueWhy
{
    [BsonElement("question")]
    public string Question { get; set; } = "";

    [BsonElement("answer")]
    public string Answer { get; set; } = "";
}

public sealed class IssueFishboneBranch
{
    [BsonElement("category")]
    public string Category { get; set; } = null!;

    [BsonElement("causes")]
    public List<string> Causes { get; set; } = [];
}

public static class IssueFishboneCategories
{
    public static readonly string[] All = ["Man (People)", "Machine", "Method", "Material", "Measurement", "Environment"];
}

public static class IssueRootCauseStatus
{
    public const string Open = "Open";
    public const string InProgress = "In Progress";
    public const string UnderReview = "Under Review";
    public const string Completed = "Completed";

    public static readonly string[] All = [Open, InProgress, UnderReview, Completed];
}
