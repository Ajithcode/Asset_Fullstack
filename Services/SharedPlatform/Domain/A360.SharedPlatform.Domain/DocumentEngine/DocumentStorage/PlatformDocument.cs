using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.DocumentEngine.DocumentStorage;

/// <summary>
/// A stored document (manual, certificate, drawing, invoice …) of a client: its details, its current file version, who
/// may see it and how many records it is linked to. The files themselves are in GridFS (platform_document_files), one per
/// version. Named PlatformDocument because DocumentStorage is the namespace. Status (BaseEntity) Active / Archived.
/// </summary>
public sealed class PlatformDocument : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("title")]
    public string Title { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>Free text, e.g. Manual, Certificate, Drawing, Warranty, Invoice.</summary>
    [BsonElement("category")]
    public string? Category { get; set; }

    [BsonElement("tags")]
    public List<string> Tags { get; set; } = [];

    /// <summary>When the document stops being valid (certificates, warranties, permits); none: never.</summary>
    [BsonElement("expires_on")]
    public DateTime? ExpiresOn { get; set; }

    // The current version, copied here for lists.
    [BsonElement("current_version")]
    public int CurrentVersion { get; set; }

    [BsonElement("current_version_id")]
    public string CurrentVersionId { get; set; } = null!;

    [BsonElement("file_name")]
    public string FileName { get; set; } = null!;

    [BsonElement("content_type")]
    public string ContentType { get; set; } = null!;

    [BsonElement("extension")]
    public string Extension { get; set; } = null!;

    [BsonElement("size")]
    public long Size { get; set; }

    [BsonElement("sha256")]
    public string Sha256 { get; set; } = null!;

    // Check-out: while set, only this person (or a manager of the document) adds versions.
    [BsonElement("checked_out_by")]
    public string? CheckedOutBy { get; set; }

    [BsonElement("checked_out_keys")]
    public List<string> CheckedOutKeys { get; set; } = [];

    [BsonElement("checked_out_at")]
    public DateTime? CheckedOutAt { get; set; }

    // Access control.
    [BsonElement("owner")]
    public string Owner { get; set; } = null!;

    /// <summary>The owner's "user:{key}" keys, lower case.</summary>
    [BsonElement("owner_keys")]
    public List<string> OwnerKeys { get; set; } = [];

    /// <summary>Everyone (all users of the client with Shared Platform Services view) or Restricted (owner and grants only).</summary>
    [BsonElement("visibility")]
    public string Visibility { get; set; } = DocumentVisibility.Everyone;

    [BsonElement("grants")]
    public List<DocumentGrant> Grants { get; set; } = [];

    /// <summary>Owner and grant keys together ("user:…", "role:…"), for finding the documents a person may see.</summary>
    [BsonElement("access_keys")]
    public List<string> AccessKeys { get; set; } = [];

    [BsonElement("link_count")]
    public int LinkCount { get; set; }

    [BsonElement("revision")]
    public long Revision { get; set; } = 1;
}

public static class PlatformDocumentStatus
{
    public const string Active = "Active";
    public const string Archived = "Archived";

    public static readonly string[] All = [Active, Archived];
}
