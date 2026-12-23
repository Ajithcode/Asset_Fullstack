using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.RbacSecurityEngine.AccessPolicy;

public sealed record SaveRbacAccessPolicyRequest(
    string? Name, string? Description, string? Type, string? Effect, bool? AllRoles, List<string>? RoleCodes, bool? Enabled, List<string>? IpRanges,
    RbacTimeWindow? TimeWindow, string? ModuleKey, List<string>? Fields, int? MaxSessions = null);

public sealed record SetRbacPolicyEnabledRequest(bool Enabled);

/// <summary>Would this user be stopped from this address at this time? (a dry run of the rules).</summary>
public sealed record EvaluateRbacPoliciesRequest(string? User, string? IpAddress, DateTime? At, string? SiteId);

/// <summary>A rule as the Access Policy table shows it.</summary>
public sealed record RbacAccessPolicyView(
    string Id, string Code, string Name, string? Description, string Type, string TypeLabel, string Effect, bool AllRoles, IReadOnlyList<string> RoleCodes,
    string AppliesTo, bool Enabled, IReadOnlyList<string> IpRanges, RbacTimeWindow? TimeWindow, string? TimeLabel, string? ModuleKey, IReadOnlyList<string> Fields,
    DateTime? UpdatedAt, string? UpdatedBy, int? MaxSessions)
{
    public static RbacAccessPolicyView From(RbacAccessPolicy p, IReadOnlyDictionary<string, RbacRole> roles) => new(
        p.Id, p.Code, p.Name, p.Description, p.Type, RbacPolicyTypes.Label(p.Type), p.Effect, p.AllRoles, p.RoleCodes,
        p.AllRoles ? "All Roles" : string.Join(", ", p.RoleCodes.Select(c => roles.GetValueOrDefault(c.ToUpperInvariant())?.Name ?? c)),
        p.Enabled, p.IpRanges, p.TimeWindow, p.Type == RbacPolicyTypes.TimeAccess ? RbacTime.Describe(p.TimeWindow) : null, p.ModuleKey, p.Fields, p.UpdatedAt, p.UpdatedBy,
        p.MaxSessions);
}

/// <summary>
/// Access Policy: rules that limit what roles grant, by network (IP restriction), time (time access) or field (data
/// scope), each Allow or Deny, for every role or the roles listed; switched on and off one by one. Every change is
/// audited. Reading needs view; adding create, changing and switching edit, removing delete.
/// </summary>
public static class RbacAccessPolicyEndpoints
{
    private const string Entity = "RbacAccessPolicy";

    public static void MapRbacAccessPolicyEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/rbac-engine/access-policies").WithTags("RBAC & Security Engine · Access Policy");
        group.MapGet("", SearchAsync).WithName("GetRbacAccessPolicies");
        group.MapGet("/options", OptionsAsync).WithName("GetRbacAccessPolicyOptions");
        group.MapPost("/evaluate", EvaluateAsync).WithName("EvaluateRbacAccessPolicies");
        group.MapGet("/{id}", GetAsync).WithName("GetRbacAccessPolicy");
        group.MapPost("", CreateAsync).WithName("CreateRbacAccessPolicy");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateRbacAccessPolicy");
        group.MapPut("/{id}/enabled", SetEnabledAsync).WithName("SetRbacAccessPolicyEnabled");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteRbacAccessPolicy");
    }

    /// <summary>The rules, with "6 of 7 enabled".</summary>
    private static Task<IResult> SearchAsync(
        string? type, string? effect, bool? enabled, string? role, string? search, HttpContext context, RbacAccessPolicyRepository policies, RbacRoleRepository roles,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var list = await policies.SearchAsync(caller.ClientId, type, effect, enabled, role, search, cancellationToken);
            var (total, on) = await policies.CountAsync(caller.ClientId, cancellationToken);
            var names = await roles.GetByCodesAsync(list.SelectMany(p => p.RoleCodes), caller.ClientId, cancellationToken);
            return Results.Ok(new { Items = list.Select(p => RbacAccessPolicyView.From(p, names)), Total = total, Enabled = on });
        }, A360Actions.View);

    private static Task<IResult> OptionsAsync(
        HttpContext context, RbacRoleRepository roles, RbacAccessService accessService, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var modules = await accessService.ModulesWithStateAsync(caller.ClientId, cancellationToken);
            return Results.Ok(new
            {
                Types = RbacPolicyTypes.All.Select(t => new { Value = t, Label = RbacPolicyTypes.Label(t) }),
                Effects = RbacPolicyEffects.All, TimeModes = RbacTimeModes.All,
                Roles = (await roles.SearchAsync(caller.ClientId, null, null, null, cancellationToken)).Select(r => new { r.Code, r.Name, r.Status }),
                Modules = modules.Select(m => new { m.Module.Key, m.Module.Name, m.Module.ParentKey, Fields = m.Module.Fields })
            });
        }, A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, RbacAccessPolicyRepository policies, RbacRoleRepository roles, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await policies.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } policy
                ? Results.Ok(RbacAccessPolicyView.From(policy, await roles.GetByCodesAsync(policy.RoleCodes, caller.ClientId, cancellationToken)))
                : Results.NotFound(), A360Actions.View);

    private static Task<IResult> CreateAsync(
        SaveRbacAccessPolicyRequest request, HttpContext context, RbacAccessPolicyRepository policies, RbacRoleRepository roles, RbacModuleRepository modules,
        RbacNumbers numbers, RbacAuditTrail audit, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var policy = new RbacAccessPolicy { ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name };
            if (await ApplyAsync(policy, request, roles, modules, caller.ClientId, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            policy.Code = await numbers.PolicyAsync(caller.ClientId, cancellationToken);
            policy = await policies.CreateAsync(policy, cancellationToken);
            await audit.RecordAsync(RbacAuditContext.Of(caller, context), caller.ClientId, new RbacAuditRecord(
                RbacAuditCategories.Policy, "Created", Entity, policy.Id, $"{policy.Code} {policy.Name}", Changes: RbacChanges.Between(null, Snapshot(policy))), cancellationToken);
            await eventLogger.LogAsync(Entity, policy.Id, $"{policy.Code} {policy.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/rbac-engine/access-policies/{policy.Id}",
                RbacAccessPolicyView.From(policy, await roles.GetByCodesAsync(policy.RoleCodes, caller.ClientId, cancellationToken)));
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveRbacAccessPolicyRequest request, HttpContext context, RbacAccessPolicyRepository policies, RbacRoleRepository roles, RbacModuleRepository modules,
        RbacAuditTrail audit, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await policies.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } policy)
            {
                return Results.NotFound();
            }

            var before = Snapshot(policy);
            if (await ApplyAsync(policy, request, roles, modules, caller.ClientId, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            policy.UpdatedAt = DateTime.UtcNow;
            policy.UpdatedBy = caller.Actor.Name;
            await policies.UpdateAsync(policy.Id, policy, cancellationToken);
            await audit.RecordAsync(RbacAuditContext.Of(caller, context), caller.ClientId, new RbacAuditRecord(
                RbacAuditCategories.Policy, "Updated", Entity, policy.Id, $"{policy.Code} {policy.Name}", Changes: RbacChanges.Between(before, Snapshot(policy))), cancellationToken);
            await eventLogger.LogAsync(Entity, policy.Id, $"{policy.Code} {policy.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(RbacAccessPolicyView.From(policy, await roles.GetByCodesAsync(policy.RoleCodes, caller.ClientId, cancellationToken)));
        }, A360Actions.Edit);

    /// <summary>The Enabled switch.</summary>
    private static Task<IResult> SetEnabledAsync(
        string id, SetRbacPolicyEnabledRequest request, HttpContext context, RbacAccessPolicyRepository policies, RbacRoleRepository roles, RbacAuditTrail audit,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await policies.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } policy)
            {
                return Results.NotFound();
            }

            if (policy.Enabled != request.Enabled)
            {
                policy.Enabled = request.Enabled;
                policy.UpdatedAt = DateTime.UtcNow;
                policy.UpdatedBy = caller.Actor.Name;
                await policies.UpdateAsync(policy.Id, policy, cancellationToken);
                var action = request.Enabled ? "Enabled" : "Disabled";
                await audit.RecordAsync(RbacAuditContext.Of(caller, context), caller.ClientId, new RbacAuditRecord(
                    RbacAuditCategories.Policy, action, Entity, policy.Id, $"{policy.Code} {policy.Name}",
                    Changes: [new RbacAuditChange { Field = "Enabled", Before = RbacChanges.Text(!request.Enabled), After = RbacChanges.Text(request.Enabled) }]), cancellationToken);
                await eventLogger.LogAsync(Entity, policy.Id, $"{policy.Code} {policy.Name}", action, cancellationToken);
            }

            return Results.Ok(RbacAccessPolicyView.From(policy, await roles.GetByCodesAsync(policy.RoleCodes, caller.ClientId, cancellationToken)));
        }, A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, RbacAccessPolicyRepository policies, RbacAuditTrail audit, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await policies.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } policy)
            {
                return Results.NotFound();
            }

            policy.IsDeleted = true;
            policy.UpdatedAt = DateTime.UtcNow;
            policy.UpdatedBy = caller.Actor.Name;
            await policies.UpdateAsync(policy.Id, policy, cancellationToken);
            await audit.RecordAsync(RbacAuditContext.Of(caller, context), caller.ClientId, new RbacAuditRecord(
                RbacAuditCategories.Policy, "Deleted", Entity, policy.Id, $"{policy.Code} {policy.Name}"), cancellationToken);
            await eventLogger.LogAsync(Entity, policy.Id, $"{policy.Code} {policy.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    /// <summary>Which of the user's roles the enabled rules (and the roles' Data Access) leave for this address, time and site.</summary>
    private static Task<IResult> EvaluateAsync(
        EvaluateRbacPoliciesRequest request, HttpContext context, RbacUserRepository users, RbacRoleRepository roles, RbacAccessService accessService,
        RbacSecuritySettingsRepository securitySettings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (string.IsNullOrWhiteSpace(request.User) || await users.FindAsync(request.User, caller.ClientId, cancellationToken) is not { } user)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["User"] = ["Name a known user (id, user name, email or number)"] });
            }

            var security = await securitySettings.GetAsync(caller.ClientId, cancellationToken);
            var active = RbacAccessEvaluator.ActiveRoles(user, await roles.GetByCodesAsync(user.RoleCodes, caller.ClientId, cancellationToken));
            var filter = RbacPolicyEvaluator.FilterRoles(active, await accessService.EnabledPoliciesAsync(caller.ClientId, cancellationToken),
                RbacRequestContext.Of(request.IpAddress, request.At?.ToUniversalTime() ?? DateTime.UtcNow, security), user, request.SiteId);
            return Results.Ok(new
            {
                UserId = user.Id, user.UserName, Kept = filter.Kept.Select(r => r.Code), filter.Blocked, filter.AppliedPolicies, NotEvaluated = filter.Unevaluated
            });
        }, A360Actions.View);

    private static async Task<RbacErrors> ApplyAsync(
        RbacAccessPolicy policy, SaveRbacAccessPolicyRequest request, RbacRoleRepository roles, RbacModuleRepository modules, string? clientId,
        CancellationToken cancellationToken)
    {
        var errors = new RbacErrors();
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 100) errors.Add("Name", "Rule name is required (at most 100 characters)");
        if (request.Description?.Length > 1000) errors.Add("Description", "At most 1000 characters");
        var type = RbacText.Pick(request.Type, RbacPolicyTypes.All, policy.Type ?? "");
        if (type.Length == 0) errors.Add("Type", $"Type is one of {RbacText.Join(RbacPolicyTypes.All)}");
        var effect = RbacText.Pick(request.Effect, RbacPolicyEffects.All, policy.Effect);
        if (effect.Length == 0) errors.Add("Effect", "Effect is Allow or Deny");

        var allRoles = request.AllRoles ?? policy.AllRoles;
        var codes = allRoles ? [] : RbacText.List(request.RoleCodes ?? policy.RoleCodes);
        var found = await roles.GetByCodesAsync(codes, clientId, cancellationToken);
        foreach (var missing in codes.Where(c => !found.ContainsKey(c.ToUpperInvariant()))) errors.Add("RoleCodes", $"There is no role {missing}");
        if (!allRoles && codes.Count == 0) errors.Add("RoleCodes", "Choose the roles it applies to, or all roles");

        List<string> ranges = [];
        RbacTimeWindow? window = null;
        string? moduleKey = null;
        List<string> fields = [];
        int? sessions = null;
        switch (type)
        {
            case RbacPolicyTypes.IpRestriction:
                ranges = RbacText.List(request.IpRanges ?? policy.IpRanges);
                if (ranges.Count is 0 or > 100) errors.Add("IpRanges", "1 to 100 addresses or CIDR ranges");
                foreach (var bad in ranges.Where(r => !RbacNetwork.TryParseRange(r, out _))) errors.Add("IpRanges", $"\"{bad}\" isn't an address or CIDR range (e.g. 10.20.0.0/16)");
                break;
            case RbacPolicyTypes.TimeAccess:
                window = RbacTime.Check(request.TimeWindow ?? policy.TimeWindow, "TimeWindow", errors);
                if (window is null || window.Mode == RbacTimeModes.Always) errors.Add("TimeWindow", "Choose business hours or days and hours");
                break;
            case RbacPolicyTypes.Session:
                sessions = request.MaxSessions ?? policy.MaxSessions;
                if (sessions is null or < 1 or > 100) errors.Add("MaxSessions", "1 to 100 sessions at once");
                effect = RbacPolicyEffects.Allow;   // so many sessions are allowed
                break;
            case RbacPolicyTypes.Device:
                effect = RbacPolicyEffects.Deny;    // devices nobody approved are refused
                break;
            case RbacPolicyTypes.DataScope:
                moduleKey = RbacText.Clean(request.ModuleKey ?? policy.ModuleKey)?.ToLowerInvariant();
                var module = moduleKey is null ? null : await modules.GetByKeyAsync(moduleKey, clientId, cancellationToken);
                if (module is null) errors.Add("ModuleKey", "Choose the module whose fields it covers");
                fields = RbacText.List(request.Fields ?? policy.Fields);
                if (fields.Count is 0 or > 100) errors.Add("Fields", "1 to 100 fields");
                if (module is { Fields.Count: > 0 })
                    foreach (var unknown in fields.Where(f => !module.Fields.Any(m => m.Key.Equals(f, StringComparison.OrdinalIgnoreCase))))
                        errors.Add("Fields", $"{module.Name} has no field \"{unknown}\"");
                break;
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        policy.Name = request.Name!.Trim();
        policy.Description = RbacText.Clean(request.Description);
        policy.Type = type;
        policy.Effect = effect;
        policy.AllRoles = allRoles;
        policy.RoleCodes = codes.Select(c => found[c.ToUpperInvariant()].Code).ToList();
        policy.Enabled = request.Enabled ?? policy.Enabled;
        policy.IpRanges = ranges;
        policy.TimeWindow = window;
        policy.ModuleKey = moduleKey;
        policy.Fields = fields;
        policy.MaxSessions = sessions;
        return errors;
    }

    private static Dictionary<string, string?> Snapshot(RbacAccessPolicy p) => new()
    {
        ["Name"] = p.Name, ["Description"] = p.Description, ["Type"] = p.Type, ["Effect"] = p.Effect, ["AppliesTo"] = p.AllRoles ? "All roles" : RbacChanges.Text(p.RoleCodes),
        ["Enabled"] = RbacChanges.Text(p.Enabled), ["IpRanges"] = RbacChanges.Text(p.IpRanges), ["Time"] = p.TimeWindow is null ? null : RbacTime.Describe(p.TimeWindow),
        ["Module"] = p.ModuleKey, ["Fields"] = RbacChanges.Text(p.Fields), ["MaxSessions"] = p.MaxSessions?.ToString()
    };
}
