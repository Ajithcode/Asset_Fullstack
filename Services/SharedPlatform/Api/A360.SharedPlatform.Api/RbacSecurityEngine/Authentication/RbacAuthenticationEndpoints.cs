using A360.Domain.Entities;
using A360.Security;

namespace A360.SharedPlatform.Api.RbacSecurityEngine.Authentication;

/// <summary>
/// Authentication tab and the sign-in service's calls: password policy, MFA and SSO settings (view / edit); whether a user
/// may sign in now and the outcome of sign-ins (services, or people with create); checking a password against the policy.
/// </summary>
public static class RbacAuthenticationEndpoints
{
    public static void MapRbacAuthenticationEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/rbac-engine/authentication").WithTags("RBAC & Security Engine · Authentication");
        group.MapGet("/settings", SettingsAsync).WithName("GetRbacAuthenticationSettings");
        group.MapPut("/settings", SaveSettingsAsync).WithName("SaveRbacAuthenticationSettings");
        group.MapGet("/options", () => Results.Ok(new
        {
            MfaEnforcement = RbacMfaEnforcement.All, MfaMethods = RbacMfaMethods.All, SsoProviders = RbacSsoProviders.All, SignInEvents = RbacSignInEvents.All
        })).WithName("GetRbacAuthenticationOptions");
        group.MapGet("/summary", SummaryAsync).WithName("GetRbacAuthenticationSummary");
        group.MapPost("/sign-in-check", CheckAsync).WithName("CheckRbacSignIn");
        group.MapPost("/session-check", SessionAsync).WithName("CheckRbacSession");
        group.MapPost("/events", RecordAsync).WithName("RecordRbacSignInEvent");
        group.MapPost("/password/validate", ValidatePasswordAsync).WithName("ValidateRbacPassword");
    }

    private static object View(RbacSecuritySettings s) => new { s.Password, s.Mfa, s.Sso, s.Session, s.Lockout, s.UpdatedAt, s.UpdatedBy };

    private static Task<IResult> SettingsAsync(
        HttpContext context, RbacSecurityService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(View(await service.GetAsync(caller.ClientId, cancellationToken))), A360Actions.View);

    private static Task<IResult> SaveSettingsAsync(
        SaveRbacAuthenticationSettingsRequest request, HttpContext context, RbacSecurityService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        RbacEndpoint.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(View(await service.SaveAuthenticationAsync(request, caller.ClientId, RbacAuditContext.Of(caller, context), cancellationToken))), A360Actions.Edit);

    /// <summary>MFA coverage, SSO, locked-out users and sign-ins over the last <c>hours</c> (default 24).</summary>
    private static Task<IResult> SummaryAsync(
        int? hours, HttpContext context, RbacSecurityService service, RbacUserRepository users, RbacAuditRepository audit, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var settings = await service.GetAsync(caller.ClientId, cancellationToken);
            var stats = await users.StatsAsync(caller.ClientId, cancellationToken);
            var since = DateTime.UtcNow.AddHours(-Math.Clamp(hours ?? 24, 1, 24 * 90));
            var signIns = await audit.CountByAsync(caller.ClientId, since, "action", cancellationToken);
            return Results.Ok(new
            {
                Users = stats.Total, MfaRequiredUsers = settings.Mfa.Enforcement == RbacMfaEnforcement.Everyone ? stats.Total : stats.MfaRequired,
                settings.Mfa.Enforcement, SsoEnabled = settings.Sso.Enabled, SsoProvider = settings.Sso.Provider, LockedUsers = stats.Locked, Since = since,
                SuccessfulSignIns = signIns.GetValueOrDefault("Login"), FailedSignIns = signIns.GetValueOrDefault("LoginFailed") + signIns.GetValueOrDefault("MfaFailed"),
                LockOuts = signIns.GetValueOrDefault("LockedOut")
            });
        }, A360Actions.View);

    private static Task<IResult> CheckAsync(
        RbacSignInCheckRequest request, HttpContext context, RbacAuthenticationService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            string.IsNullOrWhiteSpace(request.User)
                ? Results.ValidationProblem(new Dictionary<string, string[]> { ["User"] = ["Name the user (id, user name, email or number)"] })
                : RbacText.Clean(request.DeviceId) is { } device && RbacDevices.Known(device) is null
                ? Results.ValidationProblem(new Dictionary<string, string[]> { ["DeviceId"] = ["At most 100 letters, digits, '-', '_', '.' or ':'"] })
                : Results.Ok(await service.CheckAsync(request, caller.ClientId, cancellationToken)), A360Actions.View);

    /// <summary>Whether a session still counts, for the sign-in service to ask now and then.</summary>
    private static Task<IResult> SessionAsync(
        RbacSessionCheckRequest request, HttpContext context, RbacAuthenticationService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            string.IsNullOrWhiteSpace(request.User) || request.SignedInAt is null
                ? Results.ValidationProblem(new Dictionary<string, string[]> { ["User"] = ["Name the user and when the session began (signedInAt)"] })
                : Results.Ok(await service.CheckSessionAsync(request, caller.ClientId, cancellationToken)), A360Actions.View);

    private static Task<IResult> RecordAsync(
        RbacSignInEventRequest request, HttpContext context, RbacAuthenticationService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var errors = new RbacErrors();
            if (string.IsNullOrWhiteSpace(request.User) || request.User.Trim().Length > 200) errors.Add("User", "Name the user (at most 200 characters)");
            if (RbacText.Pick(request.Event, RbacSignInEvents.All, "").Length == 0) errors.Add("Event", $"One of {RbacText.Join(RbacSignInEvents.All)}");
            if (request.Reason?.Length > 500) errors.Add("Reason", "At most 500 characters");
            if (request.Method?.Length > 50) errors.Add("Method", "At most 50 characters");
            if (request.IpAddress is { Length: > 0 } ip && !System.Net.IPAddress.TryParse(ip.Trim(), out _)) errors.Add("IpAddress", "An IPv4 or IPv6 address");
            if (RbacText.Clean(request.DeviceId) is { } device && RbacDevices.Known(device) is null) errors.Add("DeviceId", "At most 100 letters, digits, '-', '_', '.' or ':'");
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            return Results.Ok(await service.RecordAsync(request, caller.ClientId, RbacAuditContext.Of(caller, context), cancellationToken));
        }, A360Actions.Create);

    private static Task<IResult> ValidatePasswordAsync(
        RbacPasswordCheckRequest request, HttpContext context, RbacAuthenticationService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await service.CheckPasswordAsync(request, caller.ClientId, cancellationToken)));
}
