using A360.Dashboard.Api.Scope;
using A360.Dashboard.Repository.AssetOverview;

namespace A360.Dashboard.Api.AssetOverview;

/// <summary>The records of one request with the rules that turn them into a site, health, value, connectivity and due date per asset.</summary>
public sealed class AssetOverviewSnapshot
{
    public const string Healthy = "Healthy";
    public const string Warning = "Warning";
    public const string CriticalHealth = "Critical";
    public const string Unknown = "Unknown";
    public const string Online = "Online";
    public const string NotConnected = "Not connected";

    /// <summary>Below it, an asset is critical.</summary>
    internal const int WarningScore = 40;

    /// <summary>A tag counts only when it was heard in this window; without a reading for IdleMinutes it is idle (as in Real-Time Location).</summary>
    public const int ReadingWindowHours = 24;
    private const int IdleMinutes = 10;

    private readonly DateTime _now;
    private readonly Dictionary<string, OverviewSite> _sites = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, OverviewAssetType> _types = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILookup<string, OverviewAssessment> _assessments;
    private readonly ILookup<string, OverviewWorkOrder> _orders;
    private readonly IReadOnlyDictionary<string, int> _documents;
    private readonly ILookup<string, string> _tagsByAsset;
    private readonly HashSet<string> _registeredTags;
    private readonly Dictionary<string, OverviewTagReading> _readings = [];

    public AssetOverviewSnapshot(
        DateTime now,
        DateTime asOf,
        IReadOnlyList<OverviewAsset> assets,
        IReadOnlyList<OverviewSite> sites,
        IReadOnlyList<OverviewAssetType> types,
        IReadOnlyList<OverviewAssessment> assessments,
        IReadOnlyList<OverviewWorkOrder> orders,
        IReadOnlyDictionary<string, int> documents,
        IReadOnlyList<OverviewTag> tags,
        IReadOnlyList<OverviewTagReading> readings)
    {
        _now = now;
        AsOf = asOf;
        Assets = assets;
        _documents = documents;

        // Ids first, then codes and names, so a name never hides another site's id.
        foreach (var site in sites) _sites.TryAdd(site.Id, site);
        foreach (var site in sites)
        {
            if (site.Code is not null) _sites.TryAdd(site.Code, site);
            _sites.TryAdd(site.Name, site);
        }

        // Sites found only on assets.
        foreach (var location in assets.Select(a => a.Location))
        {
            if (FindSite(location.SiteId) is null && FindSite(location.SiteName) is null && (location.SiteId ?? location.SiteName) is { } id)
            {
                var site = new OverviewSite(id, location.SiteName ?? id, null);
                _sites.TryAdd(id, site);
                _sites.TryAdd(site.Name, site);
            }
        }

        foreach (var type in types) _types.TryAdd(type.Name, type);
        _assessments = assessments.ToLookup(a => a.AssetId, StringComparer.OrdinalIgnoreCase);
        _orders = orders.ToLookup(o => o.AssetId, StringComparer.OrdinalIgnoreCase);

        var tagKeys = tags.SelectMany(t => new[] { TagKey(t.TagId), TagKey(t.Value) }.OfType<string>().Distinct().Select(key => (Key: key, t.AssetId))).ToList();
        _registeredTags = tagKeys.Select(t => t.Key).ToHashSet();
        _tagsByAsset = tagKeys.Where(t => t.AssetId is not null).ToLookup(t => t.AssetId!, t => t.Key, StringComparer.OrdinalIgnoreCase);
        foreach (var reading in readings)
        {
            // Ids that differ only in case or separators are one tag.
            if (TagKey(reading.TagId) is { } key && (!_readings.TryGetValue(key, out var known) || known.LastSeenAt < reading.LastSeenAt)) _readings[key] = reading;
        }
    }

    /// <summary>The moment the figures are worked out for: now, or the end of an earlier day.</summary>
    public DateTime AsOf { get; }

    /// <summary>The day that moment belongs to.</summary>
    public DateTime Day => AsOf.AddTicks(-1).Date;

    /// <summary>Every asset, before any filter.</summary>
    public IReadOnlyList<OverviewAsset> Assets { get; }

    // ------------------------------------------------------------------ site

    public OverviewSite? FindSite(string? key) => string.IsNullOrWhiteSpace(key) ? null : _sites.GetValueOrDefault(key.Trim());

    public OverviewSite? SiteOf(OverviewAsset asset) => FindSite(asset.Location.SiteId) ?? FindSite(asset.Location.SiteName);

    // ------------------------------------------------------------------ health

