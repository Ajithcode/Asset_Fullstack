using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.RbacSecurityEngine.Security;

/// <summary>
/// A client's security settings (Authentication and Security Settings tabs, and the audit retention policy). One
/// document per client; defaults until someone saves. The engine enforces lockout, business hours, invitation expiry and
/// retention itself; password, MFA, SSO and session rules are published here for the sign-in service to apply (it also
/// checks passwords against them through the engine's validate endpoint).
/// </summary>
public sealed class RbacSecuritySettings
{
    /// <summary>The client id ("" for none).</summary>
    [BsonId]
    public string Key { get; set; } = "";

    [BsonElement("client_id")]
    public string? ClientId { get; set; }

    [BsonElement("password")]
    public RbacPasswordPolicy Password { get; set; } = new();

    [BsonElement("mfa")]
    public RbacMfaPolicy Mfa { get; set; } = new();

    [BsonElement("sso")]
    public RbacSsoSettings Sso { get; set; } = new();

    [BsonElement("session")]
    public RbacSessionPolicy Session { get; set; } = new();

    [BsonElement("lockout")]
    public RbacLockoutPolicy Lockout { get; set; } = new();

    [BsonElement("business_hours")]
    public RbacBusinessHours BusinessHours { get; set; } = new();

    [BsonElement("invitations")]
    public RbacInvitationPolicy Invitations { get; set; } = new();

    [BsonElement("audit_retention")]
    public RbacAuditRetention AuditRetention { get; set; } = new();

    /// <summary>Time zone of new users and of times shown when a user has none.</summary>
    [BsonElement("default_time_zone")]
    public string DefaultTimeZone { get; set; } = "UTC";

    /// <summary>Trusted IP ranges: roles work only from these; empty: from anywhere.</summary>
    [BsonElement("trusted_networks")]
    public List<string> TrustedNetworks { get; set; } = [];

    /// <summary>A device nobody approved can't sign in (needs the sign-in service to name the device).</summary>
    [BsonElement("approve_new_devices")]
    public bool ApproveNewDevices { get; set; }

    /// <summary>Email the administrators when somebody's roles or a role's permissions change.</summary>
    [BsonElement("notify_privilege_change")]
    public bool NotifyPrivilegeChange { get; set; }

    /// <summary>Personal fields are masked for roles whose data scope isn't HR or personal data.</summary>
    [BsonElement("mask_personal_data")]
    public bool MaskPersonalData { get; set; }

    [BsonElement("updated_at")]
    public DateTime? UpdatedAt { get; set; }

    [BsonElement("updated_by")]
    public string? UpdatedBy { get; set; }
}

public sealed class RbacPasswordPolicy
{
    [BsonElement("min_length")]
    public int MinLength { get; set; } = 8;

    [BsonElement("require_uppercase")]
    public bool RequireUppercase { get; set; } = true;

    [BsonElement("require_lowercase")]
    public bool RequireLowercase { get; set; } = true;

    [BsonElement("require_digit")]
    public bool RequireDigit { get; set; } = true;

    [BsonElement("require_symbol")]
    public bool RequireSymbol { get; set; } = true;

    /// <summary>The password may not contain the user name or the part of the email before '@'.</summary>
    [BsonElement("disallow_user_name")]
    public bool DisallowUserName { get; set; } = true;

    /// <summary>Days before a password must change; 0: never.</summary>
    [BsonElement("expiry_days")]
    public int ExpiryDays { get; set; } = 90;

    /// <summary>Previous passwords that can't be used again; 0: no check.</summary>
    [BsonElement("history_count")]
    public int HistoryCount { get; set; } = 5;
}

public sealed class RbacMfaPolicy
{
    /// <summary>See <see cref="RbacMfaEnforcement"/>.</summary>
    [BsonElement("enforcement")]
    public string Enforcement { get; set; } = RbacMfaEnforcement.PerUser;

    /// <summary>With <see cref="RbacMfaEnforcement.Roles"/>: holders of these roles must use MFA.</summary>
    [BsonElement("role_codes")]
    public List<string> RoleCodes { get; set; } = [];

    /// <summary>See <see cref="RbacMfaMethods"/>.</summary>
    [BsonElement("methods")]
    public List<string> Methods { get; set; } = [RbacMfaMethods.AuthenticatorApp, RbacMfaMethods.Email];

    /// <summary>Days a device stays trusted after MFA; 0: ask every sign-in.</summary>
    [BsonElement("remember_device_days")]
    public int RememberDeviceDays { get; set; } = 30;
}

public static class RbacMfaEnforcement
{
    /// <summary>Only users marked "Require multi-factor authentication".</summary>
    public const string PerUser = "PerUser";

    /// <summary>Users marked, and holders of the listed roles.</summary>
    public const string Roles = "Roles";

    public const string Everyone = "Everyone";

    public static readonly string[] All = [PerUser, Roles, Everyone];
}

