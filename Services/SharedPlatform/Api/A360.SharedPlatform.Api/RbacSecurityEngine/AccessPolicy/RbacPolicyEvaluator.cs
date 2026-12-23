namespace A360.SharedPlatform.Api.RbacSecurityEngine.AccessPolicy;

/// <summary>Where and when a request is made.</summary>
/// <param name="IpAddress">The user's address; IP rules are not judged without it (they are reported as not evaluated).</param>
/// <param name="TrustedNetworks">The client's trusted IP ranges; roles count only from them when there are any.</param>
/// <param name="DeviceApproved">Whether somebody approved the device; device rules are not judged without it.</param>
public sealed record RbacRequestContext(
    string? IpAddress, DateTime At, RbacBusinessHours BusinessHours, IReadOnlyCollection<string>? TrustedNetworks = null, bool? DeviceApproved = null)
{
    public static RbacRequestContext Of(string? ipAddress, DateTime at, RbacSecuritySettings security, bool? deviceApproved = null) =>
        new(RbacText.Clean(ipAddress), at, security.BusinessHours, security.TrustedNetworks, deviceApproved);

    /// <summary>False: outside the trusted networks; null: there are some, but no address was given.</summary>
    public bool? FromTrustedNetwork =>
        TrustedNetworks is not { Count: > 0 } ? true : IpAddress is null ? null : RbacNetwork.InAny(IpAddress, TrustedNetworks);
}

/// <summary>The roles that still count for a request, those stopped (code → why), and the rules looked at.</summary>
public sealed record RbacRoleFilter(
    List<RbacRole> Kept, Dictionary<string, string> Blocked, List<string> AppliedPolicies, List<string> Unevaluated);

/// <summary>
/// Access Policy and Data Access, without a database. A role counts for a request only when its own limits (sites,
/// networks, hours) and every enabled IP / time rule that applies to it are met; Data Scope rules and field rules decide
/// how each field of a module's records is shown.
/// </summary>
public static class RbacPolicyEvaluator
{
    public static bool AppliesTo(RbacAccessPolicy policy, RbacRole role) =>
        policy.AllRoles || policy.RoleCodes.Contains(role.Code, StringComparer.OrdinalIgnoreCase);

    public static RbacRoleFilter FilterRoles(
        IEnumerable<RbacRole> roles, IReadOnlyCollection<RbacAccessPolicy> policies, RbacRequestContext context, RbacUser? user, string? siteId)
    {
        var kept = new List<RbacRole>();
        var blocked = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var applied = new List<string>();
        var unevaluated = new List<string>();
        var site = RbacText.Clean(siteId);
        var trusted = context.FromTrustedNetwork;
        if (trusted is null) unevaluated.Add("Trusted networks");

        foreach (var role in roles)
        {
            var reason = trusted == false ? "outside the trusted networks" : RoleLimit(role, context, user, site, unevaluated);
            if (reason is null)
            {
                foreach (var policy in policies.Where(p => p.Enabled && p.Type is not (RbacPolicyTypes.DataScope or RbacPolicyTypes.Session) && AppliesTo(p, role)))
                {
                    bool? inside = policy.Type switch
                    {
                        RbacPolicyTypes.IpRestriction => context.IpAddress is null ? null : RbacNetwork.InAny(context.IpAddress, policy.IpRanges),
                        RbacPolicyTypes.TimeAccess => RbacTime.Within(policy.TimeWindow, context.At, context.BusinessHours),
                        RbacPolicyTypes.Device => context.DeviceApproved,
                        _ => true
                    };
                    if (inside is null)
                    {
                        if (!unevaluated.Contains(policy.Code)) unevaluated.Add(policy.Code);
                        continue;
                    }

                    if (!applied.Contains(policy.Code)) applied.Add(policy.Code);
                    // Device rules read the same either way: only approved devices.
                    var allowed = policy.Effect == RbacPolicyEffects.Allow || policy.Type == RbacPolicyTypes.Device ? inside.Value : !inside.Value;
                    if (!allowed)
                    {
                        reason = $"{policy.Code} \"{policy.Name}\"";
                        break;
                    }
                }
            }

            if (reason is null) kept.Add(role);
            else blocked[role.Code] = reason;
        }

        return new RbacRoleFilter(kept, blocked, applied, unevaluated);
    }

    /// <summary>Whether a device must have been approved for these roles to work.</summary>
    public static bool NeedsApprovedDevice(IReadOnlyCollection<RbacRole> roles, IEnumerable<RbacAccessPolicy> policies) =>
        policies.Any(p => p.Enabled && p.Type == RbacPolicyTypes.Device && roles.Any(r => AppliesTo(p, r)));

