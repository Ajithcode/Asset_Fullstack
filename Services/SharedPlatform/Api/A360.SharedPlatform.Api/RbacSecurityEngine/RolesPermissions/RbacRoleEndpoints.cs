using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.RbacSecurityEngine.RolesPermissions;

public sealed record SaveRbacRoleRequest(
    string? Code, string? Name, string? Description, string? Status, bool? FullAccess, List<RbacPermission>? Permissions, List<string>? ConflictingRoleCodes);

public sealed record CloneRbacRoleRequest(string? Code, string? Name);

/// <summary>
/// Roles &amp; Permissions: roles and the actions they allow on each module with a scope (all records, the user's sites,
/// own records), full-access roles, and separation of duties (roles nobody may hold together). The matrix shows every role
/// against every module. Needs the Shared Platform Services permissions; shared (system) roles change only for
/// administrators, the Administrator role always keeps full access and system roles can't be deleted.
/// </summary>
public static class RbacRoleEndpoints
{
    private const string Entity = "RbacRole";

    public static void MapRbacRoleEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/rbac-engine/roles").WithTags("RBAC & Security Engine · Roles & Permissions");
        group.MapGet("", SearchAsync).WithName("GetRbacRoles");
        group.MapGet("/options", () => Results.Ok(new { Statuses = RbacRoleStatus.All, Scopes = RbacScopes.Ordered, StandardActions = RbacActions.Standard }))
            .WithName("GetRbacRoleOptions");
        group.MapGet("/matrix", MatrixAsync).WithName("GetRbacRoleMatrix");
        group.MapGet("/{id}", GetAsync).WithName("GetRbacRole");
        group.MapGet("/{id}/users", UsersAsync).WithName("GetRbacRoleUsers");
        group.MapPost("", CreateAsync).WithName("CreateRbacRole");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateRbacRole");
        group.MapPost("/{id}/clone", CloneAsync).WithName("CloneRbacRole");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteRbacRole");
    }

    private static Task<IResult> SearchAsync(
        string? status, string? module, string? search, HttpContext context, RbacRoleRepository roles, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await roles.SearchAsync(caller.ClientId, status, module, search, cancellationToken)), A360Actions.View);

    /// <summary>Every active role against every module: the actions allowed and their scope.</summary>
    private static Task<IResult> MatrixAsync(
        HttpContext context, RbacRoleRepository roles, RbacAccessService accessService, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var modules = await accessService.ModulesWithStateAsync(caller.ClientId, cancellationToken);
            var list = await roles.SearchAsync(caller.ClientId, RbacRoleStatus.Active, null, null, cancellationToken);
            return Results.Ok(new
            {
                Modules = modules.Select(m => new { m.Module.Key, m.Module.Name, m.Module.Category, m.Module.Actions, m.Enabled }),
                Roles = list.Select(r => new { r.Id, r.Code, r.Name, r.FullAccess, r.IsSystem, Access = RbacAccessEvaluator.Effective([r], modules) })
            });
        }, A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, RbacRoleRepository roles, RbacUserRepository users, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await roles.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } role
                ? Results.Ok(new { Role = role, Users = await users.CountWithRoleAsync(role.Code, caller.ClientId, cancellationToken) })
                : Results.NotFound(), A360Actions.View);

    private static Task<IResult> UsersAsync(
        string id, HttpContext context, RbacRoleRepository roles, RbacUserRepository users, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await roles.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } role
                ? Results.Ok((await users.WithRoleAsync(role.Code, caller.ClientId, cancellationToken)).Select(u => new { u.Id, u.Number, u.UserName, u.FullName, u.Email, u.Status }))
                : Results.NotFound(), A360Actions.View);

    private static Task<IResult> CreateAsync(
        SaveRbacRoleRequest request, HttpContext context, RbacRoleRepository roles, RbacUserRepository users, RbacModuleRepository modules, RbacNumbers numbers,
        RbacAuditTrail audit, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var role = new RbacRole
            {
                Status = RbacRoleStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            if (await ApplyAsync(role, request, roles, users, modules, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            role.Code ??= await numbers.RoleAsync(caller.ClientId, cancellationToken);
            role = await roles.CreateAsync(role, cancellationToken);
            await audit.RecordAsync(RbacAuditContext.Of(caller, context), caller.ClientId, new RbacAuditRecord(
                RbacAuditCategories.Role, "Created", Entity, role.Id, $"{role.Code} {role.Name}", Changes: RbacChanges.Between(null, Snapshot(role))), cancellationToken);
            await eventLogger.LogAsync(Entity, role.Id, $"{role.Code} {role.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/rbac-engine/roles/{role.Id}", role);
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveRbacRoleRequest request, HttpContext context, RbacRoleRepository roles, RbacUserRepository users, RbacModuleRepository modules,
        RbacAuditTrail audit, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await roles.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } role || (role.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            var before = Snapshot(role);
            if (await ApplyAsync(role, request, roles, users, modules, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            role.UpdatedAt = DateTime.UtcNow;
            role.UpdatedBy = caller.Actor.Name;
            await roles.UpdateAsync(role.Id, role, cancellationToken);
            var changes = RbacChanges.Between(before, Snapshot(role));
            await audit.RecordAsync(RbacAuditContext.Of(caller, context), caller.ClientId, new RbacAuditRecord(
                RbacAuditCategories.Role, changes.Any(c => c.Field.StartsWith("Permission", StringComparison.Ordinal) || c.Field == "FullAccess") ? "PermissionsChanged" : "Updated",
                Entity, role.Id, $"{role.Code} {role.Name}", Changes: changes), cancellationToken);
            await eventLogger.LogAsync(Entity, role.Id, $"{role.Code} {role.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(role);
        }, A360Actions.Edit);

    /// <summary>A new role with the same permissions (never system, never full access unless the source was a client role with it).</summary>
    private static Task<IResult> CloneAsync(
        string id, CloneRbacRoleRequest request, HttpContext context, RbacRoleRepository roles, RbacUserRepository users, RbacModuleRepository modules,
        RbacNumbers numbers, RbacAuditTrail audit, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await roles.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } source)
            {
                return Results.NotFound();
            }

            var copy = new SaveRbacRoleRequest(request.Code, request.Name ?? $"{source.Name} (copy)", source.Description, RbacRoleStatus.Active, source.FullAccess,
                source.Permissions.Select(p => new RbacPermission { ModuleKey = p.ModuleKey, Actions = [.. p.Actions], Scope = p.Scope }).ToList(), [.. source.ConflictingRoleCodes]);
            return await CreateAsync(copy, context, roles, users, modules, numbers, audit, currentUser, access, eventLogger, cancellationToken);
        }, A360Actions.Create);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, RbacRoleRepository roles, RbacUserRepository users, RbacAuditTrail audit, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await roles.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } role || (role.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            if (role.IsSystem)
            {
                return Results.Conflict(new { message = $"{role.Name} is a system role and can't be deleted." });
            }

            var holders = await users.CountWithRoleAsync(role.Code, caller.ClientId, cancellationToken);
            if (holders > 0)
            {
                return Results.Conflict(new { message = $"{holders} user(s) still hold {role.Code}. Take it from them first, or set the role Inactive." });
            }

            role.IsDeleted = true;
            role.UpdatedAt = DateTime.UtcNow;
            role.UpdatedBy = caller.Actor.Name;
            await roles.UpdateAsync(role.Id, role, cancellationToken);
            await audit.RecordAsync(RbacAuditContext.Of(caller, context), caller.ClientId, new RbacAuditRecord(
                RbacAuditCategories.Role, "Deleted", Entity, role.Id, $"{role.Code} {role.Name}"), cancellationToken);
            await eventLogger.LogAsync(Entity, role.Id, $"{role.Code} {role.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    private static async Task<RbacErrors> ApplyAsync(
        RbacRole role, SaveRbacRoleRequest request, RbacRoleRepository roles, RbacUserRepository users, RbacModuleRepository modules, PlatformCaller caller,
        CancellationToken cancellationToken)
    {
        var errors = new RbacErrors();
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 100) errors.Add("Name", "Name is required (at most 100 characters)");
        if (request.Description?.Length > 1000) errors.Add("Description", "Description is at most 1000 characters");

        var code = RbacText.Clean(request.Code)?.ToUpperInvariant();
        if (code is not null && role.Id is not null && !code.Equals(role.Code, StringComparison.OrdinalIgnoreCase)) errors.Add("Code", "A role's code can't change: users refer to it");
        else if (code is not null && !RbacText.IsCode(code)) errors.Add("Code", "Code is at most 30 letters, digits, '-' or '_'");
        else if (code is not null && role.Id is null && await roles.CodeTakenAsync(code, caller.ClientId, null, cancellationToken)) errors.Add("Code", $"There is already a role {code}");

        var status = RbacText.Pick(request.Status, RbacRoleStatus.All, role.Status ?? RbacRoleStatus.Active);
        if (status.Length == 0) errors.Add("Status", "Status is Active or Inactive");
        var fullAccess = request.FullAccess ?? role.FullAccess;
        if (role.Code == RbacStandardCatalogue.AdministratorRole && role.IsSystem && (!fullAccess || status != RbacRoleStatus.Active))
            errors.Add("FullAccess", "The Administrator role always has full access and stays active");

        // Permissions: known modules and their actions only; one entry per module.
        List<RbacPermission> permissions = fullAccess ? [] : request.Permissions ?? role.Permissions;
        Dictionary<string, RbacModule> known = permissions.Count == 0 ? [] : (await modules.SearchAsync(caller.ClientId, null, null, cancellationToken)).GroupBy(m => m.Key).ToDictionary(g => g.Key, g => g.First());
        foreach (var permission in permissions)
        {
            permission.ModuleKey = permission.ModuleKey?.Trim().ToLowerInvariant() ?? "";
            permission.Actions = RbacText.List(permission.Actions).Select(a => a.ToLowerInvariant()).Distinct().ToList();
            permission.Scope = RbacText.Pick(permission.Scope, RbacScopes.Ordered, RbacScopes.All);
            if (!known.TryGetValue(permission.ModuleKey, out var module)) { errors.Add("Permissions", $"There is no module \"{permission.ModuleKey}\""); continue; }
            if (permission.Actions.Count == 0) errors.Add("Permissions", $"{module.Name}: choose at least one action");
            foreach (var unknown in permission.Actions.Where(a => !module.Actions.Contains(a))) errors.Add("Permissions", $"{module.Name} has no action \"{unknown}\" ({RbacText.Join(module.Actions)})");
            if (permission.Scope.Length == 0) errors.Add("Permissions", $"{module.Name}: scope is one of {RbacText.Join(RbacScopes.Ordered)}");
        }

        foreach (var duplicate in permissions.GroupBy(p => p.ModuleKey).Where(g => g.Key.Length > 0 && g.Count() > 1))
            errors.Add("Permissions", $"Module \"{duplicate.Key}\" is listed more than once");

        // Separation of duties: conflicting roles must exist, and nobody may already hold both.
        var conflicts = RbacText.List(request.ConflictingRoleCodes ?? role.ConflictingRoleCodes).Select(c => c.ToUpperInvariant()).ToList();
        var ownCode = code ?? role.Code;
        if (ownCode is not null && conflicts.Contains(ownCode, StringComparer.OrdinalIgnoreCase)) errors.Add("ConflictingRoleCodes", "A role can't conflict with itself");
        var found = await roles.GetByCodesAsync(conflicts, caller.ClientId, cancellationToken);
        foreach (var missing in conflicts.Where(c => !found.ContainsKey(c))) errors.Add("ConflictingRoleCodes", $"There is no role {missing}");
        if (ownCode is not null && role.Id is not null)
        {
            foreach (var other in conflicts.Where(found.ContainsKey))
            {
                var both = (await users.WithRoleAsync(ownCode, caller.ClientId, cancellationToken)).Where(u => u.RoleCodes.Contains(other, StringComparer.OrdinalIgnoreCase)).ToList();
                if (both.Count > 0) errors.Add("ConflictingRoleCodes", $"{RbacText.Join(both.Take(5).Select(u => u.UserName))} already hold both {ownCode} and {other}");
            }
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        role.Code = code ?? role.Code!;   // null for a new role until it is numbered
        role.Name = request.Name!.Trim();
        role.Description = RbacText.Clean(request.Description);
        role.Status = status;
        role.FullAccess = fullAccess;
        role.Permissions = permissions;
        role.ConflictingRoleCodes = conflicts.Select(c => found[c].Code).ToList();
        return errors;
    }

    private static Dictionary<string, string?> Snapshot(RbacRole r)
    {
        var snapshot = new Dictionary<string, string?>
        {
            ["Name"] = r.Name, ["Description"] = r.Description, ["Status"] = r.Status, ["FullAccess"] = RbacChanges.Text(r.FullAccess),
            ["ConflictingRoles"] = RbacChanges.Text(r.ConflictingRoleCodes)
        };
        foreach (var permission in r.Permissions)
        {
            snapshot[$"Permission:{permission.ModuleKey}"] = $"{RbacChanges.Text(permission.Actions)} ({permission.Scope})";
        }

        return snapshot;
    }
}
