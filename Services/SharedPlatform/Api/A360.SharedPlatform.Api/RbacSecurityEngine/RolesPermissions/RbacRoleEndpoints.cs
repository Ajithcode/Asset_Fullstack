using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.RbacSecurityEngine.RolesPermissions;

public sealed record CloneRbacRoleRequest(string? Code, string? Name, string? Description = null, string? Status = null);

/// <summary>The Module Access page: rows changed on the grid, and where the role applies.</summary>
public sealed record SaveRbacAccessGridRequest(List<RbacPermission>? Rows, string? OrganizationScope, List<string>? SiteIds);

/// <summary>Standard actions (view … export) per module, from the Permissions grid; special actions are kept.</summary>
public sealed record SaveRbacRolePermissionsRequest(List<RbacPermission>? Permissions);

public sealed record RbacModuleAccessChange(string? ModuleKey, bool Enabled, string? Scope);

public sealed record SaveRbacRoleModuleAccessRequest(List<RbacModuleAccessChange>? Modules);

/// <summary>Special actions per module (Action Rights); standard actions are kept.</summary>
public sealed record SaveRbacRoleActionRightsRequest(List<RbacPermission>? Rights);

public sealed record SaveRbacRoleFieldRulesRequest(List<RbacFieldRule>? Rules);

public sealed record RbacRoleUsersRequest(List<string>? UserIds);

/// <summary>Granted permission items of a role out of all there are (each action of each module counts one).</summary>
public sealed record RbacPermissionSummary(int Granted, int Total);

/// <summary>
/// Roles &amp; Permissions: roles and the actions they allow on each module and sub-module with a scope (all records, the
/// user's sites, own records), full-access roles, separation of duties, Data Access (sites, data class, networks, hours),
/// special action rights, field rules and who holds the role. Each tab of the role's details reads and saves its own
/// part. Needs the Shared Platform Services permissions; shared (system) roles change only for administrators.
/// </summary>
public static class RbacRoleEndpoints
{
    public static void MapRbacRoleEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/rbac-engine/roles").WithTags("RBAC & Security Engine · Roles & Permissions");
        group.MapGet("", SearchAsync).WithName("GetRbacRoles");
        group.MapGet("/summary", SummaryAsync).WithName("GetRbacRoleSummary");
        group.MapGet("/options", () => Results.Ok(new
        {
            Statuses = RbacRoleStatus.All, Scopes = RbacScopes.Ordered, StandardActions = RbacActions.Standard, OrganizationScopes = RbacOrganizationScopes.All,
            DataScopes = RbacDataScopes.All, TimeModes = RbacTimeModes.All, FieldAccess = RbacFieldAccess.Ordered
        })).WithName("GetRbacRoleOptions");
        group.MapGet("/matrix", MatrixAsync).WithName("GetRbacRoleMatrix");
        group.MapGet("/{id}", GetAsync).WithName("GetRbacRole");
        group.MapPost("", CreateAsync).WithName("CreateRbacRole");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateRbacRole");
        group.MapPost("/{id}/clone", CloneAsync).WithName("CloneRbacRole");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteRbacRole");

