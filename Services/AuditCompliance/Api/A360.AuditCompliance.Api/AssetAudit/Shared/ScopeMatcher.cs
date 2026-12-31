using System.Text.RegularExpressions;
using A360.AuditCompliance.Repository.AssetAudit;

namespace A360.AuditCompliance.Api.AssetAudit.Shared;

/// <summary>
/// Which assets of the register a campaign covers. The form's Asset Scope and Locations are free text ("IT, Office, AV",
/// "Spares &amp; Consumables", "Riverside Plant, Tech Park Office"), so they are compared with the names the assets have.
/// </summary>
public static class ScopeMatcher
{
    private static readonly Regex Separators = new(@"\s*(?:,|;|/|&|\band\b)\s*", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool IsAllAssets(string scope) => scope.Trim().StartsWith("All Assets", StringComparison.OrdinalIgnoreCase) || Is(scope, "All");

    public static bool IsAllLocations(string locations) => Is(locations, "All Locations") || Is(locations, "All Sites") || Is(locations, "All");

    public static bool Covers(string scope, string locations, RegisterAsset asset) =>
        (IsAllAssets(scope) || Names(scope, asset.Category, asset.SubCategory, asset.AssetType))
        && (IsAllLocations(locations) || Names(locations, asset.Location.SiteName, asset.Location.SiteId, asset.Location.BuildingName, asset.Location.Label));

    /// <summary>True when the text mentions one of the names in full, or one of its parts starts a name ("IT" for "IT Equipment").</summary>
    private static bool Names(string text, params string?[] names)
    {
        var parts = Separators.Split(text).Where(p => p.Length > 0).ToList();
        return names.OfType<string>().Any(name =>
            Phrase(text, name) || parts.Any(part => name.StartsWith(part + " ", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>The name appears between commas, spaces or the ends, not inside another word.</summary>
    private static bool Phrase(string text, string name) =>
        Regex.IsMatch(text, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(name.Trim())}(?![\p{{L}}\p{{N}}])", RegexOptions.IgnoreCase);

    private static bool Is(string text, string value) => text.Trim().Equals(value, StringComparison.OrdinalIgnoreCase);
}

/// <summary>The places assets are registered at, found by id, label ("Site - Room") or full path.</summary>
public sealed class LocationDirectory(IEnumerable<RegisterAsset> assets)
{
    public IReadOnlyList<RegisterLocation> All { get; } =
        [.. assets.Select(a => a.Location).Where(l => l.Label is not null).DistinctBy(l => l.Id ?? l.Path, StringComparer.OrdinalIgnoreCase).OrderBy(l => l.Path, StringComparer.OrdinalIgnoreCase)];

    /// <summary>The place meant, or null when the register has none by that name. A name shared by several places needs the id.</summary>
    public RegisterLocation? Find(string? id, string? name)
    {
        if (AuditText.Clean(id) is { } key)
        {
            return All.FirstOrDefault(l => AuditText.Same(l.Id, key)) ?? throw AuditProblem.Invalid("FoundLocationId", $"No asset is registered at location '{key}'");
        }

        if (AuditText.Clean(name) is not { } text) return null;
        if (All.FirstOrDefault(l => AuditText.Same(l.Path, text)) is { } exact) return exact;
        var named = All.Where(l => AuditText.Same(l.Label, text)).ToList();
        return named.Count > 1 ? throw AuditProblem.Invalid("FoundLocation", $"There are {named.Count} places called '{text}'. Send FoundLocationId.") : named.FirstOrDefault();
    }
}
