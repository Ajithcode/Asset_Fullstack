using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.RbacSecurityEngine.ModuleAccess;

/// <summary>
/// A module access is granted on, and the actions it knows (view, create, edit, delete, approve, export, or its own).
/// The standard modules are seeded (shared, no client); a client may add its own. A disabled module grants nobody
/// anything, whatever their roles. Status (BaseEntity): Enabled or Disabled.
/// </summary>
public sealed class RbacModule : BaseEntity
{
    /// <summary>e.g. asset-management; lower case letters, digits and '-'. Unique per client.</summary>
    [BsonElement("key")]
    public string Key { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>Grouping on screen, e.g. Operations, Platform.</summary>
    [BsonElement("category")]
    public string? Category { get; set; }

    [BsonElement("actions")]
    public List<string> Actions { get; set; } = [];

    [BsonElement("is_system")]
    public bool IsSystem { get; set; }

    [BsonElement("sort_order")]
    public int SortOrder { get; set; }
}

/// <summary>A client switching a shared module off (or on again) for itself.</summary>
public sealed class RbacModuleSetting
{
    [BsonId]
    [BsonRepresentation(MongoDB.Bson.BsonType.ObjectId)]
    public string Id { get; set; } = null!;

    [BsonElement("client_id")]
    public string? ClientId { get; set; }

    [BsonElement("module_key")]
    public string ModuleKey { get; set; } = null!;

    [BsonElement("enabled")]
    public bool Enabled { get; set; }

    [BsonElement("updated_at")]
    public DateTime UpdatedAt { get; set; }

    [BsonElement("updated_by")]
    public string UpdatedBy { get; set; } = null!;
}

public static class RbacModuleStatus
{
    public const string Enabled = "Enabled";
    public const string Disabled = "Disabled";

    public static readonly string[] All = [Enabled, Disabled];
}

public static class RbacActions
{
    public const string View = "view";
    public const string Create = "create";
    public const string Edit = "edit";
    public const string Delete = "delete";
    public const string Approve = "approve";
    public const string Export = "export";

    public static readonly string[] Standard = [View, Create, Edit, Delete, Approve, Export];
}
