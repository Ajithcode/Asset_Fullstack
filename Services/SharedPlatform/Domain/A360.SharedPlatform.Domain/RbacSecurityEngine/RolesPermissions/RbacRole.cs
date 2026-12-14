using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.RbacSecurityEngine.RolesPermissions;

/// <summary>
/// A role: the actions it allows on each module and how far (every record, the user's sites, or their own records).
/// Full-access roles allow everything. A role may name roles it conflicts with (separation of duties): nobody holds both.
/// System roles (seeded) can't be deleted and keep full access. Status (BaseEntity): Active or Inactive — an inactive role
/// grants nothing.
/// </summary>
public sealed class RbacRole : BaseEntity
{
    /// <summary>Unique per client, ignoring case; users refer to roles by code.</summary>
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("is_system")]
    public bool IsSystem { get; set; }

    [BsonElement("full_access")]
    public bool FullAccess { get; set; }

    [BsonElement("permissions")]
    public List<RbacPermission> Permissions { get; set; } = [];

    /// <summary>Roles a holder of this role may not also hold.</summary>
    [BsonElement("conflicting_role_codes")]
    public List<string> ConflictingRoleCodes { get; set; } = [];
}

/// <summary>Actions allowed on one module, and their scope.</summary>
public sealed class RbacPermission
{
    [BsonElement("module_key")]
    public string ModuleKey { get; set; } = null!;

    [BsonElement("actions")]
    public List<string> Actions { get; set; } = [];

    /// <summary>See <see cref="RbacScopes"/>.</summary>
    [BsonElement("scope")]
    public string Scope { get; set; } = RbacScopes.All;
}

public static class RbacScopes
{
    /// <summary>Every record of the module.</summary>
    public const string All = "All";

    /// <summary>Records of the user's sites.</summary>
    public const string Site = "Site";

    /// <summary>Records the user owns.</summary>
    public const string Own = "Own";

    public static readonly string[] Ordered = [Own, Site, All];

    public static int Rank(string scope) => Array.IndexOf(Ordered, scope);
}

public static class RbacRoleStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];
}
