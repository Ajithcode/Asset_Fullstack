using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.RbacSecurityEngine.AuditLog;

/// <summary>
/// One line of the security audit trail: who did what to which record, with the fields changed. Written for every change
/// made in the engine, for denied access checks, and by modules that send their own. Never changed or deleted. Entries of
/// a client form a hash chain (each hash covers the entry and the previous hash, numbered by <see cref="Sequence"/>), so a
/// changed, removed or reordered entry shows up when the chain is verified.
/// </summary>
public sealed class RbacAuditEntry
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = null!;

    /// <summary>Chain of this client ("" for entries without one).</summary>
    [BsonElement("chain")]
    public string Chain { get; set; } = "";

    [BsonElement("client_id")]
    public string? ClientId { get; set; }

    /// <summary>1, 2, 3, … per chain, no gaps.</summary>
    [BsonElement("sequence")]
    public long Sequence { get; set; }

    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("actor")]
    public string Actor { get; set; } = null!;

    [BsonElement("actor_is_service")]
    public bool ActorIsService { get; set; }

    /// <summary>See <see cref="RbacAuditCategories"/>.</summary>
    [BsonElement("category")]
    public string Category { get; set; } = null!;

    /// <summary>e.g. Created, Updated, Deleted, RolesAssigned, Locked, AccessDenied.</summary>
    [BsonElement("action")]
    public string Action { get; set; } = null!;

    /// <summary>See <see cref="RbacAuditOutcomes"/>.</summary>
    [BsonElement("outcome")]
    public string Outcome { get; set; } = RbacAuditOutcomes.Success;

    /// <summary>The module the entry is about (a sending module, or the module of a checked permission).</summary>
    [BsonElement("module")]
    public string? Module { get; set; }

    [BsonElement("entity_type")]
    public string? EntityType { get; set; }

    [BsonElement("entity_id")]
    public string? EntityId { get; set; }

    [BsonElement("entity_name")]
    public string? EntityName { get; set; }

    [BsonElement("details")]
    public string? Details { get; set; }

    [BsonElement("changes")]
    public List<RbacAuditChange> Changes { get; set; } = [];

    [BsonElement("ip_address")]
    public string? IpAddress { get; set; }

    [BsonElement("user_agent")]
    public string? UserAgent { get; set; }

    /// <summary>Hex SHA-256 of the previous entry's hash and this entry's content.</summary>
    [BsonElement("hash")]
    public string Hash { get; set; } = null!;

    [BsonElement("previous_hash")]
    public string PreviousHash { get; set; } = null!;
}

public sealed class RbacAuditChange
{
    [BsonElement("field")]
    public string Field { get; set; } = null!;

    [BsonElement("before")]
    public string? Before { get; set; }

    [BsonElement("after")]
    public string? After { get; set; }
}

public static class RbacAuditCategories
{
    public const string User = "User";
    public const string Role = "Role";
    public const string Module = "Module";
    public const string Access = "Access";
    public const string Policy = "Policy";
    public const string Authentication = "Authentication";
    public const string Settings = "Settings";

    /// <summary>Sent by another module.</summary>
    public const string External = "External";

    public static readonly string[] All = [User, Role, Module, Access, Policy, Authentication, Settings, External];

    /// <summary>Changes administrators make to security (the "Admin Actions" tile).</summary>
    public static readonly string[] Administrative = [User, Role, Module, Policy, Settings];

    /// <summary>The area shown in the Module / Area column.</summary>
    public static string AreaOf(string category, string? module) => category switch
    {
        User => "Users",
        Role => "Roles & Permissions",
        Module => "Module Access",
        Policy => "Access Policy",
        Authentication => "Authentication",
        Settings => "Security Settings",
        Access => module ?? "Access Check",
        _ => module ?? "External"
    };
}

/// <summary>
/// Where a chain starts after the retention policy removed its oldest entries: verification begins at
/// <see cref="FirstSequence"/> and expects its previous hash to be <see cref="AnchorHash"/>. Each purge moves it forward
/// and is itself written to the chain.
/// </summary>
public sealed class RbacAuditCheckpoint
{
    [BsonId]
    public string Chain { get; set; } = null!;

    [BsonElement("first_sequence")]
    public long FirstSequence { get; set; }

    [BsonElement("anchor_hash")]
    public string AnchorHash { get; set; } = null!;

    [BsonElement("purged_total")]
    public long PurgedTotal { get; set; }

    [BsonElement("last_purged_at")]
    public DateTime LastPurgedAt { get; set; }

    [BsonElement("last_purged_by")]
    public string LastPurgedBy { get; set; } = null!;
}

public static class RbacAuditOutcomes
{
    public const string Success = "Success";
    public const string Denied = "Denied";
    public const string Failed = "Failed";

    public static readonly string[] All = [Success, Denied, Failed];
}
