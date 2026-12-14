using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.RbacSecurityEngine.Users;

/// <summary>
/// A person known to the RBAC &amp; Security Engine: who they are, the roles they hold, the sites they may act on and when
/// their access is valid. The engine's own register (separate from Administration › User Management): it decides access
/// only for callers that ask its check API. Status (BaseEntity): see <see cref="RbacUserStatus"/>.
/// </summary>
public sealed class RbacUser : BaseEntity
{
    [BsonElement("number")]
    public string Number { get; set; } = null!;

    /// <summary>Unique per client, ignoring case.</summary>
    [BsonElement("user_name")]
    public string UserName { get; set; } = null!;

    [BsonElement("full_name")]
    public string FullName { get; set; } = null!;

    /// <summary>Unique per client, ignoring case.</summary>
    [BsonElement("email")]
    public string Email { get; set; } = null!;

    [BsonElement("phone")]
    public string? Phone { get; set; }

    [BsonElement("department")]
    public string? Department { get; set; }

    [BsonElement("job_title")]
    public string? JobTitle { get; set; }

    /// <summary>The user's id elsewhere (e.g. Administration › User Management), for reference only.</summary>
    [BsonElement("external_ref")]
    public string? ExternalRef { get; set; }

    /// <summary>Codes of the roles held (see RbacRole.Code).</summary>
    [BsonElement("role_codes")]
    public List<string> RoleCodes { get; set; } = [];

    /// <summary>Sites the user may act on where a permission is site-scoped; empty: none (or every site with <see cref="AllSites"/>).</summary>
    [BsonElement("site_ids")]
    public List<string> SiteIds { get; set; } = [];

    [BsonElement("all_sites")]
    public bool AllSites { get; set; }

    /// <summary>Access only from / until these times (UTC), e.g. for contractors.</summary>
    [BsonElement("valid_from")]
    public DateTime? ValidFrom { get; set; }

    [BsonElement("valid_until")]
    public DateTime? ValidUntil { get; set; }

    [BsonElement("mfa_required")]
    public bool MfaRequired { get; set; }

    [BsonElement("locked_at")]
    public DateTime? LockedAt { get; set; }

    [BsonElement("locked_by")]
    public string? LockedBy { get; set; }

    [BsonElement("lock_reason")]
    public string? LockReason { get; set; }

    /// <summary>Last time the check API granted this user something.</summary>
    [BsonElement("last_access_at")]
    public DateTime? LastAccessAt { get; set; }
}

public static class RbacUserStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    /// <summary>Locked by an administrator (with a reason); unlocking returns it to Active.</summary>
    public const string Locked = "Locked";

    public static readonly string[] All = [Active, Inactive, Locked];

    /// <summary>Set by hand on save; Locked only through lock / unlock.</summary>
    public static readonly string[] Editable = [Active, Inactive];
}
