namespace A360.SharedPlatform.Api.RbacSecurityEngine.ModuleAccess;

/// <param name="User">User id, user name, email or number.</param>
/// <param name="SiteId">The record's site, when the action is on a record: a site-scoped permission must cover it.</param>
/// <param name="OwnerKey">The record's owner (user name / email / id / number): an own-records permission must match it.</param>
public sealed record RbacAccessRequest(string? User, string? Module, string? Action, string? SiteId = null, string? OwnerKey = null);

/// <param name="Scope">The widest scope that allows it (All, Site, Own).</param>
/// <param name="GrantedBy">Codes of the roles that allow it.</param>
public sealed record RbacAccessDecision(bool Allowed, string Reason, string? Scope, IReadOnlyList<string> GrantedBy)
{
    public static RbacAccessDecision Deny(string reason) => new(false, reason, null, []);
}

/// <summary>A module and what a user (or role) may do there: action → widest scope.</summary>
public sealed record RbacModuleAccessView(string ModuleKey, string ModuleName, string? Category, bool Enabled, IReadOnlyDictionary<string, string> Actions, bool FullAccess);

/// <summary>
/// Module Access: who may do what. Pure — no database. Denied when the user is unknown, not active, locked or outside
/// their validity window; the module unknown or disabled; the action not one of the module's. Otherwise the user's active
/// roles decide: a full-access role allows everything; else a permission for the module and action whose scope fits the
/// record (All: any; Site: the record's site is one of the user's; Own: the user owns it). Without a record (no site or
/// owner given) any scope counts and the widest is reported.
/// </summary>
public static class RbacAccessEvaluator
{
    public static RbacAccessDecision Decide(
        RbacUser? user, IReadOnlyDictionary<string, RbacRole> roles, RbacModule? module, bool moduleEnabled, string action, string? siteId, string? ownerKey,
        DateTime now)
    {
        if (user is null) return RbacAccessDecision.Deny("Unknown user.");
        if (UserBlock(user, now) is { } blocked) return RbacAccessDecision.Deny(blocked);
        if (module is null) return RbacAccessDecision.Deny("Unknown module.");
        if (!moduleEnabled) return RbacAccessDecision.Deny($"{module.Name} is disabled.");
        if (!module.Actions.Contains(action, StringComparer.OrdinalIgnoreCase)) return RbacAccessDecision.Deny($"{module.Name} has no action \"{action}\".");

        var held = ActiveRoles(user, roles);
        if (held.Count == 0) return RbacAccessDecision.Deny($"{user.UserName} holds no active role.");

        var full = held.Where(r => r.FullAccess).Select(r => r.Code).ToList();
        if (full.Count > 0) return new RbacAccessDecision(true, "Full access.", RbacScopes.All, full);

        var fits = held
            .SelectMany(r => r.Permissions.Where(p => p.ModuleKey == module.Key && p.Actions.Contains(action, StringComparer.OrdinalIgnoreCase)).Select(p => (Role: r, p.Scope)))
            .Where(g => Fits(g.Scope, user, siteId, ownerKey))
            .ToList();
        if (fits.Count == 0)
        {
            var narrower = held.Any(r => r.Permissions.Any(p => p.ModuleKey == module.Key && p.Actions.Contains(action, StringComparer.OrdinalIgnoreCase)));
            return RbacAccessDecision.Deny(narrower
                ? $"{user.UserName} may {action} in {module.Name} only on {(siteId is not null ? "their sites or own records" : "their own records")}."
                : $"No role of {user.UserName} allows {action} in {module.Name}.");
        }

        var widest = fits.Max(g => RbacScopes.Rank(g.Scope));
        var scope = RbacScopes.Ordered[widest];
        return new RbacAccessDecision(true, $"Allowed ({scope}).", scope, fits.Where(g => RbacScopes.Rank(g.Scope) == widest).Select(g => g.Role.Code).Distinct().ToList());
    }

    /// <summary>Why the user can't act at all right now; null when they can.</summary>
    public static string? UserBlock(RbacUser user, DateTime now) => user.Status switch
    {
        RbacUserStatus.Locked => $"{user.UserName} is locked" + (user.LockReason is { } reason ? $": {reason}" : "."),
        not RbacUserStatus.Active => $"{user.UserName} is inactive.",
        _ when user.ValidFrom > now => $"{user.UserName}'s access starts {user.ValidFrom:dd MMM yyyy HH:mm} UTC.",
        _ when user.ValidUntil <= now => $"{user.UserName}'s access ended {user.ValidUntil:dd MMM yyyy HH:mm} UTC.",
        _ => null
    };

    /// <summary>The user's roles that exist and are active.</summary>
    public static List<RbacRole> ActiveRoles(RbacUser user, IReadOnlyDictionary<string, RbacRole> roles) =>
        user.RoleCodes.Select(c => roles.GetValueOrDefault(c.ToUpperInvariant())).OfType<RbacRole>().Where(r => r.Status == RbacRoleStatus.Active).ToList();

    public static bool Fits(string scope, RbacUser user, string? siteId, string? ownerKey) => scope switch
    {
        RbacScopes.All => true,
        RbacScopes.Site => siteId is null || user.AllSites || user.SiteIds.Contains(siteId.Trim(), StringComparer.OrdinalIgnoreCase),
        RbacScopes.Own => ownerKey is null || IsUser(user, ownerKey),
        _ => false
    };

    public static bool IsUser(RbacUser user, string key) =>
        new[] { user.Id, user.UserName, user.Email, user.Number }.Any(k => k is not null && k.Equals(key.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>What a set of roles allows on each module (inactive roles and disabled modules allow nothing).</summary>
    public static List<RbacModuleAccessView> Effective(IEnumerable<RbacRole> heldRoles, IEnumerable<(RbacModule Module, bool Enabled)> modules)
    {
        var held = heldRoles.Where(r => r.Status == RbacRoleStatus.Active).ToList();
        var full = held.Any(r => r.FullAccess);
        return modules.Select(m =>
        {
            var actions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (m.Enabled)
            {
                foreach (var action in m.Module.Actions)
                {
                    List<string> scopes = full ? [RbacScopes.All]
                        : held.SelectMany(r => r.Permissions.Where(p => p.ModuleKey == m.Module.Key && p.Actions.Contains(action, StringComparer.OrdinalIgnoreCase))
                            .Select(p => p.Scope)).ToList();
                    if (scopes.Count > 0) actions[action] = RbacScopes.Ordered[scopes.Max(RbacScopes.Rank)];
                }
            }

            return new RbacModuleAccessView(m.Module.Key, m.Module.Name, m.Module.Category, m.Enabled, actions, full && m.Enabled);
        }).ToList();
    }

    /// <summary>Pairs of roles in the set that may not be held together (either side may name the other).</summary>
    public static List<(string A, string B)> Conflicts(IReadOnlyCollection<RbacRole> roles)
    {
        var pairs = new List<(string, string)>();
        foreach (var role in roles)
        {
            foreach (var other in roles.Where(o => !ReferenceEquals(o, role) && string.CompareOrdinal(role.Code, o.Code) < 0))
            {
                if (role.ConflictingRoleCodes.Contains(other.Code, StringComparer.OrdinalIgnoreCase) || other.ConflictingRoleCodes.Contains(role.Code, StringComparer.OrdinalIgnoreCase))
                {
                    pairs.Add((role.Code, other.Code));
                }
            }
        }

        return pairs;
    }
}
