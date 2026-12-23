using A360.SharedPlatform.Api.NotificationEngine.EmailSms;

namespace A360.SharedPlatform.Api.RbacSecurityEngine.Security;

public interface IRbacPrivilegeNotifier
{
    /// <summary>Tells the administrators that somebody's access changed, if the client wants that.</summary>
    Task ChangedAsync(string? clientId, string? tenantId, string title, string message, string reference, CancellationToken cancellationToken);
}

/// <summary>
/// "Notify security team on privilege changes": an email to every active user with a full-access role. The change itself
/// is saved already, so a message that can't be sent is only logged.
/// </summary>
public sealed class RbacPrivilegeNotifier(
    NotificationSender sender, RbacUserRepository users, RbacRoleRepository roles, RbacSecuritySettingsRepository securitySettings, ILogger<RbacPrivilegeNotifier> logger)
    : IRbacPrivilegeNotifier
{
    public async Task ChangedAsync(string? clientId, string? tenantId, string title, string message, string reference, CancellationToken cancellationToken)
    {
        try
        {
            if (!(await securitySettings.GetAsync(clientId, cancellationToken)).NotifyPrivilegeChange) return;
            var team = await TeamAsync(clientId, cancellationToken);
            if (team.Count == 0) return;
            await sender.SendAsync(new NotificationSendRequest(
                $"rbac-privilege:{Guid.NewGuid():N}", "RBAC & Security Engine", [A360.SharedPlatform.Domain.NotificationEngine.Templates.NotificationChannelNames.Email], null,
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["title"] = title, ["message"] = message, ["severity"] = "Warning", ["sourceModule"] = "Shared Platform Services", ["reference"] = reference
                },
                [], [], team, "rbac-engine.privilege-changed", "Shared Platform Services", "Warning", reference, null, null, null, clientId, tenantId), cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "RBAC & Security: the administrators could not be told about \"{Title}\".", title);
        }
    }

    private async Task<List<string>> TeamAsync(string? clientId, CancellationToken cancellationToken)
    {
        var team = new List<string>();
        foreach (var role in (await roles.SearchAsync(clientId, RbacRoleStatus.Active, null, null, cancellationToken)).Where(r => r.FullAccess))
        {
            team.AddRange((await users.WithRoleAsync(role.Code, clientId, cancellationToken)).Where(u => RbacAccessEvaluator.UserBlock(u, DateTime.UtcNow) is null).Select(u => u.Email));
        }

        return team.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
