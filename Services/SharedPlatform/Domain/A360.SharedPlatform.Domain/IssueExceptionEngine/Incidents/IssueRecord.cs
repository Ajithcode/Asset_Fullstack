using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IssueExceptionEngine.Incidents;

/// <summary>
/// An incident, defect or issue (INC- / DEF- / ISS- numbers from one sequence). It moves through
/// Reported → Investigation → Root Cause → CAPA → Closure; <see cref="Stage"/> says where it is and
/// <see cref="BaseEntity.Status"/> (Open, In Progress, Pending Action, Resolved, Closed, Cancelled) what the list shows.
/// </summary>
public sealed class IssueRecord : BaseEntity
{
    [BsonElement("number")]
    public string Number { get; set; } = null!;

    /// <summary>Incident, Defect or Issue.</summary>
    [BsonElement("type")]
    public string Type { get; set; } = IssueTypes.Incident;

    [BsonElement("category")]
    public string Category { get; set; } = null!;

    [BsonElement("title")]
    public string Title { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>Low, Medium, High or Critical.</summary>
    [BsonElement("priority")]
    public string Priority { get; set; } = IssuePriorities.Medium;

    [BsonElement("assigned_to")]
    public IssuePerson AssignedTo { get; set; } = new();

    /// <summary>The asset as typed or picked, e.g. "AST-0011 (UPS 100 kVA)".</summary>
    [BsonElement("asset")]
    public string? Asset { get; set; }

    [BsonElement("asset_id")]
    public string? AssetId { get; set; }

    [BsonElement("location")]
    public string? Location { get; set; }

    [BsonElement("location_id")]
    public string? LocationId { get; set; }

    /// <summary>The module that raised it (e.g. "Maintenance") and its record, when not reported by hand.</summary>
    [BsonElement("source_module")]
    public string? SourceModule { get; set; }

    [BsonElement("source_id")]
    public string? SourceId { get; set; }

    [BsonElement("source_number")]
    public string? SourceNumber { get; set; }

    [BsonElement("reported_by")]
    public IssuePerson ReportedBy { get; set; } = new();

    /// <summary>See <see cref="IssueStages"/>.</summary>
    [BsonElement("stage")]
    public string Stage { get; set; } = IssueStages.Reported;

    /// <summary>Resolution target from the priority (IssueExceptionEngine:ResolutionHours).</summary>
    [BsonElement("due_at")]
    public DateTime? DueAt { get; set; }

    /// <summary>1 told to the assignee, 2 close to the target, 3 past it (0 = nobody told yet); see IssueEscalation.</summary>
    [BsonElement("escalation_level")]
    public int EscalationLevel { get; set; }

    /// <summary>Files added to the record itself (an investigation and a closure keep their own).</summary>
    [BsonElement("attachments")]
    public List<IssueAttachment> Attachments { get; set; } = [];

    /// <summary>When the record became Resolved (null again when it is taken up again).</summary>
    [BsonElement("resolved_at")]
    public DateTime? ResolvedAt { get; set; }

    [BsonElement("reopen_count")]
    public int ReopenCount { get; set; }

    [BsonElement("closure")]
    public IssueClosure? Closure { get; set; }

    [BsonElement("closed_at")]
    public DateTime? ClosedAt { get; set; }

    [BsonElement("closed_by")]
    public string? ClosedBy { get; set; }

    [BsonElement("history")]
    public List<IssueHistoryEntry> History { get; set; } = [];
}

/// <summary>Someone named on a record: the user key (user name, id or email) and the name shown.</summary>
public sealed class IssuePerson
{
    [BsonElement("key")]
    public string Key { get; set; } = null!;

    [BsonElement("name")]
    public string? Name { get; set; }

    public override string ToString() => Name ?? Key;
}

public sealed class IssueHistoryEntry
{
    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("by")]
    public string? By { get; set; }

    [BsonElement("action")]
    public string Action { get; set; } = null!;

    [BsonElement("note")]
    public string? Note { get; set; }
}

/// <summary>A file kept with an investigation or a closure (the file itself is in the Media service).</summary>
public sealed class IssueAttachment
{
    [BsonElement("id")]
    public string Id { get; set; } = null!;

    [BsonElement("media_id")]
    public string? MediaId { get; set; }

    [BsonElement("file_name")]
    public string FileName { get; set; } = null!;

    [BsonElement("url")]
    public string? Url { get; set; }

    [BsonElement("size_bytes")]
    public long? SizeBytes { get; set; }

    [BsonElement("note")]
    public string? Note { get; set; }

    /// <summary>Where it came from: Upload (default), Sensor Data, Mobile App …</summary>
    [BsonElement("source")]
    public string? Source { get; set; }

    [BsonElement("added_by")]
    public string? AddedBy { get; set; }

    [BsonElement("added_at")]
    public DateTime AddedAt { get; set; }
}

public static class IssueTypes
{
    public const string Incident = "Incident";
    public const string Defect = "Defect";
    public const string Issue = "Issue";

    public static readonly string[] All = [Incident, Defect, Issue];

    public static string PrefixOf(string type) => type switch
    {
        Incident => "INC",
        Defect => "DEF",
        _ => "ISS"
    };
}

public static class IssuePriorities
{
    public const string Low = "Low";
    public const string Medium = "Medium";
    public const string High = "High";
    public const string Critical = "Critical";

    public static readonly string[] All = [Low, Medium, High, Critical];
}

public static class IssueStatus
{
    public const string Open = "Open";
    public const string InProgress = "In Progress";

    /// <summary>Waiting for something outside: a part, a supplier, an answer.</summary>
    public const string PendingAction = "Pending Action";
    public const string Resolved = "Resolved";
    public const string Closed = "Closed";
    public const string Cancelled = "Cancelled";

    public static readonly string[] All = [Open, InProgress, PendingAction, Resolved, Closed, Cancelled];

    /// <summary>Not closed or cancelled: work can still be done on it.</summary>
    public static bool IsActive(string? status) => status is not (Closed or Cancelled);
}

public static class IssueStages
{
    public const string Reported = "Reported";
    public const string Investigation = "Investigation";
    public const string RootCause = "Root Cause";
    public const string Capa = "CAPA";
    public const string Closure = "Closure";
    public const string Closed = "Closed";

    public static readonly string[] All = [Reported, Investigation, RootCause, Capa, Closure, Closed];

    /// <summary>Moves forward only: a later stage is kept.</summary>
    public static string Advance(string current, string next) =>
        Array.IndexOf(All, next) > Array.IndexOf(All, current) ? next : current;
}
