using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.SignatureEngine.DigitalSignature;

/// <summary>
/// What is signed or stamped: a version of a Document Engine document, or a record of any module. <c>ContentHash</c>
/// (SHA-256, hex) ties the signature to the exact content: the document version's file, or the record content the module
/// passed. A record signed without content is tied to its identity only (<c>ContentBound</c> false).
/// </summary>
public sealed class SignatureSubject
{
    /// <summary>Document or Record.</summary>
    [BsonElement("kind")]
    public string Kind { get; set; } = null!;

    [BsonElement("document_id")]
    public string? DocumentId { get; set; }

    [BsonElement("document_code")]
    public string? DocumentCode { get; set; }

    [BsonElement("document_version")]
    public int? DocumentVersion { get; set; }

    [BsonElement("module")]
    public string? Module { get; set; }

    [BsonElement("record_type")]
    public string? RecordType { get; set; }

    [BsonElement("record_id")]
    public string? RecordId { get; set; }

    /// <summary>Number people know the record or document by (WO-2026-001, DOC-000012).</summary>
    [BsonElement("reference")]
    public string? Reference { get; set; }

    [BsonElement("title")]
    public string? Title { get; set; }

    [BsonElement("content_hash")]
    public string ContentHash { get; set; } = null!;

    [BsonElement("content_bound")]
    public bool ContentBound { get; set; }

    /// <summary>One string per subject (and document version), for finding a subject's signatures.</summary>
    [BsonElement("key")]
    public string Key { get; set; } = null!;
}

public static class SignatureSubjectKinds
{
    public const string Document = "Document";
    public const string Record = "Record";

    public static readonly string[] All = [Document, Record];
}
