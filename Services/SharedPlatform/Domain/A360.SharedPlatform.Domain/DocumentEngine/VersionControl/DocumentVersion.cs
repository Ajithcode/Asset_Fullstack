using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.DocumentEngine.VersionControl;

/// <summary>
/// One version of a document's file (1, 2, 3 …). Versions are never changed or removed; restoring an old version adds a
/// new version with the same file. Status (BaseEntity) Current / Superseded.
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
}

public static class DocumentVersionStatus
{
    public const string Current = "Current";
    public const string Superseded = "Superseded";
}
