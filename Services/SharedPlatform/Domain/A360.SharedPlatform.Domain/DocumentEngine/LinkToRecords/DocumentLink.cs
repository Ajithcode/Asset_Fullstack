using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.DocumentEngine.LinkToRecords;

/// <summary>
/// A document attached to a record of any module (an asset, a work order, a contract …). One document may be linked to
/// many records and a record may have many documents; a document is linked to a record once. Status (BaseEntity) Active
/// (also when none) or Inactive: still listed on the record, but no longer in use there.
/// </summary>
public sealed class DocumentLink : BaseEntity
{
    [BsonElement("document_id")]
    public string DocumentId { get; set; } = null!;

    [BsonElement("document_code")]
    public string DocumentCode { get; set; } = null!;

    [BsonElement("module")]
    public string Module { get; set; } = null!;

    [BsonElement("record_type")]
    public string RecordType { get; set; } = null!;

    /// <summary>The module's id of the record.</summary>
    [BsonElement("record_id")]
    public string RecordId { get; set; } = null!;

    /// <summary>The record's number shown to people, e.g. WO-2026-001.</summary>
    [BsonElement("reference")]
    public string? Reference { get; set; }

    [BsonElement("title")]
    public string? Title { get; set; }

    /// <summary>Why the document is on the record, e.g. Manual, Warranty, Photo, Report.</summary>
    [BsonElement("purpose")]
    public string? Purpose { get; set; }

    [BsonElement("linked_by")]
    public string LinkedBy { get; set; } = null!;

    [BsonElement("linked_at")]
    public DateTime LinkedAt { get; set; }

    /// <summary>Where the link was made from ("Assets", "Maintenance", "Work Order" …); none: the record's own module.</summary>
    [BsonElement("linked_from")]
    public string? LinkedFrom { get; set; }

    /// <summary>What the module says about the record for the header (Category, Site / Location, Image …).</summary>
    [BsonElement("record_info")]
    public Dictionary<string, string> RecordInfo { get; set; } = [];
}

public static class DocumentLinkStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];
}
