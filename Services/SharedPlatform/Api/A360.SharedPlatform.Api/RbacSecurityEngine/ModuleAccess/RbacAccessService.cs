namespace A360.SharedPlatform.Api.RbacSecurityEngine.ModuleAccess;

/// <summary>
/// Module Access with the database: loads the user, their roles, the module (with the client's on / off choice), the
/// enabled access policy rules and the client's business hours; drops the roles a rule or their Data Access stops for
/// this request; decides with <see cref="RbacAccessEvaluator"/>; reports MFA, data scope and field visibility; audits
/// denied checks (and granted ones if set) and notes the user's last granted access.
/// </summary>
public sealed class RbacAccessService(
    RbacUserRepository users,
    RbacRoleRepository roles,
    RbacModuleRepository modules,
    RbacAccessPolicyRepository policies,
    RbacSecuritySettingsRepository securitySettings,
    RbacAuditTrail audit,
    RbacEngineSettings settings,
    TimeProvider? clock = null)
{
    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    public async Task<RbacAccessDecision> CheckAsync(RbacAccessRequest request, string? clientId, RbacAuditContext context, CancellationToken cancellationToken)
    {
        var now = Now();
        var at = request.At?.ToUniversalTime() ?? now;
        var action = request.Action!.Trim().ToLowerInvariant();
        var site = RbacText.Clean(request.SiteId);
        var user = await users.FindAsync(request.User!, clientId, cancellationToken);
        var module = await modules.GetByKeyAsync(request.Module!, clientId, cancellationToken);
        var enabled = module is not null && await IsEnabledAsync(module, clientId, cancellationToken);
        var held = user is null ? new Dictionary<string, RbacRole>() : await roles.GetByCodesAsync(user.RoleCodes, clientId, cancellationToken);
        var security = await securitySettings.GetAsync(clientId, cancellationToken);
        var rules = await policies.EnabledAsync(clientId, cancellationToken);

        var active = user is null ? [] : RbacAccessEvaluator.ActiveRoles(user, held);
        var filter = RbacPolicyEvaluator.FilterRoles(active, rules, RbacRequestContext.Of(request.IpAddress, at, security), user, site);
        var kept = filter.Kept.ToDictionary(r => r.Code.ToUpperInvariant());
        var decision = RbacAccessEvaluator.Decide(user, kept, module, enabled, action, site, RbacText.Clean(request.OwnerKey), at);

        // Stopped by a rule rather than by missing permissions: say which.
        if (!decision.Allowed && filter.Blocked.Count > 0 && filter.Kept.Count < active.Count
            && RbacAccessEvaluator.Decide(user, held, module, enabled, action, site, RbacText.Clean(request.OwnerKey), at).Allowed)
        {
            decision = RbacAccessDecision.Deny("Blocked by access policy: " + string.Join("; ", filter.Blocked.Select(b => $"{b.Key}: {b.Value}")) + ".");
        }

        if (user is not null)
        {
            var granting = filter.Kept.Where(r => decision.GrantedBy.Contains(r.Code, StringComparer.OrdinalIgnoreCase)).ToList();
            var fields = module is null || !decision.Allowed ? [] : RbacPolicyEvaluator.FieldAccess(module, filter.Kept, rules, security.MaskPersonalData);
            decision = decision with
            {
                MfaRequired = MfaRequired(user, active, security),
                DataScope = granting.Count == 0 ? null : WidestDataScope(granting),
                HiddenFields = fields.Where(f => f.Value == RbacFieldAccess.Hidden).Select(f => f.Key).ToList(),
                MaskedFields = fields.Where(f => f.Value == RbacFieldAccess.Masked).Select(f => f.Key).ToList(),
                ReadOnlyFields = fields.Where(f => f.Value == RbacFieldAccess.ReadOnly).Select(f => f.Key).ToList(),
                AppliedPolicies = filter.AppliedPolicies,
                NotEvaluated = filter.Unevaluated,
                BlockedRoles = filter.Blocked
            };
        }

        if (decision.Allowed && user is not null)
        {
            await users.NoteAccessAsync(user.Id, now, cancellationToken);
        }

        if (decision.Allowed ? settings.AuditGrantedChecks : settings.AuditDeniedChecks)
        {
            var target = string.Join(" · ", new[] { site is not null ? $"site {site}" : null, RbacText.Clean(request.OwnerKey) is { } owner ? $"owner {owner}" : null }.OfType<string>());
            await audit.RecordAsync(context with { IpAddress = RbacText.Clean(request.IpAddress) ?? context.IpAddress }, clientId, new RbacAuditRecord(
                RbacAuditCategories.Access, decision.Allowed ? "AccessGranted" : "AccessDenied", "RbacUser", user?.Id, user?.UserName ?? request.User,
                $"{action} in {module?.Name ?? request.Module}{(target.Length > 0 ? $" ({target})" : "")}: {decision.Reason}",
                Outcome: decision.Allowed ? RbacAuditOutcomes.Success : RbacAuditOutcomes.Denied, Module: module?.Key ?? request.Module), cancellationToken);
        }

        return decision;
    }

    /// <summary>How each field of a module shows for the user now (all hidden while they are blocked).</summary>
    public async Task<Dictionary<string, string>> FieldsAsync(RbacUser user, RbacModule module, string? clientId, string? ipAddress, CancellationToken cancellationToken)
    {
        var kept = await RolesNowAsync(user, clientId, ipAddress, null, cancellationToken);
        var rules = await policies.EnabledAsync(clientId, cancellationToken);
        var enabled = await IsEnabledAsync(module, clientId, cancellationToken);
        var security = await securitySettings.GetAsync(clientId, cancellationToken);
        return RbacPolicyEvaluator.FieldAccess(module, enabled ? kept : [], rules, security.MaskPersonalData);
    }

    /// <summary>What the user may do on every module right now (time rules and Data Access applied; IP rules only with an address).</summary>
    public async Task<List<RbacModuleAccessView>> EffectiveAsync(RbacUser user, string? clientId, CancellationToken cancellationToken, string? ipAddress = null) =>
        RbacAccessEvaluator.Effective(await RolesNowAsync(user, clientId, ipAddress, null, cancellationToken), await ModulesWithStateAsync(clientId, cancellationToken));

    /// <summary>The user's active roles that the rules leave for a request now; none while the user is blocked.</summary>
    public async Task<List<RbacRole>> RolesNowAsync(RbacUser user, string? clientId, string? ipAddress, string? siteId, CancellationToken cancellationToken)
    {
        var now = Now();
        if (RbacAccessEvaluator.UserBlock(user, now) is not null)
        {
            return [];
        }

        var held = RbacAccessEvaluator.ActiveRoles(user, await roles.GetByCodesAsync(user.RoleCodes, clientId, cancellationToken));
        var security = await securitySettings.GetAsync(clientId, cancellationToken);
        return RbacPolicyEvaluator.FilterRoles(held, await policies.EnabledAsync(clientId, cancellationToken),
            RbacRequestContext.Of(ipAddress, now, security), user, siteId).Kept;
    }

    public Task<IReadOnlyList<RbacAccessPolicy>> EnabledPoliciesAsync(string? clientId, CancellationToken cancellationToken) =>
        policies.EnabledAsync(clientId, cancellationToken);

    /// <summary>MFA is needed when the user is marked, MFA is for everyone, or one of their roles is listed.</summary>
    public static bool MfaRequired(RbacUser user, IEnumerable<RbacRole> heldRoles, RbacSecuritySettings security) =>
        user.MfaRequired || security.Mfa.Enforcement == RbacMfaEnforcement.Everyone
        || (security.Mfa.Enforcement == RbacMfaEnforcement.Roles && heldRoles.Any(r => security.Mfa.RoleCodes.Contains(r.Code, StringComparer.OrdinalIgnoreCase)));

    private static string WidestDataScope(IReadOnlyCollection<RbacRole> granting)
    {
        var scopes = granting.Select(r => r.FullAccess ? RbacDataScopes.AllData : (r.DataAccess ?? new RbacDataAccess()).DataScope).Distinct().ToList();
        return scopes.Contains(RbacDataScopes.AllData) ? RbacDataScopes.AllData : string.Join(",", scopes.Order());
    }

    /// <summary>The client's modules (own and shared) with whether each is on for the client.</summary>
    public async Task<List<(RbacModule Module, bool Enabled)>> ModulesWithStateAsync(string? clientId, CancellationToken cancellationToken)
    {
        var list = await modules.SearchAsync(clientId, null, null, cancellationToken);
        var choices = await modules.SettingsAsync(clientId, cancellationToken);
        var byKey = list.GroupBy(m => m.Key).Select(g => g.OrderByDescending(m => m.ClientId is not null).First()).ToList();
        var state = byKey.ToDictionary(m => m.Key, m => EnabledFor(m, clientId, choices));

        // A sub-module of a disabled module is off too.
        return byKey.Select(m => (m, state[m.Key] && (m.ParentKey is null || state.GetValueOrDefault(m.ParentKey, true)))).ToList();
    }

    public async Task<bool> IsEnabledAsync(RbacModule module, string? clientId, CancellationToken cancellationToken)
    {
        var choices = await modules.SettingsAsync(clientId, cancellationToken);
        if (!EnabledFor(module, clientId, choices)) return false;
        return module.ParentKey is null || await modules.GetByKeyAsync(module.ParentKey, clientId, cancellationToken) is not { } parent || EnabledFor(parent, clientId, choices);
    }

    /// <summary>A shared module follows the client's choice if it made one, else its own status; a client's module its status.</summary>
    public static bool EnabledFor(RbacModule module, string? clientId, IReadOnlyDictionary<string, bool> choices) =>
        module.ClientId is null && clientId is not null && choices.TryGetValue(module.Key, out var chosen) ? chosen : module.Status == RbacModuleStatus.Enabled;
}
