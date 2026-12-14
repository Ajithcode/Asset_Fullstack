using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.RbacSecurityEngine.Users;

public sealed record AssignRbacRolesRequest(List<string>? RoleCodes);

public sealed record RbacUserActionRequest(string? Remarks);

/// <summary>
/// Users: the engine's own register of people, their roles, sites and access window; lock / unlock; and what each user
/// may do on every module. Needs the Shared Platform Services permissions.
/// </summary>
public static class RbacUserEndpoints
{
    private const string Entity = "RbacUser";

    public static void MapRbacUserEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/rbac-engine/users").WithTags("RBAC & Security Engine · Users");
        group.MapGet("", SearchAsync).WithName("GetRbacUsers");
        group.MapGet("/summary", SummaryAsync).WithName("GetRbacUserSummary");
        group.MapGet("/options", () => Results.Ok(new { Statuses = RbacUserStatus.All, EditableStatuses = RbacUserStatus.Editable })).WithName("GetRbacUserOptions");
        group.MapGet("/{id}", GetAsync).WithName("GetRbacUser");
        group.MapGet("/{id}/access", AccessAsync).WithName("GetRbacUserAccess");
        group.MapPost("", CreateAsync).WithName("CreateRbacUser");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateRbacUser");
        group.MapPut("/{id}/roles", AssignRolesAsync).WithName("AssignRbacUserRoles");
        group.MapPost("/{id}/lock", LockAsync).WithName("LockRbacUser");
        group.MapPost("/{id}/unlock", UnlockAsync).WithName("UnlockRbacUser");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteRbacUser");
    }

    /// <summary>Like PlatformAccess.RunAsync, also answering validation refusals with 400.</summary>
    private static Task<IResult> Run(
        HttpContext context, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken, Func<PlatformCaller, Task<IResult>> body,
        string action) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            try
            {
                return await body(caller);
            }
            catch (RbacValidationException invalid)
            {
                return Results.ValidationProblem(invalid.Errors);
            }
        }, action);

    private static Task<IResult> SearchAsync(
        string? status, string? role, string? department, string? siteId, string? search, int? limit, HttpContext context, RbacUserRepository users,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await users.SearchAsync(new RbacUserQuery(caller.ClientId, status, role, department, siteId, search, limit ?? 500), cancellationToken)), A360Actions.View);

    private static Task<IResult> SummaryAsync(
        HttpContext context, RbacUserRepository users, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await users.CountByStatusAsync(caller.ClientId, cancellationToken)), A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, RbacUserRepository users, RbacRoleRepository roles, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await users.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } user)
            {
                return Results.NotFound();
            }

            var held = await roles.GetByCodesAsync(user.RoleCodes, caller.ClientId, cancellationToken);
            return Results.Ok(new
            {
                User = user,
                Roles = user.RoleCodes.Select(c => held.GetValueOrDefault(c.ToUpperInvariant())).OfType<RbacRole>().Select(r => new { r.Id, r.Code, r.Name, r.Status, r.FullAccess }),
                Blocked = RbacAccessEvaluator.UserBlock(user, DateTime.UtcNow)
            });
        }, A360Actions.View);

    /// <summary>What the user may do on every module right now (nothing while locked, inactive or outside their access window).</summary>
    private static Task<IResult> AccessAsync(
        string id, HttpContext context, RbacUserRepository users, RbacAccessService accessService, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await users.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } user
                ? Results.Ok(new { UserId = user.Id, user.UserName, Blocked = RbacAccessEvaluator.UserBlock(user, DateTime.UtcNow), Modules = await accessService.EffectiveAsync(user, caller.ClientId, cancellationToken) })
                : Results.NotFound(), A360Actions.View);

    private static Task<IResult> CreateAsync(
        SaveRbacUserRequest request, HttpContext context, RbacUserService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        Run(context, currentUser, access, cancellationToken, async caller =>
        {
            var user = await service.CreateAsync(request, caller.ClientId, caller.TenantId, RbacAuditContext.Of(caller, context), cancellationToken);
            await eventLogger.LogAsync(Entity, user.Id, $"{user.Number} {user.UserName}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/rbac-engine/users/{user.Id}", user);
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveRbacUserRequest request, HttpContext context, RbacUserService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        Run(context, currentUser, access, cancellationToken, async caller =>
        {
            var user = await service.UpdateAsync(id, request, caller.ClientId, RbacAuditContext.Of(caller, context), cancellationToken);
            await eventLogger.LogAsync(Entity, user.Id, $"{user.Number} {user.UserName}", EventAction.Updated, cancellationToken);
            return Results.Ok(user);
        }, A360Actions.Edit);

    private static Task<IResult> AssignRolesAsync(
        string id, AssignRbacRolesRequest request, HttpContext context, RbacUserService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        Run(context, currentUser, access, cancellationToken, async caller =>
        {
            var user = await service.AssignRolesAsync(id, request.RoleCodes, caller.ClientId, RbacAuditContext.Of(caller, context), cancellationToken);
            await eventLogger.LogAsync(Entity, user.Id, $"{user.Number} {user.UserName}", "Roles assigned", cancellationToken);
            return Results.Ok(user);
        }, A360Actions.Edit);

    private static Task<IResult> LockAsync(
        string id, RbacUserActionRequest? request, HttpContext context, RbacUserService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        Run(context, currentUser, access, cancellationToken, async caller =>
        {
            if (string.IsNullOrWhiteSpace(request?.Remarks) || request.Remarks.Trim().Length > 500)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Remarks"] = ["Say why the user is locked (at most 500 characters)"] });
            }

            var user = await service.LockAsync(id, request.Remarks.Trim(), caller.ClientId, RbacAuditContext.Of(caller, context), cancellationToken);
            await eventLogger.LogAsync(Entity, user.Id, $"{user.Number} {user.UserName}", "Locked", cancellationToken);
            return Results.Ok(user);
        }, A360Actions.Edit);

    private static Task<IResult> UnlockAsync(
        string id, RbacUserActionRequest? request, HttpContext context, RbacUserService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        Run(context, currentUser, access, cancellationToken, async caller =>
        {
            var user = await service.UnlockAsync(id, RbacText.Clean(request?.Remarks), caller.ClientId, RbacAuditContext.Of(caller, context), cancellationToken);
            await eventLogger.LogAsync(Entity, user.Id, $"{user.Number} {user.UserName}", "Unlocked", cancellationToken);
            return Results.Ok(user);
        }, A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, RbacUserService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        Run(context, currentUser, access, cancellationToken, async caller =>
        {
            await service.DeleteAsync(id, caller.ClientId, RbacAuditContext.Of(caller, context), cancellationToken);
            await eventLogger.LogAsync(Entity, id, id, EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);
}
