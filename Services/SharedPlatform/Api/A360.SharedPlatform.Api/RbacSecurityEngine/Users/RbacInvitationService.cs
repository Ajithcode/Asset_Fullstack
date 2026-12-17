using System.Security.Cryptography;
using System.Text;
using A360.SharedPlatform.Api.NotificationEngine.EmailSms;

namespace A360.SharedPlatform.Api.RbacSecurityEngine.Users;

public sealed record RbacInvitationTokenRequest(string? Token);

/// <summary>What the invitation page shows (nothing secret).</summary>
public sealed record RbacInvitationView(bool Valid, string Status, string? UserName, string? FullName, string? Email, DateTime? ExpiresAt, string? ClientId);

/// <summary>
/// Invitation emails: a random token (32 bytes) goes into the link; only its SHA-256 hash is stored. The link works for
/// the hours the client set, once. Sending again makes a new token (the old link stops working). The email goes through
/// the Notification Engine (queued, retried, logged under Email / SMS).
/// </summary>
public sealed class RbacInvitationService(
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
        if (user.Invitation?.Status == RbacInvitationStatus.Accepted)
        {
            throw PlatformException.Conflict($"{user.UserName} has already accepted their invitation.");
        }

        var now = Now();
        var policy = (await securitySettings.GetAsync(user.ClientId, cancellationToken)).Invitations;
        var token = WebEncoders(RandomNumberGenerator.GetBytes(32));
        var times = (user.Invitation?.TimesSent ?? 0) + 1;
        user.Invitation = new RbacInvitation
        {
            TokenHash = HashOf(token), Status = RbacInvitationStatus.Pending, SentAt = now, SentBy = context.Actor, ExpiresAt = now.AddHours(policy.ExpiryHours),
            TimesSent = times
        };
        user.UpdatedAt = now;
        user.UpdatedBy = context.Actor;
        await users.UpdateAsync(user.Id, user, cancellationToken);

        var link = Link(token);
        await sender.SendAsync(new NotificationSendRequest(
            $"rbac-invite:{user.Id}:{times}", "RBAC & Security Engine", [A360.SharedPlatform.Domain.NotificationEngine.Templates.NotificationChannelNames.Email], null,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["title"] = "You're invited to Asset360",
                ["message"] = $"Hello {user.FullName}, {context.Actor} has invited you to Asset360 as {user.UserName}. Open the link to set up your sign-in. "
                    + $"It works until {user.Invitation.ExpiresAt:dd MMM yyyy HH:mm} UTC.",
                ["severity"] = "Info", ["sourceModule"] = "Shared Platform Services", ["reference"] = user.Number, ["link"] = link
            },
            [], [], [user.Email], "rbac-engine.user-invited", "Shared Platform Services", "Info", user.Number, null, link, null, user.ClientId, user.TenantId), cancellationToken);

        await audit.RecordAsync(context, user.ClientId, new RbacAuditRecord(RbacAuditCategories.User, times == 1 ? "Invited" : "InvitationResent", Entity, user.Id, user.UserName,
            $"Invitation sent to {user.Email}, valid until {user.Invitation.ExpiresAt:dd MMM yyyy HH:mm} UTC"), cancellationToken);
        return user;
    }

    public async Task<RbacUser> RevokeAsync(RbacUser user, RbacAuditContext context, CancellationToken cancellationToken)
    {
        if (user.Invitation is not { Status: RbacInvitationStatus.Pending })
        {
            throw PlatformException.Conflict($"{user.UserName} has no pending invitation.");
        }

        user.Invitation.Status = RbacInvitationStatus.Revoked;
        user.UpdatedAt = Now();
        user.UpdatedBy = context.Actor;
        await users.UpdateAsync(user.Id, user, cancellationToken);
        await audit.RecordAsync(context, user.ClientId, new RbacAuditRecord(RbacAuditCategories.User, "InvitationRevoked", Entity, user.Id, user.UserName), cancellationToken);
        return user;
    }

    /// <summary>Who the link is for, and whether it still works.</summary>
    public async Task<RbacInvitationView> VerifyAsync(string? token, CancellationToken cancellationToken)
    {
        var user = string.IsNullOrWhiteSpace(token) || token.Length > 200 ? null : await users.ByInvitationAsync(HashOf(token.Trim()), cancellationToken);
        if (user?.Invitation is not { } invitation)
        {
            return new RbacInvitationView(false, "Invalid", null, null, null, null, null);
        }

        var status = StatusOf(invitation, Now());
        return new RbacInvitationView(status == RbacInvitationStatus.Pending, status, user.UserName, user.FullName, user.Email, invitation.ExpiresAt, user.ClientId);
    }

    /// <summary>Marks the invitation accepted (once, before it expires). The sign-in service then lets the user set their password.</summary>
    public async Task<RbacInvitationView> AcceptAsync(string? token, string? ipAddress, CancellationToken cancellationToken)
    {
        var user = string.IsNullOrWhiteSpace(token) || token.Length > 200 ? null : await users.ByInvitationAsync(HashOf(token.Trim()), cancellationToken);
        if (user?.Invitation is not { } invitation)
        {
            throw PlatformException.NotFound("This invitation link isn't valid.");
        }

        var now = Now();
        var status = StatusOf(invitation, now);
        if (status != RbacInvitationStatus.Pending)
        {
            throw PlatformException.Conflict(status switch
            {
                RbacInvitationStatus.Accepted => "This invitation has already been used.",
                RbacInvitationStatus.Expired => "This invitation has expired. Ask your administrator to send it again.",
                _ => "This invitation was withdrawn."
            });
        }

        invitation.Status = RbacInvitationStatus.Accepted;
        invitation.AcceptedAt = now;
        user.UpdatedAt = now;
        user.UpdatedBy = user.UserName;
        await users.UpdateAsync(user.Id, user, cancellationToken);
        await audit.RecordAsync(new RbacAuditContext(user.UserName, false, ipAddress, null), user.ClientId, new RbacAuditRecord(
            RbacAuditCategories.User, "InvitationAccepted", Entity, user.Id, user.UserName), cancellationToken);
        return new RbacInvitationView(false, RbacInvitationStatus.Accepted, user.UserName, user.FullName, user.Email, invitation.ExpiresAt, user.ClientId);
    }

    public static string StatusOf(RbacInvitation invitation, DateTime now) =>
        invitation.Status == RbacInvitationStatus.Pending && invitation.ExpiresAt <= now ? RbacInvitationStatus.Expired : invitation.Status;

    public static string HashOf(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private string Link(string token) =>
        settings.AppBaseUrl.TrimEnd('/') + "/" + settings.InvitationLink.TrimStart('/').Replace("{token}", Uri.EscapeDataString(token));

    private static string WebEncoders(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>
/// The invitation page's calls, made before the person has a sign-in: who the link is for, and accepting it. The token is
/// the only key; it is single use and expires. Open at the gateway (no bearer token).
/// </summary>
public static class RbacInvitationEndpoints
{
    public static void MapRbacInvitationEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/rbac-engine/invitations").WithTags("RBAC & Security Engine · Users");
        group.MapPost("/verify", async (RbacInvitationTokenRequest request, RbacInvitationService service, CancellationToken cancellationToken) =>
            Results.Ok(await service.VerifyAsync(request.Token, cancellationToken))).AllowAnonymous().WithName("VerifyRbacInvitation");
        group.MapPost("/accept", async (RbacInvitationTokenRequest request, HttpContext context, RbacInvitationService service, CancellationToken cancellationToken) =>
        {
            try
            {
                return Results.Ok(await service.AcceptAsync(request.Token, context.Connection.RemoteIpAddress?.ToString(), cancellationToken));
            }
            catch (PlatformException refusal)
            {
                return Results.Json(new { message = refusal.Message }, statusCode: refusal.StatusCode);
            }
        }).AllowAnonymous().WithName("AcceptRbacInvitation");
    }
}
