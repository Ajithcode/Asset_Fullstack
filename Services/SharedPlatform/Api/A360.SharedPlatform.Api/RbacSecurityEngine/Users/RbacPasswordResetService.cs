using A360.SharedPlatform.Api.NotificationEngine.EmailSms;

namespace A360.SharedPlatform.Api.RbacSecurityEngine.Users;

/// <summary>What the reset page shows (nothing secret).</summary>
public sealed record RbacPasswordResetView(bool Valid, string Status, string? UserName, DateTime? ExpiresAt, string? ClientId);

/// <summary>
/// Password reset links: a random token goes into the emailed link, only its hash is kept, it works once and for a short
/// time; a new link replaces the old one. The engine keeps no passwords: once the link is used the sign-in service lets
/// the user choose a new one and reports it (PasswordChanged).
/// </summary>
public sealed class RbacPasswordResetService(
    RbacUserRepository users,
    RbacSecuritySettingsRepository securitySettings,
    NotificationSender sender,
    RbacAuditTrail audit,
    RbacEngineSettings settings,
    TimeProvider? clock = null)
{
    private const string Entity = "RbacUser";

    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    public async Task<RbacUser> SendAsync(RbacUser user, RbacAuditContext context, CancellationToken cancellationToken)
    {
        var now = Now();
        if (RbacAccessEvaluator.UserBlock(user, now) is { } blocked) throw PlatformException.Conflict($"{blocked} Change that first.");
        if (user.Invitation is { Status: not RbacInvitationStatus.Accepted } && user.LastLoginAt is null)
            throw PlatformException.Conflict($"{user.UserName} hasn't set up their sign-in yet. Send the invitation again instead.");
        var sso = (await securitySettings.GetAsync(user.ClientId, cancellationToken)).Sso;
        if (sso is { Enabled: true, AllowPasswordSignIn: false }) throw PlatformException.Conflict("Passwords aren't used: everybody signs in through single sign-on.");

        var token = RbacLinks.NewToken();
        user.PasswordReset = new RbacPasswordReset
        {
            TokenHash = RbacLinks.HashOf(token), SentAt = now, SentBy = context.Actor, ExpiresAt = now.AddMinutes(Math.Clamp(settings.PasswordResetMinutes, 5, 1440))
        };
        user.UpdatedAt = now;
        user.UpdatedBy = context.Actor;
        await users.UpdateAsync(user.Id, user, cancellationToken);

        var link = RbacLinks.Url(settings, settings.PasswordResetLink, token);
        await sender.SendAsync(new NotificationSendRequest(
            $"rbac-password-reset:{user.Id}:{now.Ticks}", "RBAC & Security Engine", [A360.SharedPlatform.Domain.NotificationEngine.Templates.NotificationChannelNames.Email], null,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["title"] = "Reset your Asset360 password",
                ["message"] = $"Hello {user.FullName}, an administrator sent you this link to choose a new password for {user.UserName}. "
                    + $"It works once, until {user.PasswordReset.ExpiresAt:dd MMM yyyy HH:mm} UTC. If you didn't expect it, tell your administrator.",
                ["severity"] = "Info", ["sourceModule"] = "Shared Platform Services", ["reference"] = user.Number, ["link"] = link
            },
            [], [], [user.Email], "rbac-engine.password-reset", "Shared Platform Services", "Info", user.Number, null, link, null, user.ClientId, user.TenantId), cancellationToken);
        await audit.RecordAsync(context, user.ClientId, new RbacAuditRecord(RbacAuditCategories.User, "PasswordResetSent", Entity, user.Id, user.UserName,
            $"Password reset link sent to {user.Email}, valid until {user.PasswordReset.ExpiresAt:dd MMM yyyy HH:mm} UTC"), cancellationToken);
        return user;
    }

    public async Task<RbacPasswordResetView> VerifyAsync(string? token, CancellationToken cancellationToken)
    {
        if (await FindAsync(token, cancellationToken) is not { PasswordReset: { } reset } user) return new RbacPasswordResetView(false, "Invalid", null, null, null);
        var status = Status(user, reset);
        return new RbacPasswordResetView(status == "Pending", status, user.UserName, reset.ExpiresAt, user.ClientId);
    }

    /// <summary>Uses the link up; the sign-in service then lets the user choose a new password.</summary>
    public async Task<RbacPasswordResetView> UseAsync(string? token, string? ipAddress, CancellationToken cancellationToken)
    {
        if (await FindAsync(token, cancellationToken) is not { PasswordReset: { } reset } user) throw PlatformException.NotFound("This reset link isn't valid.");
        var status = Status(user, reset);
        if (status != "Pending")
        {
            throw PlatformException.Conflict(status switch
            {
                "Used" => "This reset link has already been used.",
                "Expired" => "This reset link has expired. Ask your administrator for a new one.",
                _ => "This account can't sign in now. Ask your administrator."
            });
        }

        reset.UsedAt = Now();
        user.UpdatedAt = reset.UsedAt;
        user.UpdatedBy = user.UserName;
        await users.UpdateAsync(user.Id, user, cancellationToken);
        await audit.RecordAsync(new RbacAuditContext(user.UserName, false, ipAddress, null), user.ClientId, new RbacAuditRecord(
            RbacAuditCategories.Authentication, "PasswordResetUsed", Entity, user.Id, user.UserName), cancellationToken);
        return new RbacPasswordResetView(false, "Used", user.UserName, reset.ExpiresAt, user.ClientId);
    }

    private string Status(RbacUser user, RbacPasswordReset reset) =>
        reset.UsedAt is not null ? "Used" : reset.ExpiresAt <= Now() ? "Expired" : RbacAccessEvaluator.UserBlock(user, Now()) is not null ? "Blocked" : "Pending";

    private async Task<RbacUser?> FindAsync(string? token, CancellationToken cancellationToken) =>
        string.IsNullOrWhiteSpace(token) || token.Length > 200 ? null : await users.ByPasswordResetAsync(RbacLinks.HashOf(token.Trim()), cancellationToken);
}

/// <summary>The reset page's calls, made without a sign-in: the single-use token is the only key.</summary>
public static class RbacPasswordResetEndpoints
{
    public static void MapRbacPasswordResetEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/rbac-engine/password-resets").WithTags("RBAC & Security Engine · Users");
        group.MapPost("/verify", async (RbacInvitationTokenRequest request, RbacPasswordResetService service, CancellationToken cancellationToken) =>
            Results.Ok(await service.VerifyAsync(request.Token, cancellationToken))).AllowAnonymous().WithName("VerifyRbacPasswordReset");
        group.MapPost("/use", async (RbacInvitationTokenRequest request, HttpContext context, RbacPasswordResetService service, CancellationToken cancellationToken) =>
        {
            try
            {
                return Results.Ok(await service.UseAsync(request.Token, context.Connection.RemoteIpAddress?.ToString(), cancellationToken));
            }
            catch (PlatformException refusal)
            {
                return Results.Json(new { message = refusal.Message }, statusCode: refusal.StatusCode);
            }
        }).AllowAnonymous().WithName("UseRbacPasswordReset");
    }
}
