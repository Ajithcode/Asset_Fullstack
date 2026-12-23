using System.Security.Cryptography;
using System.Text;

namespace A360.SharedPlatform.Api.RbacSecurityEngine.Authentication;

/// <summary>The devices kept on a user.</summary>
public static class RbacDevices
{
    public const int Most = 30;
    private const string BrowserPrefix = "ua-";

    /// <summary>The device's id as the sign-in service gave it; null when it gave none (or one that isn't an id).</summary>
    public static string? Known(string? deviceId) =>
        RbacText.Clean(deviceId) is { } id && IsId(id) && !id.StartsWith(BrowserPrefix, StringComparison.Ordinal) ? id : null;

    public static bool IsId(string id) => id.Length <= 100 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':');

    /// <summary>Without a device id: the browser's name tells devices apart well enough to notice a new one, not to approve it.</summary>
    public static string? FromBrowser(string? userAgent) =>
        RbacText.Clean(userAgent) is { } agent ? BrowserPrefix + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(agent)))[..16].ToLowerInvariant() : null;

    public static bool CanApprove(RbacDevice device) => !device.Approved && !device.Id.StartsWith(BrowserPrefix, StringComparison.Ordinal);

    public static string? Cut(string? userAgent) => RbacText.Clean(userAgent) is { } agent ? agent[..Math.Min(agent.Length, 300)] : null;

    /// <summary>Adds a device; over the limit the one unused longest goes, those not approved first.</summary>
    public static void Add(RbacUser user, RbacDevice device)
    {
        while (user.Devices.Count >= Most) user.Devices.Remove(user.Devices.OrderBy(d => d.Approved).ThenBy(d => d.LastSeenAt).First());
        user.Devices.Add(device);
    }
}
