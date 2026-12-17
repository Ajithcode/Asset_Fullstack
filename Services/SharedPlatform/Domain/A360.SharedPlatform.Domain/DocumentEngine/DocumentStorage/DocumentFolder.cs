using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.DocumentEngine.DocumentStorage;

/// <summary>
/// A folder of Document Storage ("Organization Documents › Policies"). Shared folders (no client) are the defaults every
/// client sees; clients add their own anywhere in the tree. A folder's place (parent) is fixed once made; its name may
/// change. Status (BaseEntity) Active / Inactive (no new uploads).
/// </summary>
public sealed class DocumentFolder : BaseEntity
{
    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("parent_id")]
    public string? ParentId { get; set; }

    /// <summary>The folders above it, top first.</summary>
    [BsonElement("ancestor_ids")]
    public List<string> AncestorIds { get; set; } = [];

    /// <summary>"Organization Documents / Policies".</summary>
    [BsonElement("path")]
    public string Path { get; set; } = null!;

    [BsonElement("sort_order")]
    public int SortOrder { get; set; }

    /// <summary>Key of a seeded default folder (e.g. "org/policies"), so seeding never doubles it.</summary>
    [BsonElement("seed_key")]
    public string? SeedKey { get; set; }
}

public static class DocumentFolderStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];
}
