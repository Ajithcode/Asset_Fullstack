using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.DocumentEngine.Governance;

/// <summary>
/// A detail the client wants on its documents (Metadata &amp; Indexing), e.g. Contract Number. The values are on the
/// documents (<see cref="DocumentMetadataValue"/>); those of indexed fields are found by the document search.
/// </summary>
public sealed class DocumentMetadataField : BaseEntity
{
    [BsonElement("name")]
    public string Name { get; set; } = null!;

    /// <summary>Text, Number, Date, List or Boolean.</summary>
    [BsonElement("type")]
    public string Type { get; set; } = DocumentMetadataTypes.Text;

    [BsonElement("required")]
    public bool Required { get; set; }

    [BsonElement("indexed")]
    public bool Indexed { get; set; }

    /// <summary>"All", or the folders and document types it is for, separated by commas ("HR, Contract").</summary>
    [BsonElement("used_in")]
    public string UsedIn { get; set; } = DocumentMetadataTypes.Everywhere;

    /// <summary>True for documents in a folder (or below one) or of a type that <see cref="UsedIn"/> names.</summary>
    public bool AppliesTo(string? folderPath, string? documentType)
    {
        var names = UsedIn.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (names.Length == 0 || names.Contains(DocumentMetadataTypes.Everywhere, StringComparer.OrdinalIgnoreCase)) return true;
        var places = (folderPath ?? "").Split(" / ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Append(documentType?.Trim() ?? "");
        return places.Any(p => names.Contains(p, StringComparer.OrdinalIgnoreCase));
    }
}

public static class DocumentMetadataTypes
{
    public const string Everywhere = "All";
    public const string Text = "Text";
    public const string Number = "Number";
    public const string Date = "Date";
    public const string List = "List";
    public const string Boolean = "Boolean";

    public static readonly string[] All = [Text, Number, Date, List, Boolean];
}

public sealed class DocumentMetadataValue
{
    [BsonElement("field_id")]
    public string FieldId { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("value")]
    public string Value { get; set; } = null!;
}

/// <summary>
/// How long documents of a type are kept, counted from when they were added, and what happens then. Applied by
/// "Run Archival". While on legal hold, nothing happens to them and nobody can delete them. Status (BaseEntity) Active / Draft.
/// </summary>
public sealed class DocumentRetentionPolicy : BaseEntity
{
    [BsonElement("name")]
    public string Name { get; set; } = null!;

    /// <summary>The document type, or "Any" for the types without a policy of their own.</summary>
    [BsonElement("document_type")]
    public string DocumentType { get; set; } = null!;

    [BsonElement("years")]
    public int Years { get; set; }

    /// <summary>Archive, Delete or Review.</summary>
    [BsonElement("after")]
    public string After { get; set; } = DocumentRetentionActions.Archive;

    [BsonElement("legal_hold")]
    public bool LegalHold { get; set; }
}

public static class DocumentRetentionActions
{
    public const string AnyType = "Any";
    public const string Archive = "Archive";
    public const string Delete = "Delete";
    public const string Review = "Review";

    public static readonly string[] All = [Archive, Delete, Review];
}

public static class DocumentRetentionStatus
{
    public const string Active = "Active";
    public const string Draft = "Draft";

    public static readonly string[] All = [Active, Draft];
}

/// <summary>A client's Document Engine settings (one per client); what is left out follows the service's configuration.</summary>
public sealed class DocumentEngineOptions : BaseEntity
{
    [BsonElement("max_file_size_mb")]
    public int? MaxFileSizeMb { get; set; }

    /// <summary>With the dot, lower case.</summary>
    [BsonElement("extensions")]
    public List<string>? Extensions { get; set; }

    /// <summary>False: a version is archived as soon as another one takes its place.</summary>
    [BsonElement("keep_history")]
    public bool KeepHistory { get; set; } = true;

    /// <summary>False: everyone who may edit a document may publish versions of it without an approver.</summary>
    [BsonElement("approval_required")]
    public bool ApprovalRequired { get; set; } = true;

    /// <summary>Years until documents without a retention policy are archived; none: they are kept.</summary>
    [BsonElement("default_retention_years")]
    public int? DefaultRetentionYears { get; set; }
}
