using A360.Security;

namespace A360.SharedPlatform.Api.Common;

/// <summary>The caller of a Shared Platform Services endpoint: who acts, their module permissions, and their client.</summary>
public sealed record PlatformCaller(PlatformActor Actor, CallerAccess? Access, string? ClientId, string? TenantId)
{
    /// <summary>The caller's roles allow <paramref name="action"/> on Shared Platform Services (administrators and services always).</summary>
    public bool Allows(string action) => Actor.FullAccess || Access?.Allows(PlatformAccess.PermissionModule, action) == true;
}

/// <summary>
/// Who may do what, for every engine of the service. Signing in is enough for one's own work (tasks, checklists);
/// designing (workflows, templates, items) and seeing everyone's records need the Shared Platform Services permissions
/// (view / create / edit / delete) from Administration › Role &amp; Access Control. Each endpoint checks this itself.
/// </summary>
public static class PlatformAccess
{
    public const string PermissionModule = "Shared Platform Services";

    public static async Task<PlatformCaller?> CallerAsync(
        HttpContext context, ICurrentUserAccessor currentUser, ICallerAccessProvider accessProvider, CancellationToken cancellationToken)
    {
        if (context.User.FindFirst(A360ClaimTypes.Service)?.Value is { Length: > 0 } service)
        {
            return new PlatformCaller(PlatformActor.System(ServiceTokenIssuer.ActorOf(service)), CallerAccess.System(service), null, null);
        }

        var user = currentUser.GetCurrentUser();
        if (user is null)
        {
            return null;
        }

        var keys = new[] { user.UserId, user.Id, user.UserName, context.User.FindFirst(A360ClaimTypes.Email)?.Value }
            .Where(key => !string.IsNullOrWhiteSpace(key)).Select(key => key!.Trim().ToLowerInvariant()).Distinct().ToList();
        var access = await accessProvider.GetAsync(cancellationToken);
        var roles = access?.Roles is { Count: > 0 } known ? known
            : context.User.FindFirst(A360ClaimTypes.Role)?.Value is { Length: > 0 } role ? [role] : [];
        return new PlatformCaller(new PlatformActor(user.UserName, keys, roles, access?.FullAccess == true, false), access, user.ClientId, user.TenantId);
    }

    /// <summary>Runs an endpoint body for a signed-in caller, turning engine refusals into their HTTP answers.</summary>
    public static async Task<IResult> RunAsync(
        HttpContext context, ICurrentUserAccessor currentUser, ICallerAccessProvider accessProvider, CancellationToken cancellationToken,
        Func<PlatformCaller, Task<IResult>> body, string? requiredAction = null)
    {
        if (await CallerAsync(context, currentUser, accessProvider, cancellationToken) is not { } caller)
        {
            return Results.Unauthorized();
        }

        if (requiredAction is not null && !caller.Allows(requiredAction))
        {
            return caller.Access is null
                ? Results.Json(new { message = "Your permissions could not be checked. Try again in a moment." }, statusCode: StatusCodes.Status503ServiceUnavailable)
                : Forbidden($"Your role doesn't allow you to {requiredAction} in {PermissionModule}. Ask an administrator for access.");
        }

        try
        {
            return await body(caller);
        }
        catch (PlatformException refusal)
        {
            return Results.Json(new { message = refusal.Message }, statusCode: refusal.StatusCode);
        }
    }

    public static IResult Forbidden(string message) => Results.Json(new { message }, statusCode: StatusCodes.Status403Forbidden);
}
