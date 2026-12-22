using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace A360.Repository.Repositories;

/// <summary>
/// The devices the NetworkServer treats as repeaters (its setting <c>Aggregation:RepeaterTags</c>), so readers can tell a
/// repeater from a gateway even when both are registered with the same device type in Device Management.
/// One source of truth: the same key in this service's configuration, else the NetworkServer's own settings file
/// (<c>Shared:NetworkServerSettingsFile</c>, e.g. mounted read-only); only that one list is read from the file.
/// </summary>
public static class RepeaterDevices
{
    public const string ConfigKey = "Aggregation:RepeaterTags";
    public const string SettingsFileKey = "Shared:NetworkServerSettingsFile";

    /// <summary>Normalized device ids (lower case, no ':' or '-'); empty when the list is not available.</summary>
    public static HashSet<string> Load(IConfiguration configuration)
    {
        var ids = configuration.GetSection(ConfigKey).Get<string[]>() ?? [];
        if (ids.Length == 0 && configuration[SettingsFileKey] is { Length: > 0 } path && File.Exists(path))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                if (doc.RootElement.TryGetProperty("Aggregation", out var aggregation) && aggregation.TryGetProperty("RepeaterTags", out var list) && list.ValueKind == JsonValueKind.Array)
                {
                    ids = list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToArray();
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                // unreadable file: fall back to the device type
            }
        }

        return ids.Where(id => !string.IsNullOrWhiteSpace(id)).Select(DeviceStatusReader.Normalize).ToHashSet(StringComparer.Ordinal);
    }
}
