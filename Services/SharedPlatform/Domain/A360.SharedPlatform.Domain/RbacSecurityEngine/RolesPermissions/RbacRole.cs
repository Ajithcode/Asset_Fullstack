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

    /// <summary>Where, when and on which data the role's permissions apply (Data Access tab).</summary>
    [BsonElement("data_access")]
    public RbacDataAccess DataAccess { get; set; } = new();

    /// <summary>Fields the role sees hidden or read-only (Field Rules tab); fields not listed follow the module permission.</summary>
    [BsonElement("field_rules")]
    public List<RbacFieldRule> FieldRules { get; set; } = [];
}

/// <summary>
/// Limits on a role's permissions: which sites (organization scope), which class of data, from which networks and at
/// which times. Outside them the role grants nothing (the user's other roles still count).
/// </summary>
public sealed class RbacDataAccess
{
    /// <summary>See <see cref="RbacOrganizationScopes"/>.</summary>
    [BsonElement("organization_scope")]
    public string OrganizationScope { get; set; } = RbacOrganizationScopes.AllSites;

    /// <summary>With <see cref="RbacOrganizationScopes.SpecificSites"/>: the only sites the role acts on.</summary>
    [BsonElement("site_ids")]
    public List<string> SiteIds { get; set; } = [];

    /// <summary>See <see cref="RbacDataScopes"/>; reported to the calling module, which filters its records by it.</summary>
    [BsonElement("data_scope")]
    public string DataScope { get; set; } = RbacDataScopes.AllData;

    /// <summary>IPv4 / IPv6 addresses or CIDR ranges the role may be used from; empty: not configured (anywhere).</summary>
    [BsonElement("ip_ranges")]
    public List<string> IpRanges { get; set; } = [];

    [BsonElement("time_access")]
    public RbacTimeWindow TimeAccess { get; set; } = new();
}

/// <summary>When something applies: always (24 × 7), the client's business hours, or chosen days and hours.</summary>
public sealed class RbacTimeWindow
{
    /// <summary>See <see cref="RbacTimeModes"/>.</summary>
    [BsonElement("mode")]
    public string Mode { get; set; } = RbacTimeModes.Always;

    /// <summary>Custom: days of the week (Monday … Sunday).</summary>
    [BsonElement("days")]
    public List<DayOfWeek> Days { get; set; } = [];

    /// <summary>Custom: "HH:mm" (24 h). An end before the start runs past midnight.</summary>
    [BsonElement("start")]
    public string? Start { get; set; }

    [BsonElement("end")]
    public string? End { get; set; }

    /// <summary>Custom: time zone of the hours (IANA or Windows id); UTC when empty.</summary>
    [BsonElement("time_zone")]
    public string? TimeZone { get; set; }
}

public static class RbacTimeModes
{
    /// <summary>24 × 7.</summary>
    public const string Always = "Always";

    /// <summary>The client's business hours (Security Settings).</summary>
    public const string BusinessHours = "BusinessHours";

    public const string Custom = "Custom";

    public static readonly string[] All = [Always, BusinessHours, Custom];
}

public static class RbacOrganizationScopes
{
    public const string AllSites = "AllSites";

    /// <summary>The sites assigned to each user.</summary>
    public const string AssignedSites = "AssignedSites";

    /// <summary>Only the sites listed on the role.</summary>
    public const string SpecificSites = "SpecificSites";

    public static readonly string[] All = [AllSites, AssignedSites, SpecificSites];
}

public static class RbacDataScopes
{
    public const string AllData = "AllData";
    public const string OperationalData = "OperationalData";
    public const string FinancialData = "FinancialData";
    public const string PersonalData = "PersonalData";
    public const string MaintenanceData = "MaintenanceData";
    public const string HrData = "HrData";
    public const string InventoryData = "InventoryData";
    public const string NonConfidentialData = "NonConfidentialData";

    /// <summary>Only records the user created or owns.</summary>
    public const string OwnData = "OwnData";

    public static readonly string[] All = [AllData, OperationalData, MaintenanceData, FinancialData, HrData, InventoryData, PersonalData, NonConfidentialData, OwnData];

    /// <summary>Roles for HR work: they see personal data when it is masked for the others (Security Settings).</summary>
    public static bool SeesPersonalData(string? scope) => scope is HrData or PersonalData;
}

/// <summary>How a role sees one field of a module's records.</summary>
public sealed class RbacFieldRule
{
    [BsonElement("module_key")]
    public string ModuleKey { get; set; } = null!;

    [BsonElement("field")]
    public string Field { get; set; } = null!;

    /// <summary>See <see cref="RbacFieldAccess"/>.</summary>
    [BsonElement("access")]
    public string Access { get; set; } = RbacFieldAccess.ReadOnly;
}

public static class RbacFieldAccess
{
    public const string Hidden = "Hidden";

    /// <summary>Shown in part only, e.g. •••• 1234; never editable.</summary>
    public const string Masked = "Masked";

    public const string ReadOnly = "ReadOnly";
    public const string Editable = "Editable";

    /// <summary>Narrowest first.</summary>
    public static readonly string[] Ordered = [Hidden, Masked, ReadOnly, Editable];

    public static int Rank(string access) => Array.IndexOf(Ordered, access);
}

/// <summary>Actions allowed on one module, and their scope.</summary>
public sealed class RbacPermission
{
    [BsonElement("module_key")]
    public string ModuleKey { get; set; } = null!;

    /// <summary>None: only for a sub-module, which then allows nothing although its parent module does.</summary>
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