        // Tabs of the role's details.
        group.MapGet("/{id}/permissions", PermissionsAsync).WithName("GetRbacRolePermissions");
        group.MapPut("/{id}/permissions", SavePermissionsAsync).WithName("SaveRbacRolePermissions");
        group.MapGet("/{id}/module-access", ModuleAccessAsync).WithName("GetRbacRoleModuleAccess");
        group.MapPut("/{id}/module-access", SaveModuleAccessAsync).WithName("SaveRbacRoleModuleAccess");
        group.MapPut("/{id}/access-grid", SaveAccessGridAsync).WithName("SaveRbacRoleAccessGrid");
        group.MapGet("/{id}/data-access", DataAccessAsync).WithName("GetRbacRoleDataAccess");
        group.MapPut("/{id}/data-access", SaveDataAccessAsync).WithName("SaveRbacRoleDataAccess");
        group.MapGet("/{id}/action-rights", ActionRightsAsync).WithName("GetRbacRoleActionRights");
        group.MapPut("/{id}/action-rights", SaveActionRightsAsync).WithName("SaveRbacRoleActionRights");
        group.MapGet("/{id}/field-rules", FieldRulesAsync).WithName("GetRbacRoleFieldRules");
        group.MapPut("/{id}/field-rules", SaveFieldRulesAsync).WithName("SaveRbacRoleFieldRules");
        group.MapGet("/{id}/users", UsersAsync).WithName("GetRbacRoleUsers");
        group.MapPost("/{id}/users", AssignUsersAsync).WithName("AssignRbacRoleUsers");
        group.MapDelete("/{id}/users/{userId}", RemoveUserAsync).WithName("RemoveRbacRoleUser");
    }

    // ── List, tiles, details ────────────────────────────────────────────────

    /// <summary>The roles with how many users hold each, a page at a time.</summary>
    private static Task<IResult> SearchAsync(
        string? status, string? module, string? search, int? page, int? pageSize, HttpContext context, RbacRoleRepository roles, RbacUserRepository users,
        RbacAccessService accessService, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (number, size, skip) = RbacPage<object>.Of(page, pageSize, 10);
            var all = await roles.SearchAsync(caller.ClientId, status, module, search, cancellationToken);
            var holders = await users.CountByRoleAsync(caller.ClientId, cancellationToken);
            var modules = await accessService.ModulesWithStateAsync(caller.ClientId, cancellationToken);
            var items = all.Skip(skip).Take(size).Select(r => new
            {
                r.Id, r.Code, r.Name, r.Description, r.Status, r.IsSystem, r.FullAccess, Users = holders.GetValueOrDefault(r.Code.ToUpperInvariant()),
                Permissions = Summary(r, modules), r.UpdatedAt, r.UpdatedBy
            }).ToList<object>();
            return Results.Ok(new RbacPage<object>(items, all.Count, number, size));
        }, A360Actions.View);

    /// <summary>Total / active / inactive roles, role assignments, permission items and secured (enabled) modules.</summary>
    private static Task<IResult> SummaryAsync(
        HttpContext context, RbacRoleRepository roles, RbacUserRepository users, RbacAccessService accessService, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = await roles.SearchAsync(caller.ClientId, null, null, null, cancellationToken);
            var modules = await accessService.ModulesWithStateAsync(caller.ClientId, cancellationToken);
            return Results.Ok(new
            {
                TotalRoles = all.Count, ActiveRoles = all.Count(r => r.Status == RbacRoleStatus.Active), InactiveRoles = all.Count(r => r.Status != RbacRoleStatus.Active),
                RoleAssignments = await users.CountAssignmentsAsync(caller.ClientId, cancellationToken),
                PermissionItems = modules.Sum(m => m.Module.Actions.Count), SecuredModules = modules.Count(m => m.Enabled)
            });
        }, A360Actions.View);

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
                Modules = modules.Select(m => new { m.Module.Key, m.Module.Name, m.Module.Category, m.Module.ParentKey, m.Module.Actions, m.Enabled }),
                Roles = list.Select(r => new { r.Id, r.Code, r.Name, r.FullAccess, r.IsSystem, Access = RbacAccessEvaluator.Effective([r], modules) })
            });
        }, A360Actions.View);

    /// <summary>The role, its users, permission summary and access scope (the header of the role's details).</summary>
    private static Task<IResult> GetAsync(
        string id, HttpContext context, RbacRoleRepository roles, RbacUserRepository users, RbacAccessService accessService, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await roles.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } role)
            {
                return Results.NotFound();
            }

            var modules = await accessService.ModulesWithStateAsync(caller.ClientId, cancellationToken);
            return Results.Ok(new
            {
                Role = role, Users = await users.CountWithRoleAsync(role.Code, caller.ClientId, cancellationToken), Permissions = Summary(role, modules),
                LastUpdated = role.UpdatedAt ?? role.CreatedAt,
                AccessScope = AccessScope(role)
            });
        }, A360Actions.View);

    /// <summary>Where, on what and when the role applies, as its details show it.</summary>
    public static object AccessScope(RbacRole role)
    {
        var data = role.DataAccess ?? new RbacDataAccess();
        return new
        {
            data.OrganizationScope, data.SiteIds, data.DataScope, IpRestriction = data.IpRanges.Count == 0 ? "Not Configured" : RbacText.Join(data.IpRanges),
            TimeAccess = RbacTime.Describe(data.TimeAccess)
        };
    }

    private static Task<IResult> CreateAsync(
        SaveRbacRoleRequest request, HttpContext context, RbacRoleService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        RbacEndpoint.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var role = await service.CreateAsync(request, RbacRoleActor.Of(caller, context), cancellationToken);
            await eventLogger.LogAsync(RbacRoleService.Entity, role.Id, $"{role.Code} {role.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/rbac-engine/roles/{role.Id}", role);
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveRbacRoleRequest request, HttpContext context, RbacRoleService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        SaveAsync(id, _ => request, context, service, currentUser, access, eventLogger, cancellationToken);

    /// <summary>Duplicate: a new role with the same permissions, Data Access and field rules.</summary>
    private static Task<IResult> CloneAsync(
        string id, CloneRbacRoleRequest request, HttpContext context, RbacRoleService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        RbacEndpoint.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var role = await service.CloneAsync(id, request.Code, request.Name, RbacRoleActor.Of(caller, context), cancellationToken, request.Description, request.Status);
            await eventLogger.LogAsync(RbacRoleService.Entity, role.Id, $"{role.Code} {role.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/rbac-engine/roles/{role.Id}", role);
        }, A360Actions.Create);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, RbacRoleService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        RbacEndpoint.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            await service.DeleteAsync(id, RbacRoleActor.Of(caller, context), cancellationToken);
            await eventLogger.LogAsync(RbacRoleService.Entity, id, id, EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    // ── Permissions ─────────────────────────────────────────────────────────

    /// <summary>The Permissions grid: each module and sub-module with the standard actions it has and those granted.</summary>
    private static Task<IResult> PermissionsAsync(
        string id, HttpContext context, RbacRoleRepository roles, RbacAccessService accessService, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await roles.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } role)
            {
                return Results.NotFound();
            }

            var modules = Tree(await accessService.ModulesWithStateAsync(caller.ClientId, cancellationToken));
            return Results.Ok(new
            {
                role.FullAccess, Columns = RbacActions.Standard, Summary = Summary(role, modules),
                Rows = modules.Select(m =>
                {
                    var permission = role.FullAccess ? null : RbacAccessEvaluator.PermissionFor(role, m.Module);
                    return new
                    {
                        m.Module.Key, m.Module.Name, m.Module.ParentKey, m.Module.Category, ModuleEnabled = m.Enabled,
                        Inherited = !role.FullAccess && permission is not null && role.Permissions.All(p => p.ModuleKey != m.Module.Key),
                        Scope = role.FullAccess ? RbacScopes.All : permission?.Scope,
                        Actions = RbacActions.Standard.ToDictionary(a => a, a => new
                        {
                            Available = m.Module.Actions.Contains(a), Granted = m.Module.Actions.Contains(a) && (role.FullAccess || permission?.Actions.Contains(a) == true)
                        })
                    };
                })
            });
        }, A360Actions.View);

    private static Task<IResult> SavePermissionsAsync(
        string id, SaveRbacRolePermissionsRequest request, HttpContext context, RbacRoleService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        SaveGridAsync(id, grid => grid.Columns(request.Permissions, RbacActions.Standard).Request(), context, service, currentUser, access, eventLogger, cancellationToken);

    // ── Module Access ───────────────────────────────────────────────────────

    /// <summary>Which modules the role opens, and how far (scope).</summary>
    private static Task<IResult> ModuleAccessAsync(
        string id, HttpContext context, RbacRoleRepository roles, RbacAccessService accessService, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await roles.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } role)
            {
                return Results.NotFound();
            }

            var modules = Tree(await accessService.ModulesWithStateAsync(caller.ClientId, cancellationToken));
            return Results.Ok(new
            {
                role.FullAccess, Scopes = RbacScopes.Ordered, Columns = RbacActions.AccessGrid,
                Modules = modules.Select(m =>
                {
                    var permission = role.FullAccess ? null : RbacAccessEvaluator.PermissionFor(role, m.Module);
                    return new
                    {
                        m.Module.Key, m.Module.Name, m.Module.ParentKey, m.Module.Category, ModuleEnabled = m.Enabled, Granted = role.FullAccess || permission is not null,
                        Inherited = permission is not null && role.Permissions.All(p => p.ModuleKey != m.Module.Key),
                        Scope = role.FullAccess ? RbacScopes.All : permission?.Scope, Actions = role.FullAccess ? m.Module.Actions : permission?.Actions ?? [],
                        Available = m.Module.Actions
                    };
                })
            });
        }, A360Actions.View);

    /// <summary>Opens (with view, if nothing yet) or closes modules for the role, and sets their scope.</summary>
    private static Task<IResult> SaveModuleAccessAsync(
        string id, SaveRbacRoleModuleAccessRequest request, HttpContext context, RbacRoleService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        SaveGridAsync(id, grid => grid.Access(request.Modules).Request(), context, service, currentUser, access, eventLogger, cancellationToken);

    /// <summary>
    /// The Module Access page in one go: the grid's rows (view, create, edit, delete, configure, approve) and where the role
    /// applies. A full-access role keeps its permissions; only its scope can change.
    /// </summary>
    private static Task<IResult> SaveAccessGridAsync(
        string id, SaveRbacAccessGridRequest request, HttpContext context, RbacRoleService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        SaveRbacRoleRequest Scoped(RbacRole role, SaveRbacRoleRequest save)
        {
            if (request.OrganizationScope is null) return save;
            var data = role.DataAccess ?? new RbacDataAccess();
            return save with
            {
                DataAccess = new RbacDataAccess
                {
                    OrganizationScope = request.OrganizationScope, SiteIds = request.SiteIds ?? [], DataScope = data.DataScope, IpRanges = data.IpRanges, TimeAccess = data.TimeAccess
                }
            };
        }

        return request.Rows is not { Count: > 0 }
            ? SaveAsync(id, role => Scoped(role, SaveRbacRoleRequest.From(role)), context, service, currentUser, access, eventLogger, cancellationToken)
            : SaveGridAsync(id, grid => Scoped(grid.Role, grid.Columns(request.Rows, RbacActions.AccessGrid).Request()), context, service, currentUser, access, eventLogger, cancellationToken);
    }

    // ── Data Access ─────────────────────────────────────────────────────────

    private static Task<IResult> DataAccessAsync(
        string id, HttpContext context, RbacRoleRepository roles, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await roles.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } role
                ? Results.Ok(new
                {
                    DataAccess = role.DataAccess ?? new RbacDataAccess(), OrganizationScopes = RbacOrganizationScopes.All, DataScopes = RbacDataScopes.All,
                    TimeModes = RbacTimeModes.All, TimeAccessLabel = RbacTime.Describe(role.DataAccess?.TimeAccess)
                })
                : Results.NotFound(), A360Actions.View);

    private static Task<IResult> SaveDataAccessAsync(
        string id, RbacDataAccess request, HttpContext context, RbacRoleService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        SaveAsync(id, role => SaveRbacRoleRequest.From(role) with { DataAccess = request }, context, service, currentUser, access, eventLogger, cancellationToken);

    // ── Action Rights ───────────────────────────────────────────────────────

    /// <summary>Special actions of each module beyond the standard six (e.g. transfer, dispose, bulk-import) and which the role has.</summary>
    private static Task<IResult> ActionRightsAsync(
        string id, HttpContext context, RbacRoleRepository roles, RbacAccessService accessService, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await roles.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } role)
            {
                return Results.NotFound();
            }

            var modules = Tree(await accessService.ModulesWithStateAsync(caller.ClientId, cancellationToken));
            return Results.Ok(new
            {
                role.FullAccess,
                Modules = modules.Where(m => m.Module.Actions.Any(RbacActions.IsRight)).Select(m =>
                {
                    var permission = role.FullAccess ? null : RbacAccessEvaluator.PermissionFor(role, m.Module);
                    return new
                    {
                        m.Module.Key, m.Module.Name, m.Module.ParentKey, ModuleEnabled = m.Enabled,
                        Rights = m.Module.Actions.Where(RbacActions.IsRight).Select(a => new
                        {
                            Action = a, RbacStandardCatalogue.Describe(a).Label, RbacStandardCatalogue.Describe(a).Note, Granted = role.FullAccess || permission?.Actions.Contains(a) == true
                        })
                    };
                })
            });
        }, A360Actions.View);

    private static Task<IResult> SaveActionRightsAsync(
        string id, SaveRbacRoleActionRightsRequest request, HttpContext context, RbacRoleService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        SaveGridAsync(id, grid => grid.Rights(request.Rights).Request(), context, service, currentUser, access, eventLogger, cancellationToken);

    // ── Field Rules ─────────────────────────────────────────────────────────

    private static Task<IResult> FieldRulesAsync(
        string id, HttpContext context, RbacRoleRepository roles, RbacAccessService accessService, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await roles.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } role)
            {
                return Results.NotFound();
            }

            var modules = Tree(await accessService.ModulesWithStateAsync(caller.ClientId, cancellationToken));
            return Results.Ok(new
            {
                role.FullAccess, AccessLevels = RbacFieldAccess.Ordered, Rules = role.FieldRules,
                Modules = modules.Where(m => m.Module.Fields.Count > 0).Select(m => new { m.Module.Key, m.Module.Name, m.Module.ParentKey, m.Module.Fields })
            });
        }, A360Actions.View);

    private static Task<IResult> SaveFieldRulesAsync(
        string id, SaveRbacRoleFieldRulesRequest request, HttpContext context, RbacRoleService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        SaveAsync(id, role =>
        {
            NotFullAccess(role);
            return SaveRbacRoleRequest.From(role) with { FieldRules = request.Rules ?? [] };
        }, context, service, currentUser, access, eventLogger, cancellationToken);

    // ── User Assignments ────────────────────────────────────────────────────

    private static Task<IResult> UsersAsync(
        string id, HttpContext context, RbacRoleRepository roles, RbacUserRepository users, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await roles.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } role
                ? Results.Ok((await users.WithRoleAsync(role.Code, caller.ClientId, cancellationToken))
                    .Select(u => new
                    {
                        u.Id, u.Number, u.UserName, u.FullName, u.Email, u.Department, u.Status, u.LastLoginAt,
                        AssignedAt = u.RoleAssignments.FirstOrDefault(a => a.RoleCode.Equals(role.Code, StringComparison.OrdinalIgnoreCase))?.At
                    }))
                : Results.NotFound(), A360Actions.View);

    /// <summary>Gives the role to users (separation of duties checked for each); answers per user.</summary>
    private static Task<IResult> AssignUsersAsync(
        string id, RbacRoleUsersRequest request, HttpContext context, RbacRoleRepository roles, RbacUserService userService, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await roles.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } role)
            {
                return Results.NotFound();
            }

            var ids = RbacText.List(request.UserIds);
            if (ids.Count is 0 or > 500)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["UserIds"] = ["Choose 1 to 500 users"] });
            }

            var results = new List<RbacBulkResult>();
            foreach (var userId in ids)
            {
                results.Add(await RbacBulkResult.TryAsync(userId, async () =>
                {
                    var user = await userService.GetAsync(userId, caller.ClientId, cancellationToken);
                    if (user.RoleCodes.Contains(role.Code, StringComparer.OrdinalIgnoreCase)) return user;
                    return await userService.AssignRolesAsync(userId, [.. user.RoleCodes, role.Code], caller.ClientId, RbacAuditContext.Of(caller, context), cancellationToken);
                }));
            }

            return Results.Ok(new { Succeeded = results.Count(r => r.Ok), Failed = results.Count(r => !r.Ok), Results = results });
        }, A360Actions.Edit);

    private static Task<IResult> RemoveUserAsync(
        string id, string userId, HttpContext context, RbacRoleRepository roles, RbacUserService userService, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        RbacEndpoint.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await roles.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } role)
            {
                return Results.NotFound();
            }

            var user = await userService.GetAsync(userId, caller.ClientId, cancellationToken);
            if (!user.RoleCodes.Contains(role.Code, StringComparer.OrdinalIgnoreCase))
            {
                return Results.NoContent();
            }

            await userService.AssignRolesAsync(userId, user.RoleCodes.Where(c => !c.Equals(role.Code, StringComparison.OrdinalIgnoreCase)).ToList(), caller.ClientId,
                RbacAuditContext.Of(caller, context), cancellationToken);
            return Results.NoContent();
        }, A360Actions.Edit);

    // ── Helpers ─────────────────────────────────────────────────────────────

    private static Task<IResult> SaveAsync(
        string id, Func<RbacRole, SaveRbacRoleRequest> change, HttpContext context, RbacRoleService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        RbacEndpoint.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var role = await service.UpdateAsync(id, change, RbacRoleActor.Of(caller, context), cancellationToken);
            await eventLogger.LogAsync(RbacRoleService.Entity, role.Id, $"{role.Code} {role.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(role);
        }, A360Actions.Edit);

    private static Task<IResult> SaveGridAsync(
        string id, Func<RbacRoleGrid, SaveRbacRoleRequest> change, HttpContext context, RbacRoleService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        RbacEndpoint.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var role = await service.UpdateGridAsync(id, change, RbacRoleActor.Of(caller, context), cancellationToken);
            await eventLogger.LogAsync(RbacRoleService.Entity, role.Id, $"{role.Code} {role.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(role);
        }, A360Actions.Edit);

    private static void NotFullAccess(RbacRole role)
    {
        if (role.FullAccess) throw PlatformException.Conflict($"{role.Name} has full access to everything; take full access away to choose permissions.");
    }

    public static RbacPermissionSummary Summary(RbacRole role, IEnumerable<(RbacModule Module, bool Enabled)> modules)
    {
        int granted = 0, total = 0;
        foreach (var (module, _) in modules)
        {
            total += module.Actions.Count;
            granted += role.FullAccess ? module.Actions.Count : RbacAccessEvaluator.PermissionFor(role, module)?.Actions.Count(module.Actions.Contains) ?? 0;
        }

        return new RbacPermissionSummary(granted, total);
    }

    /// <summary>Top-level modules in order, each followed by its sub-modules.</summary>
    public static List<(RbacModule Module, bool Enabled)> Tree(List<(RbacModule Module, bool Enabled)> modules)
    {
        var keys = modules.Select(m => m.Module.Key).ToHashSet();
        var top = modules.Where(m => m.Module.ParentKey is null || !keys.Contains(m.Module.ParentKey)).OrderBy(m => m.Module.SortOrder).ThenBy(m => m.Module.Name);
        var result = new List<(RbacModule, bool)>();
        foreach (var parent in top)
        {
            result.Add(parent);
            result.AddRange(modules.Where(m => m.Module.ParentKey == parent.Module.Key).OrderBy(m => m.Module.SortOrder).ThenBy(m => m.Module.Name));
        }

        return result;
    }
}

/// <summary>The outcome for one item of a bulk action.</summary>
public sealed record RbacBulkResult(string Id, bool Ok, string? Message, string? UserName = null)
{
    public static async Task<RbacBulkResult> TryAsync(string id, Func<Task<RbacUser>> action)
    {
        try
        {
            var user = await action();
            return new RbacBulkResult(id, true, null, user.UserName);
        }
        catch (PlatformException refusal)
        {
            return new RbacBulkResult(id, false, refusal.Message);
        }
        catch (RbacValidationException invalid)
        {
            return new RbacBulkResult(id, false, string.Join(" ", invalid.Errors.SelectMany(e => e.Value)));
        }
    }
}
