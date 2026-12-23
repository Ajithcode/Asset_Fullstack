using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.DocumentEngine.VersionControl;

/// <summary>
/// One version of a document's file (1, 2, 3 …). Its file is never changed; restoring an old version adds a new version with
/// the same file. A deleted version keeps its number and file, but isn't shown. Status (BaseEntity) Current / Superseded.
/// </summary>
public sealed class DocumentVersion : BaseEntity
{
    [BsonElement("document_id")]
    public string DocumentId { get; set; } = null!;

    [BsonElement("number")]
    public int Number { get; set; }

    /// <summary>The file in GridFS (platform_document_files); restored versions share it.</summary>
    [BsonElement("file_id")]
    public string FileId { get; set; } = null!;

    [BsonElement("file_name")]
    public string FileName { get; set; } = null!;

    [BsonElement("content_type")]
    public string ContentType { get; set; } = null!;

    [BsonElement("size")]
    public long Size { get; set; }

    [BsonElement("sha256")]
    public string Sha256 { get; set; } = null!;

    [BsonElement("comment")]
    public string? Comment { get; set; }

    [BsonElement("uploaded_by")]
    public string UploadedBy { get; set; } = null!;

    [BsonElement("uploaded_at")]
    public DateTime UploadedAt { get; set; }

    /// <summary>The version this one brought back, when it was a restore.</summary>
    [BsonElement("restored_from")]
    public int? RestoredFrom { get; set; }

    // "v2.1": major.minor. Versions saved before labels have none (shown as v{Number}.0).
    [BsonElement("major")]
    public int? Major { get; set; }

    [BsonElement("minor")]
    public int? Minor { get; set; }

    [BsonElement("label")]
    public string? Label { get; set; }

    /// <summary>Minor or Major.</summary>
    [BsonElement("version_type")]
    public string? VersionType { get; set; }

    [BsonElement("change_summary")]
    public string? ChangeSummary { get; set; }

    [BsonElement("added")]
    public List<string> Added { get; set; } = [];

    [BsonElement("removed")]
    public List<string> Removed { get; set; } = [];

    [BsonElement("modified")]
    public List<string> Modified { get; set; } = [];

    /// <summary>Draft, Pending, Approved or Rejected; none (versions before approvals) counts as Approved.</summary>
    [BsonElement("approval_status")]
    public string? ApprovalStatus { get; set; }

    [BsonElement("decided_by")]
    public string? DecidedBy { get; set; }

    [BsonElement("decided_at")]
    public DateTime? DecidedAt { get; set; }

    [BsonElement("decision_comment")]
    public string? DecisionComment { get; set; }

    /// <summary>True when the version has no file of its own (it shares the file of the version it was made from).</summary>
    [BsonElement("file_shared")]
    public bool FileShared { get; set; }

    /// <summary>Put away by an approver (or because the client keeps no history): it can still be opened, and restored.</summary>
    [BsonElement("archived")]
    public bool Archived { get; set; }

    [BsonIgnore]
    public string DisplayLabel => Label ?? $"v{Major ?? Number}.{Minor ?? 0}";

    [BsonIgnore]
    public string EffectiveApproval => ApprovalStatus ?? DocumentApprovalStatus.Approved;
}

public static class DocumentVersionTypes
{
    public const string Minor = "Minor";
    public const string Major = "Major";

    public static readonly string[] All = [Minor, Major];
}

public static class DocumentApprovalStatus
{
    public const string Draft = "Draft";
    public const string Pending = "Pending";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";

    public static readonly string[] All = [Draft, Pending, Approved, Rejected];
}

public static class DocumentVersionStatus
{
    public const string Current = "Current";
    public const string Superseded = "Superseded";

    /// <summary>Not current yet (waiting for approval, a draft, or rejected).</summary>
    public const string Proposed = "Proposed";
}
