using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.RbacSecurityEngine.ModuleAccess;

public sealed record SaveRbacModuleRequest(
    string? Key, string? Name, string? Description, string? Category, List<string>? Actions, int? SortOrder, string? ParentKey = null, List<RbacModuleField>? Fields = null);

public sealed record RbacModuleView(
    string Id, string Key, string Name, string? Description, string? Category, IReadOnlyList<string> Actions, bool IsSystem, bool IsShared, bool Enabled, int SortOrder,
    string? ParentKey, IReadOnlyList<RbacModuleField> Fields, IReadOnlyList<string> SpecialActions)
{
    public static RbacModuleView From(RbacModule m, bool enabled) =>
        new(m.Id, m.Key, m.Name, m.Description, m.Category, m.Actions, m.IsSystem, m.ClientId is null, enabled, m.SortOrder, m.ParentKey, m.Fields,
            m.Actions.Where(RbacActions.IsSpecial).ToList());
}

/// <summary>
/// Module Access: the modules access is granted on (standard ones seeded, a client's own added here), switching a module
/// off for everyone, and the check API other modules call to ask whether a user may do something. Managing needs the
/// Shared Platform Services permissions; checking needs view (services always may).
/// </summary>
public static class RbacModuleAccessEndpoints
{
    private const string Entity = "RbacModule";

    public static void MapRbacModuleAccessEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/rbac-engine/modules").WithTags("RBAC & Security Engine · Module Access");
        group.MapGet("", SearchAsync).WithName("GetRbacModules");
        group.MapGet("/options", () => Results.Ok(new { StandardActions = RbacActions.Standard, Scopes = RbacScopes.Ordered, Statuses = RbacModuleStatus.All }))
            .WithName("GetRbacModuleOptions");
        group.MapGet("/summary", SummaryAsync).WithName("GetRbacModuleSummary");
        group.MapGet("/tree", TreeAsync).WithName("GetRbacModuleTree");
        group.MapGet("/{id}", GetAsync).WithName("GetRbacModule");
        group.MapPost("", CreateAsync).WithName("CreateRbacModule");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateRbacModule");
        group.MapPost("/{id}/enable", (string id, HttpContext c, RbacModuleRepository m, RbacAccessService a, RbacAuditTrail t, ICurrentUserAccessor u, ICallerAccessProvider p, IEventLogger l, CancellationToken ct) =>
            SetEnabledAsync(id, true, c, m, a, t, u, p, l, ct)).WithName("EnableRbacModule");
        group.MapPost("/{id}/disable", (string id, HttpContext c, RbacModuleRepository m, RbacAccessService a, RbacAuditTrail t, ICurrentUserAccessor u, ICallerAccessProvider p, IEventLogger l, CancellationToken ct) =>
            SetEnabledAsync(id, false, c, m, a, t, u, p, l, ct)).WithName("DisableRbacModule");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteRbacModule");

