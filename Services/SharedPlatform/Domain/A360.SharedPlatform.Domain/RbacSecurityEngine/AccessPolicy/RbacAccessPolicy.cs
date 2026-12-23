using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.RbacSecurityEngine.AccessPolicy;

/// <summary>
/// An access policy rule (Access Policy tab), e.g. "Office network only for admins" or "Finance access in business hours".
/// It applies to every role or to the roles listed, and limits what those roles grant:
/// <list type="bullet">
/// <item>IP restriction — Allow: the roles work only from these networks. Deny: never from them.</item>
/// <item>Time access — Allow: the roles work only in this window. Deny: never in it.</item>
/// <item>Data scope — on fields of a module. Allow: only holders of the roles see them. Deny: holders don't.</item>
/// <item>Session — holders have at most <see cref="MaxSessions"/> sessions at once (told to the sign-in service).</item>
/// <item>Device — the roles don't work from a device nobody approved.</item>
/// </list>
/// A role a rule stops grants nothing for that request; the user's other roles still count. Disabled rules do nothing.
/// Status (BaseEntity) is unused: <see cref="Enabled"/> switches a rule.
/// </summary>
public sealed class RbacAccessPolicy : BaseEntity
{
    /// <summary>PR-01, PR-02, … per client.</summary>
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>See <see cref="RbacPolicyTypes"/>.</summary>
    [BsonElement("type")]
    public string Type { get; set; } = null!;

    /// <summary>See <see cref="RbacPolicyEffects"/>.</summary>
    [BsonElement("effect")]
    public string Effect { get; set; } = RbacPolicyEffects.Allow;

    /// <summary>Applies to every role (then <see cref="RoleCodes"/> is empty).</summary>
    [BsonElement("all_roles")]
    public bool AllRoles { get; set; }

    [BsonElement("role_codes")]
    public List<string> RoleCodes { get; set; } = [];

    [BsonElement("enabled")]
    public bool Enabled { get; set; } = true;

    /// <summary>IP restriction: addresses or CIDR ranges.</summary>
    [BsonElement("ip_ranges")]
    public List<string> IpRanges { get; set; } = [];

    /// <summary>Time access: the window.</summary>
    [BsonElement("time_window")]
    public RbacTimeWindow? TimeWindow { get; set; }

    /// <summary>Data scope: the module whose fields are covered.</summary>
    [BsonElement("module_key")]
    public string? ModuleKey { get; set; }

    /// <summary>Data scope: field keys of the module.</summary>
    [BsonElement("fields")]
    public List<string> Fields { get; set; } = [];

    /// <summary>Session: sessions a holder may have at once.</summary>
    [BsonElement("max_sessions")]
    public int? MaxSessions { get; set; }
}

public static class RbacPolicyTypes
{
    public const string IpRestriction = "IpRestriction";
    public const string TimeAccess = "TimeAccess";
    public const string DataScope = "DataScope";
    public const string Session = "Session";
    public const string Device = "Device";

    public static readonly string[] All = [IpRestriction, TimeAccess, DataScope, Session, Device];

    public static string Label(string type) => type switch
    {
        IpRestriction => "IP Restriction",
        TimeAccess => "Time Access",
        DataScope => "Data Scope",
        _ => type
    };
}

public static class RbacPolicyEffects
{
    public const string Allow = "Allow";
    public const string Deny = "Deny";

    public static readonly string[] All = [Allow, Deny];
}