public static class RbacMfaMethods
{
    public const string AuthenticatorApp = "AuthenticatorApp";
    public const string Email = "Email";
    public const string Sms = "Sms";

    /// <summary>Fingerprint or face on the user's own device.</summary>
    public const string Biometric = "Biometric";

    public static readonly string[] All = [AuthenticatorApp, Email, Sms, Biometric];
}

/// <summary>Single sign-on with the client's identity provider. Secrets are kept by the sign-in service, never here.</summary>
public sealed class RbacSsoSettings
{
    [BsonElement("enabled")]
    public bool Enabled { get; set; }

    /// <summary>See <see cref="RbacSsoProviders"/>.</summary>
    [BsonElement("provider")]
    public string? Provider { get; set; }

    /// <summary>Text of the sign-in button, e.g. "Sign in with Contoso".</summary>
    [BsonElement("display_name")]
    public string? DisplayName { get; set; }

    /// <summary>OpenID Connect authority or SAML metadata URL (https).</summary>
    [BsonElement("metadata_url")]
    public string? MetadataUrl { get; set; }

    /// <summary>The application's client id at the provider.</summary>
    [BsonElement("client_identifier")]
    public string? ClientIdentifier { get; set; }

    /// <summary>Email domains that sign in through SSO, e.g. contoso.com.</summary>
    [BsonElement("domains")]
    public List<string> Domains { get; set; } = [];

    /// <summary>Users may still sign in with a password (off: SSO only, except administrators).</summary>
    [BsonElement("allow_password_sign_in")]
    public bool AllowPasswordSignIn { get; set; } = true;

    /// <summary>Unknown users from the provider are added with <see cref="DefaultRoleCode"/>.</summary>
    [BsonElement("auto_provision")]
    public bool AutoProvision { get; set; }

    [BsonElement("default_role_code")]
    public string? DefaultRoleCode { get; set; }
}

public static class RbacSsoProviders
{
    public const string MicrosoftEntra = "MicrosoftEntra";
    public const string Google = "Google";
    public const string Okta = "Okta";
    public const string Oidc = "Oidc";
    public const string Saml = "Saml";

    public static readonly string[] All = [MicrosoftEntra, Google, Okta, Oidc, Saml];
}

public sealed class RbacSessionPolicy
{
    /// <summary>Sign out after this many minutes without activity.</summary>
    [BsonElement("idle_timeout_minutes")]
    public int IdleTimeoutMinutes { get; set; } = 30;

    /// <summary>Sign in again after this many hours whatever the activity.</summary>
    [BsonElement("absolute_timeout_hours")]
    public int AbsoluteTimeoutHours { get; set; } = 12;

    /// <summary>Sessions one user may have at once; 0: no limit.</summary>
    [BsonElement("max_concurrent_sessions")]
    public int MaxConcurrentSessions { get; set; }
}

public sealed class RbacLockoutPolicy
{
    [BsonElement("enabled")]
    public bool Enabled { get; set; } = true;

    /// <summary>Failed sign-ins in a row that lock the user.</summary>
    [BsonElement("max_failed_attempts")]
    public int MaxFailedAttempts { get; set; } = 5;

    /// <summary>Failures further apart than this start the count again.</summary>
    [BsonElement("reset_after_minutes")]
    public int ResetAfterMinutes { get; set; } = 15;

    /// <summary>How long the lock lasts; 0: until an administrator unlocks.</summary>
    [BsonElement("lockout_minutes")]
    public int LockoutMinutes { get; set; } = 30;
}

/// <summary>The hours "business hours" time rules mean for this client.</summary>
public sealed class RbacBusinessHours
{
    [BsonElement("days")]
    public List<DayOfWeek> Days { get; set; } = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    [BsonElement("start")]
    public string Start { get; set; } = "09:00";

    [BsonElement("end")]
    public string End { get; set; } = "18:00";

    [BsonElement("time_zone")]
    public string TimeZone { get; set; } = "UTC";
}

public sealed class RbacInvitationPolicy
{
    /// <summary>Hours an invitation link works.</summary>
    [BsonElement("expiry_hours")]
    public int ExpiryHours { get; set; } = 72;
}

/// <summary>
/// How long audit entries are kept. Older ones are removed daily (the chain stays verifiable from a checkpoint); before
/// that they may move to the archive, where they can still be read.
/// </summary>
public sealed class RbacAuditRetention
{
    [BsonElement("enabled")]
    public bool Enabled { get; set; }

    [BsonElement("retention_days")]
    public int RetentionDays { get; set; } = 365;

    [BsonElement("archive_enabled")]
    public bool ArchiveEnabled { get; set; }

    [BsonElement("archive_after_days")]
    public int ArchiveAfterDays { get; set; } = 90;

    [BsonElement("last_archived")]
    public long LastArchived { get; set; }

    [BsonElement("last_applied_at")]
    public DateTime? LastAppliedAt { get; set; }

    [BsonElement("last_removed")]
    public long LastRemoved { get; set; }
}