        var access = routes.MapGroup("/api/rbac-engine/access").WithTags("RBAC & Security Engine · Module Access");
        access.MapPost("/check", CheckAsync).WithName("CheckRbacAccess");
        access.MapGet("/sites", SitesAsync).WithName("GetRbacSites");
    }

    /// <summary>
    /// The tiles: modules and sub-modules; how many of those switched on at least one active role (other than full-access
    /// ones) opens; active roles that open anything; modules switched off; access policy rules.
    /// </summary>
    private static Task<IResult> SummaryAsync(
        HttpContext context, RbacAccessService accessService, RbacRoleRepository roles, RbacAccessPolicyRepository policies, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var modules = await accessService.ModulesWithStateAsync(caller.ClientId, cancellationToken);
            var active = await roles.SearchAsync(caller.ClientId, RbacRoleStatus.Active, null, null, cancellationToken);
            var on = modules.Where(m => m.Enabled).ToList();
            var opened = on.Count(m => active.Any(r => !r.FullAccess && RbacAccessEvaluator.PermissionFor(r, m.Module) is not null));
            var (rules, rulesOn) = await policies.CountAsync(caller.ClientId, cancellationToken);
            return Results.Ok(new
            {
                TotalModules = modules.Count(m => m.Module.ParentKey is null), SubModules = modules.Count(m => m.Module.ParentKey is not null),
                ConfiguredPercent = on.Count == 0 ? 0 : Math.Round(opened * 100.0 / on.Count, 1),
                RolesWithAccess = active.Count(r => r.FullAccess || r.Permissions.Any(p => p.Actions.Count > 0)),
                RestrictedModules = modules.Count(m => !m.Enabled), PolicyRules = rules, PolicyRulesEnabled = rulesOn
            });
        }, A360Actions.View);

    /// <summary>The organizations of Master Data with their sites, for site lists; sites of none come last.</summary>
    private static Task<IResult> SitesAsync(
        HttpContext context, RbacSites sites, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await sites.TreeAsync(caller.ClientId, cancellationToken)), A360Actions.View);

    /// <summary>Top-level modules with their sub-modules under them.</summary>
    private static Task<IResult> TreeAsync(
        HttpContext context, RbacAccessService accessService, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var modules = await accessService.ModulesWithStateAsync(caller.ClientId, cancellationToken);
            var keys = modules.Select(m => m.Module.Key).ToHashSet();
            return Results.Ok(modules.Where(m => m.Module.ParentKey is null || !keys.Contains(m.Module.ParentKey))
                .OrderBy(m => m.Module.SortOrder).ThenBy(m => m.Module.Name)
                .Select(m => new
                {
                    Module = RbacModuleView.From(m.Module, m.Enabled),
                    SubModules = modules.Where(c => c.Module.ParentKey == m.Module.Key).OrderBy(c => c.Module.SortOrder).ThenBy(c => c.Module.Name)
                        .Select(c => RbacModuleView.From(c.Module, c.Enabled))
                }));
        }, A360Actions.View);

    private static Task<IResult> SearchAsync(
        string? category, string? search, HttpContext context, RbacModuleRepository modules, RbacAccessService accessService, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var states = (await accessService.ModulesWithStateAsync(caller.ClientId, cancellationToken)).ToDictionary(s => s.Module.Id, s => s.Enabled);
            var list = await modules.SearchAsync(caller.ClientId, category, search, cancellationToken);
            return Results.Ok(list.Where(m => states.ContainsKey(m.Id)).Select(m => RbacModuleView.From(m, states[m.Id])));
        }, A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, RbacModuleRepository modules, RbacRoleRepository roles, RbacAccessService accessService, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await modules.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } module)
            {
                return Results.NotFound();
            }

            var granting = (await roles.SearchAsync(caller.ClientId, null, module.Key, null, cancellationToken))
                .Select(r => new { r.Code, r.Name, r.Status, r.FullAccess, Permission = r.Permissions.FirstOrDefault(p => p.ModuleKey == module.Key) });
            return Results.Ok(new { Module = RbacModuleView.From(module, await accessService.IsEnabledAsync(module, caller.ClientId, cancellationToken)), Roles = granting });
        }, A360Actions.View);

    private static Task<IResult> CreateAsync(
        SaveRbacModuleRequest request, HttpContext context, RbacModuleRepository modules, RbacAuditTrail audit, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var module = new RbacModule
            {
                Status = RbacModuleStatus.Enabled, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            if (await ApplyAsync(module, request, modules, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            module = await modules.CreateAsync(module, cancellationToken);
            await audit.RecordAsync(RbacAuditContext.Of(caller, context), caller.ClientId, new RbacAuditRecord(
                RbacAuditCategories.Module, "Created", Entity, module.Id, module.Name, Changes: RbacChanges.Between(null, Snapshot(module)), Module: module.Key), cancellationToken);
            await eventLogger.LogAsync(Entity, module.Id, $"{module.Key} {module.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/rbac-engine/modules/{module.Id}", RbacModuleView.From(module, true));
        }, A360Actions.Create);

    /// <summary>A client's own module: everything. A standard module: name and actions come from the platform; only the sort order changes here.</summary>
    private static Task<IResult> UpdateAsync(
        string id, SaveRbacModuleRequest request, HttpContext context, RbacModuleRepository modules, RbacAccessService accessService, RbacAuditTrail audit,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await modules.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } module || (module.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            var before = Snapshot(module);
            if (module.IsSystem)
            {
                if (request.SortOrder is < 0 or > 100000) return Results.ValidationProblem(new Dictionary<string, string[]> { ["SortOrder"] = ["0 to 100000"] });
                module.SortOrder = request.SortOrder ?? module.SortOrder;
            }
            else if (await ApplyAsync(module, request, modules, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            module.UpdatedAt = DateTime.UtcNow;
            module.UpdatedBy = caller.Actor.Name;
            await modules.UpdateAsync(module.Id, module, cancellationToken);
            await audit.RecordAsync(RbacAuditContext.Of(caller, context), caller.ClientId, new RbacAuditRecord(
                RbacAuditCategories.Module, "Updated", Entity, module.Id, module.Name, Changes: RbacChanges.Between(before, Snapshot(module)), Module: module.Key), cancellationToken);
            await eventLogger.LogAsync(Entity, module.Id, $"{module.Key} {module.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(RbacModuleView.From(module, await accessService.IsEnabledAsync(module, caller.ClientId, cancellationToken)));
        }, A360Actions.Edit);

    /// <summary>
    /// Switches a module on or off. A shared module is switched for the caller's client only (administrators without a
    /// client switch it for everyone); a disabled module grants nobody anything.
    /// </summary>
    private static Task<IResult> SetEnabledAsync(
        string id, bool enabled, HttpContext context, RbacModuleRepository modules, RbacAccessService accessService, RbacAuditTrail audit,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await modules.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } module)
            {
                return Results.NotFound();
            }

            if (await accessService.IsEnabledAsync(module, caller.ClientId, cancellationToken) == enabled)
            {
                return Results.Conflict(new { message = $"{module.Name} is already {(enabled ? "enabled" : "disabled")}." });
            }

            var now = DateTime.UtcNow;
            if (module.ClientId is null && caller.ClientId is not null)
            {
                await modules.SetEnabledForClientAsync(caller.ClientId, module.Key, enabled, caller.Actor.Name, now, cancellationToken);
            }
            else
            {
                module.Status = enabled ? RbacModuleStatus.Enabled : RbacModuleStatus.Disabled;
                module.UpdatedAt = now;
                module.UpdatedBy = caller.Actor.Name;
                await modules.UpdateAsync(module.Id, module, cancellationToken);
            }

            var action = enabled ? "Enabled" : "Disabled";
            await audit.RecordAsync(RbacAuditContext.Of(caller, context), caller.ClientId, new RbacAuditRecord(
                RbacAuditCategories.Module, action, Entity, module.Id, module.Name,
                Changes: [new RbacAuditChange { Field = "Enabled", Before = RbacChanges.Text(!enabled), After = RbacChanges.Text(enabled) }], Module: module.Key), cancellationToken);
            await eventLogger.LogAsync(Entity, module.Id, $"{module.Key} {module.Name}", action, cancellationToken);
            return Results.Ok(RbacModuleView.From(module, enabled));
        }, A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, RbacModuleRepository modules, RbacRoleRepository roles, RbacAuditTrail audit, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await modules.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } module || (module.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            if (module.IsSystem)
            {
                return Results.Conflict(new { message = $"{module.Name} is a standard module; disable it instead." });
            }

            var children = await modules.CountChildrenAsync(module.Key, caller.ClientId, cancellationToken);
            if (children > 0)
            {
                return Results.Conflict(new { message = $"{module.Name} still has {children} sub-module(s). Delete or move them first." });
            }

            var used = await roles.CountUsingModuleAsync(module.Key, cancellationToken);
            if (used > 0)
            {
                return Results.Conflict(new { message = $"{used} role(s) still grant access to {module.Name}. Take it out of them first, or disable the module." });
            }

            module.IsDeleted = true;
            module.UpdatedAt = DateTime.UtcNow;
            module.UpdatedBy = caller.Actor.Name;
            await modules.UpdateAsync(module.Id, module, cancellationToken);
            await audit.RecordAsync(RbacAuditContext.Of(caller, context), caller.ClientId, new RbacAuditRecord(
                RbacAuditCategories.Module, "Deleted", Entity, module.Id, module.Name, Module: module.Key), cancellationToken);
            await eventLogger.LogAsync(Entity, module.Id, $"{module.Key} {module.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    /// <summary>May this user do this action in this module (on this record)? Answers allowed / denied with the reason.</summary>
    private static Task<IResult> CheckAsync(
        RbacAccessRequest request, HttpContext context, RbacAccessService accessService, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var errors = new RbacErrors();
            if (string.IsNullOrWhiteSpace(request.User)) errors.Add("User", "Name the user (id, user name, email or number)");
            if (string.IsNullOrWhiteSpace(request.Module)) errors.Add("Module", "Name the module (its key)");
            if (!RbacText.IsAction(request.Action?.Trim().ToLowerInvariant())) errors.Add("Action", "Name the action, e.g. view or edit");
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            return Results.Ok(await accessService.CheckAsync(request, caller.ClientId, RbacAuditContext.Of(caller, context), cancellationToken));
        }, A360Actions.View);

    private static async Task<RbacErrors> ApplyAsync(RbacModule module, SaveRbacModuleRequest request, RbacModuleRepository modules, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var errors = new RbacErrors();
        var key = RbacText.Clean(request.Key)?.ToLowerInvariant() ?? module.Key;
        if (!RbacText.IsModuleKey(key)) errors.Add("Key", "Key is 1 to 50 lower-case letters, digits or '-'");
        else if (key != module.Key && module.Id is not null)
            errors.Add("Key", "A module's key can't change: roles refer to it");
        else if (module.Id is null && await modules.KeyTakenAsync(key, caller.ClientId, null, cancellationToken))
            errors.Add("Key", $"There is already a module {key}");
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 100) errors.Add("Name", "Name is required (at most 100 characters)");
        if (request.Description?.Length > 1000) errors.Add("Description", "Description is at most 1000 characters");
        if (request.Category?.Trim().Length > 50) errors.Add("Category", "Category is at most 50 characters");
        if (request.SortOrder is < 0 or > 100000) errors.Add("SortOrder", "0 to 100000");
        var actions = RbacText.List(request.Actions ?? module.Actions).Select(a => a.ToLowerInvariant()).Distinct().ToList();
        if (actions.Count is 0 or > 30) errors.Add("Actions", "A module has 1 to 30 actions");
        foreach (var action in actions.Where(a => !RbacText.IsAction(a))) errors.Add("Actions", $"\"{action}\": actions are lower-case letters, digits or '-'");
        if (!actions.Contains(RbacActions.View)) errors.Add("Actions", "Every module has the view action");

        // Sub-modules: one level, under a module the client can see.
        var parentKey = request.ParentKey is null ? module.ParentKey : RbacText.Clean(request.ParentKey)?.ToLowerInvariant();
        if (parentKey is not null)
        {
            var parent = await modules.GetByKeyAsync(parentKey, caller.ClientId, cancellationToken);
            if (parentKey == key) errors.Add("ParentKey", "A module can't be its own sub-module");
            else if (parent is null) errors.Add("ParentKey", $"There is no module {parentKey}");
            else if (parent.ParentKey is not null) errors.Add("ParentKey", $"{parent.Name} is itself a sub-module; sub-modules go one level deep");
            else if (module.Id is not null && await modules.CountChildrenAsync(module.Key, caller.ClientId, cancellationToken) > 0)
                errors.Add("ParentKey", $"{module.Name} has sub-modules of its own, so it can't become one");
        }

        var fields = new List<RbacModuleField>();
        foreach (var field in request.Fields ?? module.Fields)
        {
            var fieldKey = field.Key?.Trim() ?? "";
            if (!RbacText.IsFieldKey(fieldKey)) { errors.Add("Fields", $"\"{fieldKey}\": field keys are letters, digits, '-', '_' or '.'"); continue; }
            if (string.IsNullOrWhiteSpace(field.Label) || field.Label.Trim().Length > 100) { errors.Add("Fields", $"{fieldKey}: a label of at most 100 characters"); continue; }
            fields.Add(new RbacModuleField { Key = fieldKey, Label = field.Label.Trim(), Sensitive = field.Sensitive });
        }

        if (fields.Count > 200) errors.Add("Fields", "At most 200 fields");
        foreach (var duplicate in fields.GroupBy(f => f.Key, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)) errors.Add("Fields", $"Field {duplicate.Key} is listed twice");

        if (errors.Count > 0)
        {
            return errors;
        }

        module.Key = key;
        module.Name = request.Name!.Trim();
        module.Description = RbacText.Clean(request.Description);
        module.Category = RbacText.Clean(request.Category);
        module.Actions = actions;
        module.SortOrder = request.SortOrder ?? module.SortOrder;
        module.ParentKey = parentKey;
        module.Fields = fields;
        return errors;
    }

    private static Dictionary<string, string?> Snapshot(RbacModule m) => new()
    {
        ["Key"] = m.Key, ["Name"] = m.Name, ["Description"] = m.Description, ["Category"] = m.Category, ["Actions"] = RbacChanges.Text(m.Actions),
        ["SortOrder"] = m.SortOrder.ToString(), ["Parent"] = m.ParentKey, ["Fields"] = RbacChanges.Text(m.Fields.Select(f => f.Key))
    };
}
