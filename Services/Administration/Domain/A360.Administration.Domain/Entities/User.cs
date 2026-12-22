using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Administration.Domain.Entities;

// Account status (Active, Pending, Suspended) is stored in BaseEntity.Status.
[BsonIgnoreExtraElements]
public sealed class User : BaseEntity
{
    // Business identifier exposed to clients; kept separate from the Mongo _id.
    [BsonElement("user_id")]
    public string UserId { get; set; } = string.Empty;

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("username")]
    public string Username { get; set; } = string.Empty;

    // URL of the profile picture, typically returned by the Media service upload.
    [BsonElement("image")]
    public string? Image { get; set; }

    [BsonElement("email")]
    public string Email { get; set; } = string.Empty;

    [BsonElement("employee_id")]
    public string? EmployeeId { get; set; }

    [BsonElement("department")]
    public string? Department { get; set; }

    [BsonElement("job_title")]
    public string? JobTitle { get; set; }

    [BsonElement("phone")]
    public string? Phone { get; set; }

    [BsonElement("location")]
    public string? Location { get; set; }

    [BsonElement("time_zone")]
    public string? TimeZone { get; set; }

    [BsonElement("primary_role")]
    public string PrimaryRole { get; set; } = string.Empty;

    [BsonElement("secondary_roles")]
    public List<string> SecondaryRoles { get; set; } = [];

    // "All Locations" or a specific location.
    [BsonElement("access_scope")]
    public string? AccessScope { get; set; }

    /// <summary>Site ids the user may transact on (Movement &amp; Custody and other scoped modules); empty = every site.</summary>
    [BsonElement("site_scope")]
    public List<string> SiteScope { get; set; } = [];

    /// <summary>Asset categories the user may transact on; empty = every category.</summary>
    [BsonElement("category_scope")]
    public List<string> CategoryScope { get; set; } = [];

    [BsonElement("mfa_enabled")]
    public bool MfaEnabled { get; set; }

    [BsonElement("module_access")]
    public List<string> ModuleAccess { get; set; } = [];

    [BsonElement("last_login_at")]
    public DateTime? LastLoginAt { get; set; }

    // Id of the sign-in account in the UserAccount service; the password lives there (hashed), never here.
    [BsonElement("login_account_id")]
    public string? LoginAccountId { get; set; }

    // SHA-256 (hex) of the invitation token e-mailed to the user; the token itself is never stored.
    [BsonElement("invite_token_hash")]
    public string? InviteTokenHash { get; set; }

    [BsonElement("invite_expires_at")]
    public DateTime? InviteExpiresAt { get; set; }

    [BsonElement("invited_at")]
    public DateTime? InvitedAt { get; set; }
}
