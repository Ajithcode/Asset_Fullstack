namespace A360.SharedPlatform.Api.RbacSecurityEngine.AccessPolicy;

/// <summary>Where and when a request is made.</summary>
/// <param name="IpAddress">The user's address; IP rules are not judged without it (they are reported as not evaluated).</param>
public sealed record RbacRequestContext(string? IpAddress, DateTime At, RbacBusinessHours BusinessHours);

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

        foreach (var role in roles)
        {
            var reason = RoleLimit(role, context, user, site, unevaluated);
            if (reason is null)
            {
                foreach (var policy in policies.Where(p => p.Enabled && p.Type != RbacPolicyTypes.DataScope && AppliesTo(p, role)))
                {
                    bool? inside = policy.Type switch
                    {
                        RbacPolicyTypes.IpRestriction => context.IpAddress is null ? null : RbacNetwork.InAny(context.IpAddress, policy.IpRanges),
                        RbacPolicyTypes.TimeAccess => RbacTime.Within(policy.TimeWindow, context.At, context.BusinessHours),
                        _ => true
                    };
                    if (inside is null)
                    {
                        if (!unevaluated.Contains(policy.Code)) unevaluated.Add(policy.Code);
                        continue;
                    }

                    if (!applied.Contains(policy.Code)) applied.Add(policy.Code);
                    var allowed = policy.Effect == RbacPolicyEffects.Allow ? inside.Value : !inside.Value;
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
    /// for everyone else.
    /// </summary>
    public static Dictionary<string, string> FieldAccess(RbacModule module, IReadOnlyCollection<RbacRole> roles, IReadOnlyCollection<RbacAccessPolicy> policies)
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
                var baseRank = actions.Contains(RbacActions.Edit) || actions.Contains(RbacActions.Create) ? 2 : actions.Contains(RbacActions.View) ? 1 : 0;
                var rule = role.FullAccess ? null : role.FieldRules.FirstOrDefault(f => f.ModuleKey == module.Key && f.Field.Equals(field, StringComparison.OrdinalIgnoreCase));
                best = Math.Max(best, rule is null ? baseRank : Math.Min(baseRank, RbacFieldAccess.Rank(rule.Access)));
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
