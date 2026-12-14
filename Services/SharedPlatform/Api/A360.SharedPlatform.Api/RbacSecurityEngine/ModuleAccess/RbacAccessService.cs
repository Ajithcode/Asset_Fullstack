namespace A360.SharedPlatform.Api.RbacSecurityEngine.ModuleAccess;

/// <summary>
/// Module Access with the database: loads the user, their roles and the module (with the client's on / off choice),
/// decides with <see cref="RbacAccessEvaluator"/>, audits denied checks (and granted ones if set) and notes the user's
/// last granted access.
/// </summary>
public sealed class RbacAccessService(
    RbacUserRepository users,
    RbacRoleRepository roles,
    RbacModuleRepository modules,
    RbacAuditTrail audit,
    RbacEngineSettings settings,
    TimeProvider? clock = null)
{
    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    public async Task<RbacAccessDecision> CheckAsync(RbacAccessRequest request, string? clientId, RbacAuditContext context, CancellationToken cancellationToken)
    {
        var now = Now();
        var action = request.Action!.Trim().ToLowerInvariant();
        var user = await users.FindAsync(request.User!, clientId, cancellationToken);
        var module = await modules.GetByKeyAsync(request.Module!, clientId, cancellationToken);
        var enabled = module is not null && await IsEnabledAsync(module, clientId, cancellationToken);
        var held = user is null ? new Dictionary<string, RbacRole>() : await roles.GetByCodesAsync(user.RoleCodes, clientId, cancellationToken);
        var decision = RbacAccessEvaluator.Decide(user, held, module, enabled, action, RbacText.Clean(request.SiteId), RbacText.Clean(request.OwnerKey), now);

        if (decision.Allowed && user is not null)
        {
            await users.NoteAccessAsync(user.Id, now, cancellationToken);
        }

        if (decision.Allowed ? settings.AuditGrantedChecks : settings.AuditDeniedChecks)
        {
            var target = string.Join(" · ", new[] { RbacText.Clean(request.SiteId) is { } site ? $"site {site}" : null, RbacText.Clean(request.OwnerKey) is { } owner ? $"owner {owner}" : null }.OfType<string>());
            await audit.RecordAsync(context, clientId, new RbacAuditRecord(
                RbacAuditCategories.Access, decision.Allowed ? "AccessGranted" : "AccessDenied", "RbacUser", user?.Id, user?.UserName ?? request.User,
                $"{action} in {module?.Name ?? request.Module}{(target.Length > 0 ? $" ({target})" : "")}: {decision.Reason}",
                Outcome: decision.Allowed ? RbacAuditOutcomes.Success : RbacAuditOutcomes.Denied, Module: module?.Key ?? request.Module), cancellationToken);
        }

        return decision;
    }

    /// <summary>What the user may do on every module.</summary>
    public async Task<List<RbacModuleAccessView>> EffectiveAsync(RbacUser user, string? clientId, CancellationToken cancellationToken)
    {
        if (RbacAccessEvaluator.UserBlock(user, Now()) is not null)
        {
            return RbacAccessEvaluator.Effective([], await ModulesWithStateAsync(clientId, cancellationToken));
        }

        var held = await roles.GetByCodesAsync(user.RoleCodes, clientId, cancellationToken);
        return RbacAccessEvaluator.Effective(RbacAccessEvaluator.ActiveRoles(user, held), await ModulesWithStateAsync(clientId, cancellationToken));
    }

    /// <summary>The client's modules (own and shared) with whether each is on for the client.</summary>
    public async Task<List<(RbacModule Module, bool Enabled)>> ModulesWithStateAsync(string? clientId, CancellationToken cancellationToken)
    {
        var list = await modules.SearchAsync(clientId, null, null, cancellationToken);
        var choices = await modules.SettingsAsync(clientId, cancellationToken);
        return list.GroupBy(m => m.Key).Select(g => g.OrderByDescending(m => m.ClientId is not null).First())
            .Select(m => (m, EnabledFor(m, clientId, choices))).ToList();
    }

    public async Task<bool> IsEnabledAsync(RbacModule module, string? clientId, CancellationToken cancellationToken) =>
        EnabledFor(module, clientId, await modules.SettingsAsync(clientId, cancellationToken));

    /// <summary>A shared module follows the client's choice if it made one, else its own status; a client's module its status.</summary>
    public static bool EnabledFor(RbacModule module, string? clientId, IReadOnlyDictionary<string, bool> choices) =>
        module.ClientId is null && clientId is not null && choices.TryGetValue(module.Key, out var chosen) ? chosen : module.Status == RbacModuleStatus.Enabled;
}
