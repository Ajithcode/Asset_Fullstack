using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.RbacSecurityEngine.Users;

public sealed record AssignRbacRolesRequest(List<string>? RoleCodes);

public sealed record RbacUserActionRequest(string? Remarks);

public sealed record SetRbacUserMfaRequest(bool Required);

public sealed record ImportRbacUsersRequest(List<RbacImportRow>? Rows, bool? SendInvitation);

/// <param name="Action">Activate, Deactivate, Lock, Unlock or Delete.</param>
public sealed record RbacBulkUserRequest(List<string>? UserIds, string? Action, string? Remarks);

public static class RbacBulkUserActions
{
    public const string Activate = "Activate";
    public const string Deactivate = "Deactivate";
    public const string Lock = "Lock";
    public const string Unlock = "Unlock";
    public const string Delete = "Delete";

    public static readonly string[] All = [Activate, Deactivate, Lock, Unlock, Delete];
}

/// <summary>A user as the Users table shows them.</summary>
public sealed record RbacUserRow(
    string Id, string Number, string UserName, string FullName, string Email, string? Department, string? Designation, string? Phone, string? TimeZone,
    IReadOnlyList<string> RoleCodes, IReadOnlyList<string> RoleNames, string? Status, bool MfaRequired, string? Invitation, DateTime? LastLoginAt, DateTime? CreatedAt,
    string? Blocked)
{
    public static RbacUserRow From(RbacUser u, IReadOnlyDictionary<string, RbacRole> roles, DateTime now) => new(
        u.Id, u.Number, u.UserName, u.FullName, u.Email, u.Department, u.JobTitle, u.Phone, u.TimeZone, u.RoleCodes,
        u.RoleCodes.Select(c => roles.GetValueOrDefault(c.ToUpperInvariant())?.Name ?? c).ToList(), u.Status, u.MfaRequired,
        u.Invitation is null ? null : RbacInvitationService.StatusOf(u.Invitation, now), u.LastLoginAt, u.CreatedAt, RbacAccessEvaluator.UserBlock(u, now));
}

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
        group.MapGet("/options", OptionsAsync).WithName("GetRbacUserOptions");
        group.MapGet("/export", ExportAsync).WithName("ExportRbacUsers");
        group.MapPost("/bulk", BulkAsync).WithName("BulkRbacUsers");
        group.MapPost("/import", ImportAsync).WithName("ImportRbacUsers");
        group.MapGet("/{id}/activity", ActivityAsync).WithName("GetRbacUserActivity");
        group.MapPut("/{id}/mfa", SetMfaAsync).WithName("SetRbacUserMfa");
        group.MapPost("/{id}/password-reset", ResetPasswordAsync).WithName("SendRbacUserPasswordReset");
        group.MapPost("/{id}/sessions/end", EndSessionsAsync).WithName("EndRbacUserSessions");
        group.MapPost("/{id}/devices/{deviceId}/approve", (string id, string deviceId, HttpContext c, RbacUserService s, ICurrentUserAccessor u, ICallerAccessProvider p, CancellationToken ct) =>
            DeviceAsync(id, deviceId, true, c, s, u, p, ct)).WithName("ApproveRbacUserDevice");
        group.MapDelete("/{id}/devices/{deviceId}", (string id, string deviceId, HttpContext c, RbacUserService s, ICurrentUserAccessor u, ICallerAccessProvider p, CancellationToken ct) =>
            DeviceAsync(id, deviceId, false, c, s, u, p, ct)).WithName("RemoveRbacUserDevice");
        group.MapGet("/{id}", GetAsync).WithName("GetRbacUser");
        group.MapPost("/{id}/invitation", InviteAsync).WithName("SendRbacUserInvitation");
        group.MapDelete("/{id}/invitation", RevokeInvitationAsync).WithName("RevokeRbacUserInvitation");
        group.MapGet("/{id}/fields/{module}", FieldsAsync).WithName("GetRbacUserFieldAccess");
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

    /// <summary>The Users table: filters, search, sort and a page (page 1, 25 rows unless asked).</summary>
    private static Task<IResult> SearchAsync(
        string? status, string? role, string? department, string? siteId, string? search, bool? mfa, string? invitation, string? sort, bool? descending, int? page,
        int? pageSize, HttpContext context, RbacUserRepository users, RbacRoleRepository roles, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (number, size, skip) = RbacPage<RbacUserRow>.Of(page, pageSize);
            var (items, total) = await users.PageAsync(new RbacUserQuery(caller.ClientId, status, role, department, siteId, search, size, skip, sort, descending ?? false,
                MfaRequired: mfa, Invitation: invitation), cancellationToken);
            var names = await roles.GetByCodesAsync(items.SelectMany(u => u.RoleCodes), caller.ClientId, cancellationToken);
            var now = DateTime.UtcNow;
            return Results.Ok(new RbacPage<RbacUserRow>(items.Select(u => RbacUserRow.From(u, names, now)).ToList(), total, number, size));
        }, A360Actions.View);

    /// <summary>The tiles: total, active, inactive, locked, new in the last 30 days, MFA required; and pending invitations.</summary>
    private static Task<IResult> SummaryAsync(
        HttpContext context, RbacUserRepository users, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await users.StatsAsync(caller.ClientId, cancellationToken)), A360Actions.View);

    /// <summary>The lists of the Add User form and the filters: statuses, departments, roles, time zones, bulk actions.</summary>
    private static Task<IResult> OptionsAsync(
        HttpContext context, RbacUserRepository users, RbacRoleRepository roles, RbacSecuritySettingsRepository securitySettings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(new
        {
            Statuses = RbacUserStatus.All, EditableStatuses = RbacUserStatus.Editable, InvitationStatuses = RbacInvitationStatus.All,
            Departments = await users.DepartmentsAsync(caller.ClientId, cancellationToken),
            Roles = (await roles.SearchAsync(caller.ClientId, RbacRoleStatus.Active, null, null, cancellationToken)).Select(r => new { r.Code, r.Name, r.ConflictingRoleCodes }),
            TimeZones = RbacTimeZones.List(), DefaultTimeZone = (await securitySettings.GetAsync(caller.ClientId, cancellationToken)).DefaultTimeZone,
            BulkActions = RbacBulkUserActions.All, SortFields = RbacUserRepository.SortFields, ExportFormats = RbacExport.Formats
        }), A360Actions.View);

    /// <summary>The users matching the filters, or those chosen (ids=a,b,c), as CSV or Excel.</summary>
    private static Task<IResult> ExportAsync(
        string? ids, string? status, string? role, string? department, string? search, string? format, HttpContext context, RbacUserRepository users,
        RbacRoleRepository roles, RbacEngineSettings settings, RbacAuditTrail audit, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var chosen = RbacText.List(ids?.Split(','));
            var list = await users.SearchAsync(new RbacUserQuery(caller.ClientId, status, role, department, null, search, Math.Min(settings.MaxExportRows, 5000),
                Ids: chosen.Count > 0 ? chosen : null), cancellationToken);
            var names = await roles.GetByCodesAsync(list.SelectMany(u => u.RoleCodes), caller.ClientId, cancellationToken);
            var now = DateTime.UtcNow;
            await audit.RecordAsync(RbacAuditContext.Of(caller, context), caller.ClientId, new RbacAuditRecord(RbacAuditCategories.User, "Exported", Entity, null, "Users",
                $"Exported {list.Count} user(s) ({(string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase) ? "Excel" : "CSV")})"), cancellationToken);
            return RbacExport.File(format, "rbac-users",
                ["Number", "User Name", "Full Name", "Email", "Department", "Designation", "Mobile", "Role(s)", "Status", "MFA", "Invitation", "Time Zone", "Last Login (UTC)", "Created (UTC)"],
                list.Select(u => RbacUserRow.From(u, names, now)).Select(u => new[]
                {
                    u.Number, u.UserName, u.FullName, u.Email, u.Department, u.Designation, u.Phone, string.Join(", ", u.RoleNames), u.Status, u.MfaRequired ? "Required" : "No",
                    u.Invitation, u.TimeZone, RbacChanges.Text(u.LastLoginAt), RbacChanges.Text(u.CreatedAt)
                }));
        }, A360Actions.View);

    /// <summary>Activate / Deactivate / Lock / Unlock / Delete for the users chosen; answers for each (the others go ahead when one is refused).</summary>
    private static Task<IResult> BulkAsync(
        RbacBulkUserRequest request, HttpContext context, RbacUserService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var action = RbacText.Pick(request.Action, RbacBulkUserActions.All, "");
            var ids = RbacText.List(request.UserIds);
            var remarks = RbacText.Clean(request.Remarks);
            var errors = new RbacErrors();
            if (action.Length == 0) errors.Add("Action", $"One of {RbacText.Join(RbacBulkUserActions.All)}");
            if (ids.Count is 0 or > 500) errors.Add("UserIds", "Choose 1 to 500 users");
            if (action == RbacBulkUserActions.Lock && (remarks is null || remarks.Length > 500)) errors.Add("Remarks", "Say why the users are locked (at most 500 characters)");
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            if (action == RbacBulkUserActions.Delete ? !caller.Allows(A360Actions.Delete) : !caller.Allows(A360Actions.Edit))
            {
                return PlatformAccess.Forbidden($"Your role doesn't allow you to {action.ToLowerInvariant()} users in {PlatformAccess.PermissionModule}.");
            }

            var audit = RbacAuditContext.Of(caller, context);
            var results = new List<RbacBulkResult>();
            foreach (var id in ids)
            {
                results.Add(await RbacBulkResult.TryAsync(id, () => action switch
                {
                    RbacBulkUserActions.Activate => service.SetActiveAsync(id, true, remarks, caller.ClientId, audit, cancellationToken),
                    RbacBulkUserActions.Deactivate => service.SetActiveAsync(id, false, remarks, caller.ClientId, audit, cancellationToken),
                    RbacBulkUserActions.Lock => service.LockAsync(id, remarks!, caller.ClientId, audit, cancellationToken),
                    RbacBulkUserActions.Unlock => service.UnlockAsync(id, remarks, caller.ClientId, audit, cancellationToken),
                    _ => DeleteOneAsync(service, id, caller.ClientId, audit, cancellationToken)
                }));
            }

            foreach (var done in results.Where(r => r.Ok))
            {
                await eventLogger.LogAsync(Entity, done.Id, done.UserName ?? done.Id, action, cancellationToken);
            }

            return Results.Ok(new { Action = action, Succeeded = results.Count(r => r.Ok), Failed = results.Count(r => !r.Ok), Results = results });
        });

    /// <summary>Import Users: the lines of the file; answers for each. With invitations, each user added gets one.</summary>
    private static Task<IResult> ImportAsync(
        ImportRbacUsersRequest request, HttpContext context, RbacUserService service, RbacInvitationService invitations, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var rows = request.Rows ?? [];
            if (rows.Count is 0 or > 500)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Rows"] = ["A file has 1 to 500 users"] });
            }

            var audit = RbacAuditContext.Of(caller, context);
            var results = await service.ImportAsync(rows, caller.ClientId, caller.TenantId, audit, cancellationToken);
            foreach (var added in results.Where(r => r.Ok))
            {
                if (request.SendInvitation == true) await invitations.SendAsync(added.User!, audit, cancellationToken);
                await eventLogger.LogAsync(Entity, added.User!.Id, $"{added.User.Number} {added.User.UserName}", EventAction.Created, cancellationToken);
            }

            return Results.Ok(new { Added = results.Count(r => r.Ok), Refused = results.Count(r => !r.Ok), Results = results.Select(r => new { r.Row, r.UserName, r.Ok, r.Message }) });
        }, A360Actions.Create);

    /// <summary>The latest audit entries by the user or about them, and how many failed or were refused in the last 30 days.</summary>
    private static Task<IResult> ActivityAsync(
        string id, int? limit, HttpContext context, RbacUserRepository users, RbacAuditRepository audit, RbacModuleRepository modules, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await users.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } user) return Results.NotFound();
            var query = new RbacAuditQuery(caller.ClientId, Limit: Math.Clamp(limit ?? 6, 1, 100)) { Person = (user.UserName, user.Id) };
            var names = await RbacAuditEndpoints.ModuleNamesAsync(modules, caller.ClientId, cancellationToken);
            var recent = query with { From = DateTime.UtcNow.AddDays(-30) };
            return Results.Ok(new
            {
                Items = (await audit.SearchAsync(query, cancellationToken)).Select(e => RbacAuditEndpoints.Row(e, names)),
                FailedOrDenied30Days = await audit.CountAsync(recent, cancellationToken) - await audit.CountAsync(recent with { Outcome = RbacAuditOutcomes.Success }, cancellationToken)
            });
        }, A360Actions.View);

    private static Task<IResult> SetMfaAsync(
        string id, SetRbacUserMfaRequest request, HttpContext context, RbacUserService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        Run(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await service.SetMfaAsync(id, request.Required, caller.ClientId, RbacAuditContext.Of(caller, context), cancellationToken)), A360Actions.Edit);

    private static Task<IResult> ResetPasswordAsync(
        string id, HttpContext context, RbacUserService service, RbacPasswordResetService resets, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        Run(context, currentUser, access, cancellationToken, async caller =>
        {
            var user = await resets.SendAsync(await service.GetAsync(id, caller.ClientId, cancellationToken), RbacAuditContext.Of(caller, context), cancellationToken);
            return Results.Ok(new { user.Id, user.Email, user.PasswordReset!.ExpiresAt });
        }, A360Actions.Edit);

    private static Task<IResult> EndSessionsAsync(
        string id, HttpContext context, RbacUserService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        Run(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(new { (await service.EndSessionsAsync(id, caller.ClientId, RbacAuditContext.Of(caller, context), cancellationToken)).SessionsEndedAt }), A360Actions.Edit);

    private static Task<IResult> DeviceAsync(
        string id, string deviceId, bool approve, HttpContext context, RbacUserService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        Run(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await service.SetDeviceAsync(id, deviceId, approve, caller.ClientId, RbacAuditContext.Of(caller, context), cancellationToken)).Devices), A360Actions.Edit);

    private static async Task<RbacUser> DeleteOneAsync(RbacUserService service, string id, string? clientId, RbacAuditContext audit, CancellationToken cancellationToken)
    {
        var user = await service.GetAsync(id, clientId, cancellationToken);
        await service.DeleteAsync(id, clientId, audit, cancellationToken);
        return user;
    }

    /// <summary>Sends the invitation email (again: a new link; the old one stops working).</summary>
    private static Task<IResult> InviteAsync(
        string id, HttpContext context, RbacUserService service, RbacInvitationService invitations, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        Run(context, currentUser, access, cancellationToken, async caller =>
        {
            var user = await invitations.SendAsync(await service.GetAsync(id, caller.ClientId, cancellationToken), RbacAuditContext.Of(caller, context), cancellationToken);
            return Results.Ok(new { user.Id, user.Email, Invitation = RbacInvitationService.StatusOf(user.Invitation!, DateTime.UtcNow), user.Invitation!.ExpiresAt, user.Invitation.TimesSent });
        }, A360Actions.Edit);

    private static Task<IResult> RevokeInvitationAsync(
        string id, HttpContext context, RbacUserService service, RbacInvitationService invitations, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        Run(context, currentUser, access, cancellationToken, async caller =>
        {
            await invitations.RevokeAsync(await service.GetAsync(id, caller.ClientId, cancellationToken), RbacAuditContext.Of(caller, context), cancellationToken);
            return Results.NoContent();
        }, A360Actions.Edit);

    /// <summary>How each field of a module shows for the user (Hidden, ReadOnly, Editable).</summary>
    private static Task<IResult> FieldsAsync(
        string id, string module, string? ipAddress, HttpContext context, RbacUserRepository users, RbacModuleRepository modules, RbacAccessService accessService,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await users.FindAsync(id, caller.ClientId, cancellationToken) is not { } user) return Results.NotFound();
            if (await modules.GetByKeyAsync(module, caller.ClientId, cancellationToken) is not { } found) return Results.NotFound();
            return Results.Ok(new { UserId = user.Id, user.UserName, Module = found.Key, Fields = await accessService.FieldsAsync(user, found, caller.ClientId, ipAddress, cancellationToken) });
        }, A360Actions.View);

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
                Roles = user.RoleCodes.Select(c => held.GetValueOrDefault(c.ToUpperInvariant())).OfType<RbacRole>().Select(r => new
                {
                    r.Id, r.Code, r.Name, r.Status, r.FullAccess, AccessScope = RbacRoleEndpoints.AccessScope(r)
                }),
                Invitation = user.Invitation is null ? null : RbacInvitationService.StatusOf(user.Invitation, DateTime.UtcNow),
                Devices = user.Devices.OrderByDescending(d => d.LastSeenAt).Select(d => new
                {
                    d.Id, d.UserAgent, d.IpAddresses, d.FirstSeenAt, d.LastSeenAt, d.Approved, d.ApprovedBy, CanApprove = RbacDevices.CanApprove(d)
                }),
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
        SaveRbacUserRequest request, HttpContext context, RbacUserService service, RbacInvitationService invitations, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        Run(context, currentUser, access, cancellationToken, async caller =>
        {
            var user = await service.CreateAsync(request, caller.ClientId, caller.TenantId, RbacAuditContext.Of(caller, context), cancellationToken);
            if (request.SendInvitation == true)
            {
                user = await invitations.SendAsync(user, RbacAuditContext.Of(caller, context), cancellationToken);
            }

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