    /// <summary>Sessions at once: the lowest of the client's limit and the session rules for the user's roles; 0: no limit.</summary>
    public static int MaxSessions(int clientLimit, IReadOnlyCollection<RbacRole> roles, IEnumerable<RbacAccessPolicy> policies) =>
        policies.Where(p => p.Enabled && p.Type == RbacPolicyTypes.Session && (p.AllRoles || roles.Any(r => AppliesTo(p, r)))).Select(p => p.MaxSessions ?? 0)
            .Append(clientLimit).Where(n => n > 0).DefaultIfEmpty(0).Min();

    /// <summary>The role's own Data Access limits; null when they are met.</summary>
    private static string? RoleLimit(RbacRole role, RbacRequestContext context, RbacUser? user, string? site, List<string> unevaluated)
    {
        var limits = role.DataAccess ?? new RbacDataAccess();
        if (limits.IpRanges.Count > 0)
        {
            if (context.IpAddress is null) unevaluated.Add($"{role.Code} IP restriction");
            else if (!RbacNetwork.InAny(context.IpAddress, limits.IpRanges)) return $"{role.Name} may only be used from its networks";
        }

        if (!RbacTime.Within(limits.TimeAccess, context.At, context.BusinessHours))
            return $"{role.Name} may only be used {RbacTime.Describe(limits.TimeAccess)}";

        if (site is not null)
        {
            if (limits.OrganizationScope == RbacOrganizationScopes.SpecificSites && !limits.SiteIds.Contains(site, StringComparer.OrdinalIgnoreCase))
                return $"{role.Name} doesn't cover site {site}";
            if (limits.OrganizationScope == RbacOrganizationScopes.AssignedSites && user is not null && !user.AllSites
                && !user.SiteIds.Contains(site, StringComparer.OrdinalIgnoreCase))
                return $"{role.Name} covers only the user's own sites";
        }

        return null;
    }

    /// <summary>
    /// How each field of the module shows for holders of these roles (already filtered and active). A role sees a field
    /// editable when it may create or edit records, read-only with view, hidden without; a field rule narrows that (never
    /// widens it). Across roles the widest wins. Data Scope rules then hide fields: Deny for holders of its roles, Allow
    /// for everyone else. With <paramref name="maskPersonal"/> a role that isn't for HR work sees personal fields masked,
    /// unless a field rule of the role says otherwise.
    /// </summary>
    public static Dictionary<string, string> FieldAccess(
        RbacModule module, IReadOnlyCollection<RbacRole> roles, IReadOnlyCollection<RbacAccessPolicy> policies, bool maskPersonal = false)
    {
        var scoped = policies.Where(p => p.Enabled && p.Type == RbacPolicyTypes.DataScope && p.ModuleKey == module.Key).ToList();
        var fields = module.Fields.Select(f => f.Key)
            .Concat(roles.SelectMany(r => r.FieldRules.Where(f => f.ModuleKey == module.Key).Select(f => f.Field)))
            .Concat(scoped.SelectMany(p => p.Fields))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in fields)
        {
            var best = 0;
            foreach (var role in roles)
            {
                var actions = role.FullAccess ? module.Actions : RbacAccessEvaluator.PermissionFor(role, module)?.Actions ?? [];
                var baseRank = RbacFieldAccess.Rank(actions.Contains(RbacActions.Edit) || actions.Contains(RbacActions.Create) ? RbacFieldAccess.Editable
                    : actions.Contains(RbacActions.View) ? RbacFieldAccess.ReadOnly : RbacFieldAccess.Hidden);
                var rule = role.FullAccess ? null : role.FieldRules.FirstOrDefault(f => f.ModuleKey == module.Key && f.Field.Equals(field, StringComparison.OrdinalIgnoreCase));
                var limit = rule is not null ? RbacFieldAccess.Rank(rule.Access)
                    : maskPersonal && !role.FullAccess && !RbacDataScopes.SeesPersonalData(role.DataAccess?.DataScope) && RbacStandardCatalogue.IsPersonal(module, field)
                        ? RbacFieldAccess.Rank(RbacFieldAccess.Masked) : baseRank;
                best = Math.Max(best, Math.Min(baseRank, limit));
            }

            foreach (var policy in scoped.Where(p => p.Fields.Contains(field, StringComparer.OrdinalIgnoreCase)))
            {
                var holds = roles.Any(r => AppliesTo(policy, r));
                if (policy.Effect == RbacPolicyEffects.Deny ? holds : !holds) best = 0;
            }

            result[field] = RbacFieldAccess.Ordered[best];
        }

        return result;
    }
}
