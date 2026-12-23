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

    /// <summary>Designation on screen.</summary>
    [BsonElement("job_title")]
    public string? JobTitle { get; set; }

    /// <summary>IANA or Windows time zone id, e.g. Asia/Kolkata; used to show times and to judge time-of-day rules for the user.</summary>
    [BsonElement("time_zone")]
    public string? TimeZone { get; set; }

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

    /// <summary>Set by automatic lockout (failed sign-ins): the lock ends by itself at this time. Null for a lock by an administrator.</summary>
    [BsonElement("locked_until")]
    public DateTime? LockedUntil { get; set; }

    /// <summary>Last time the check API granted this user something.</summary>
    [BsonElement("last_access_at")]
    public DateTime? LastAccessAt { get; set; }

    [BsonElement("last_login_at")]
    public DateTime? LastLoginAt { get; set; }

    [BsonElement("last_login_ip")]
    public string? LastLoginIp { get; set; }

    /// <summary>Failed sign-ins in a row (reset by a successful one or an unlock).</summary>
    [BsonElement("failed_login_count")]
    public int FailedLoginCount { get; set; }

    [BsonElement("last_failed_login_at")]
    public DateTime? LastFailedLoginAt { get; set; }

    /// <summary>Last password change reported by the sign-in service (for password expiry).</summary>
    [BsonElement("password_changed_at")]
    public DateTime? PasswordChangedAt { get; set; }

    [BsonElement("invitation")]
    public RbacInvitation? Invitation { get; set; }

    [BsonElement("password_reset")]
    public RbacPasswordReset? PasswordReset { get; set; }

    /// <summary>Since when each role is held (none for roles given before this was kept).</summary>
    [BsonElement("role_assignments")]
    public List<RbacRoleAssignment> RoleAssignments { get; set; } = [];

    /// <summary>Devices the user signed in from, or tried to.</summary>
    [BsonElement("devices")]
    public List<RbacDevice> Devices { get; set; } = [];

    /// <summary>Sessions started before this time are over ("Sign out all sessions").</summary>
    [BsonElement("sessions_ended_at")]
    public DateTime? SessionsEndedAt { get; set; }
}

public sealed class RbacRoleAssignment
{
    [BsonElement("role_code")]
    public string RoleCode { get; set; } = null!;

    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("by")]
    public string By { get; set; } = null!;
}

public sealed class RbacDevice
{
    /// <summary>As the sign-in service names it, or made from the browser's name ("ua-…"), which can't be approved.</summary>
    [BsonElement("id")]
    public string Id { get; set; } = null!;

    [BsonElement("user_agent")]
    public string? UserAgent { get; set; }

    [BsonElement("ip_addresses")]
    public List<string> IpAddresses { get; set; } = [];

    [BsonElement("first_seen_at")]
    public DateTime FirstSeenAt { get; set; }

    [BsonElement("last_seen_at")]
    public DateTime LastSeenAt { get; set; }

    [BsonElement("approved")]
    public bool Approved { get; set; }

    [BsonElement("approved_by")]
    public string? ApprovedBy { get; set; }
}

/// <summary>A password reset link; like an invitation only its token's hash is kept, and it works once.</summary>
public sealed class RbacPasswordReset
{
    [BsonElement("token_hash")]
    [System.Text.Json.Serialization.JsonIgnore]
    public string TokenHash { get; set; } = null!;

    [BsonElement("sent_at")]
    public DateTime SentAt { get; set; }

    [BsonElement("sent_by")]
    public string SentBy { get; set; } = null!;

    [BsonElement("expires_at")]
    public DateTime ExpiresAt { get; set; }

    [BsonElement("used_at")]
    public DateTime? UsedAt { get; set; }
}

/// <summary>
/// The invitation email: the user sets up their own sign-in through its link, so no password is ever entered by an
/// administrator. Only a SHA-256 hash of the token is kept; the token itself is in the link alone.
/// </summary>
public sealed class RbacInvitation
{
    [BsonElement("token_hash")]
    [System.Text.Json.Serialization.JsonIgnore]
    public string TokenHash { get; set; } = null!;

    /// <summary>See <see cref="RbacInvitationStatus"/>.</summary>
    [BsonElement("status")]
    public string Status { get; set; } = RbacInvitationStatus.Pending;

    [BsonElement("sent_at")]
    public DateTime SentAt { get; set; }

    [BsonElement("sent_by")]
    public string SentBy { get; set; } = null!;

    [BsonElement("expires_at")]
    public DateTime ExpiresAt { get; set; }

    [BsonElement("times_sent")]
    public int TimesSent { get; set; } = 1;

    [BsonElement("accepted_at")]
    public DateTime? AcceptedAt { get; set; }
}

public static class RbacInvitationStatus
{
    public const string Pending = "Pending";
    public const string Accepted = "Accepted";
    public const string Revoked = "Revoked";

    /// <summary>Not stored: a pending invitation past its expiry.</summary>
    public const string Expired = "Expired";

    public static readonly string[] All = [Pending, Accepted, Expired, Revoked];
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
