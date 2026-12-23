using A360.Domain.Notifications;
using A360.SharedPlatform.Api.Common;

namespace A360.SharedPlatform.Api.NotificationEngine.EmailSms;

/// <summary>Sends a test to the person who asks for it, and only to them, with sample values for the placeholders.</summary>
public sealed class NotificationTester(NotificationSender sender, PlatformUsers users)
{
    public async Task<NotificationSendResult> SendAsync(
        string name, IReadOnlyCollection<string> channels, NotificationTemplate? template, PlatformCaller caller, CancellationToken cancellationToken, NotificationRule? rule = null)
    {
        var me = caller.Actor.Name;
        foreach (var key in caller.Actor.Keys)
        {
            if (await users.FindAsync(key, cancellationToken) is not { } user) continue;
            me = user.UserName ?? user.UserId ?? user.Key;
            break;
        }

        var values = NotificationPlaceholders.Samples();
        foreach (var (key, value) in template?.SampleData ?? []) values[key] = value;
        values["title"] = name;
        values["message"] = $"This is a test from the Notification Engine, sent by {caller.Actor.Name}.";
        return await sender.SendAsync(new NotificationSendRequest(
            $"test:{Guid.NewGuid():N}", NotificationDeliveryOrigins.Test, channels, template, values, [me], [], [], "notification-engine.test", "Notification Engine",
            NotificationSeverities.Info, null, null, null, null, caller.ClientId, caller.TenantId, rule?.Id, rule?.Name ?? name, Prefix: "[Test] "), cancellationToken);
    }

    /// <summary>"2 notification(s) sent (Email, In-App)", and what didn't go.</summary>
    public static string Text(NotificationSendResult result)
    {
        var channels = new[] { (result.Emails, "Email"), (result.Sms, "SMS"), (result.InAppRecipients, "In-App") }.Where(c => c.Item1 > 0).Select(c => c.Item2).ToList();
        var text = $"{channels.Count} notification(s) sent" + (channels.Count > 0 ? $" ({string.Join(", ", channels)})" : "");
        if (result.Skipped > 0) text += $", {result.Skipped} skipped – see the delivery log";
        return result.Unreachable.Count > 0 ? text + "; you have no address for a channel in User Management" : text;
    }
}