    /// <summary>The latest assessment's score at that moment; one saved without a score counts by its condition, as in Reports.</summary>
    public double? HealthScore(OverviewAsset asset, DateTime at)
    {
        var latest = Keys(asset).SelectMany(key => _assessments[key]).Where(a => a.Date < at).MaxBy(a => a.Date);
        return latest is null ? null : ScoreOf(latest);
    }

    /// <summary>The assessment's score; one saved without a score counts by its condition.</summary>
    internal static double? ScoreOf(OverviewAssessment assessment)
    {
        if (assessment.Score is > 0) return Math.Round(Math.Min(100, assessment.Score.Value), 1);

        return assessment.Condition?.Trim().ToLowerInvariant() switch
        {
            "excellent" => 95,
            "good" => 80,
            "fair" => 60,
            "poor" => 35,
            "very poor" => 20,
            "critical" => 15,
            _ => assessment.Score
        };
    }

    /// <summary>By score (70+ healthy, 40+ warning, else critical); an asset never assessed goes by its recorded condition.</summary>
    public string HealthOf(OverviewAsset asset)
    {
        if (HealthScore(asset, AsOf) is { } score) return score >= 70 ? Healthy : score >= WarningScore ? Warning : CriticalHealth;

        return asset.Condition?.Trim().ToLowerInvariant() switch
        {
            "excellent" or "very good" or "good" or "new" => Healthy,
            "fair" or "average" or "moderate" => Warning,
            "poor" or "very poor" or "bad" or "critical" or "damaged" or "failed" => CriticalHealth,
            _ => Unknown
        };
    }

    // ------------------------------------------------------------------ value

    /// <summary>See <see cref="Depreciation"/>. The useful life is the asset's own, else its type's. Null without a cost.</summary>
    public (double Value, bool AtCost)? ValueOf(OverviewAsset asset, DateTime at)
    {
        if (asset.Cost is not { } cost) return null;

        var type = asset.AssetType is { } name ? _types.GetValueOrDefault(name) : null;
        return Depreciation.ValueAt(cost, asset.PurchaseDate, asset.LifespanYears ?? type?.Life, type?.SalvagePercent, type?.RatePercent, type?.DepreciationMethod, at);
    }

    // ------------------------------------------------------------------ maintenance, documents

    public List<OverviewWorkOrder> OpenOrders(OverviewAsset asset) =>
        Keys(asset).SelectMany(key => _orders[key]).DistinctBy(o => o.Id).OrderBy(o => o.Due ?? DateTime.MaxValue).ToList();

    /// <summary>The next maintenance date or the earliest open work order, whichever comes first.</summary>
    public DateTime? MaintenanceDue(OverviewAsset asset)
    {
        var order = OpenOrders(asset).FirstOrDefault()?.Due;
        return asset.NextMaintenanceDate is { } next && (order is null || next < order) ? next : order;
    }

    public int DocumentCount(OverviewAsset asset) =>
        asset.Documents.Count + (asset.RegistrationId is null ? 0 : _documents.GetValueOrDefault(asset.RegistrationId));

    // ------------------------------------------------------------------ connectivity

    /// <summary>The state now of the asset's most recently heard tag: linked in Tag Management, or its own asset tag when that is not another asset's.</summary>
    public (string State, DateTime? LastSeenAt) Connectivity(OverviewAsset asset)
    {
        var linked = Keys(asset).SelectMany(key => _tagsByAsset[key]).ToHashSet();
        var isLinked = linked.Count > 0;
        if (TagKey(asset.Tag) is { } own && !_registeredTags.Contains(own)) linked.Add(own);

        var newest = linked.Select(key => _readings.GetValueOrDefault(key)).OfType<OverviewTagReading>().MaxBy(r => r.LastSeenAt);
        if (newest is null) return (isLinked ? Unknown : NotConnected, null);

        var state = !string.Equals(newest.Status, "online", StringComparison.OrdinalIgnoreCase) ? "Offline"
            : newest.LastSeenAt < _now.AddMinutes(-IdleMinutes) ? "Idle" : Online;
        return (state, newest.LastSeenAt);
    }

    /// <summary>What other records may hold as this asset's id.</summary>
    private static IEnumerable<string> Keys(OverviewAsset asset) =>
        new[] { asset.RegistrationId, asset.Tag, asset.Id }.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase);

    private static string? TagKey(string? id)
    {
        var key = string.Concat((id ?? string.Empty).Where(c => c is not (':' or '-' or ' '))).ToLowerInvariant();
        return key.Length == 0 ? null : key;
    }
}
