using A360.Dashboard.Api.AssetOverview;
using A360.Dashboard.Repository.AssetOverview;
using A360.Dashboard.Repository.IotTracking;
using A360.Repository.Repositories;

namespace A360.Dashboard.Api.IotTracking;

/// <summary>A device or tag on an asset. Since is when it was linked (or registered), null when not recorded.</summary>
public sealed record IotLink(
    string Kind, string Id, string? Name, string? Type, DateTime? Since, DateTime? LastSeenAt, double? Battery, double? Signal, string? Firmware);

/// <summary>An asset with at least one device or transmitting tag, and every moment it was heard (the last one of each day).</summary>
public sealed record IotConnectedAsset(OverviewAsset Asset, OverviewSite? Site, IReadOnlyList<IotLink> Links, DateTime? LastSeenAt, string State, IReadOnlyList<DateTime> Heard)
{
    /// <summary>Linked before that moment; a link without a date counts as always there.</summary>
    public bool LinkedBefore(DateTime at) => Links.Any(l => l.Since is null || l.Since < at);

    public bool HeardIn(DateTime from, DateTime to) => Heard.Any(at => at >= from && at < to);
}

/// <summary>
/// The records of one request joined: which assets of the filter are connected, through what, and when each was last heard.
/// Online / Idle / Offline follow the shared device status rule (2 and 10 minutes); Unknown was never heard.
/// </summary>
public sealed class IotTrackingSnapshot
{
    public const string Device = "Device";
    public const string Tag = "Tag";
    public const string Online = "Online";
    public const string Idle = "Idle";
    public const string Offline = "Offline";
    public const string Unknown = "Unknown";
    public static readonly string[] States = [Online, Idle, Offline, Unknown];

    /// <summary>Tags that transmit by themselves. Barcode, QR, NFC and passive RFID labels are only read when somebody scans them.</summary>
    private static readonly string[] Transmitting = ["BLE", "Active RFID"];

    private readonly bool _everything;
    private readonly bool _siteOnly;
    private readonly OverviewSite? _site;
    private readonly HashSet<string> _inFilter;
    private readonly Dictionary<string, OverviewAsset> _assetByKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IotDevice> _deviceByKey = [];
    private readonly ILookup<string, DateTime> _heard;

    /// <param name="assets">Asset records with the site and health rules of the Asset Overview dashboard.</param>
    /// <param name="filtered">The assets the filter bar leaves.</param>
    /// <param name="site">The chosen site; null when none is chosen or "unassigned" is.</param>
    /// <param name="siteOnly">True when a site is chosen but no asset type or status: records without an asset can then count by their own site.</param>
    public IotTrackingSnapshot(
        AssetOverviewSnapshot assets, IReadOnlyList<OverviewAsset> filtered, bool everything, bool siteOnly, OverviewSite? site, DateTime now,
        IReadOnlyList<IotTag> tags, IReadOnlyList<IotDevice> devices, IReadOnlyList<IotHeardDay> heard, IReadOnlyList<IotTelemetryDay> telemetry)
    {
        Records = assets;
        Assets = filtered;
        _everything = everything;
        _siteOnly = siteOnly;
        _site = site;
        _inFilter = filtered.Select(a => a.Id).ToHashSet();

        // Registration ids first, so an asset tag never hides another asset's id.
        foreach (var asset in assets.Assets) if (asset.RegistrationId is not null) _assetByKey.TryAdd(asset.RegistrationId, asset);
        foreach (var asset in assets.Assets)
        {
            _assetByKey.TryAdd(asset.Id, asset);
            if (asset.Tag is not null) _assetByKey.TryAdd(asset.Tag, asset);
        }

        foreach (var device in devices) _deviceByKey.TryAdd(Key(device.DeviceId), device);

        _heard = heard.Select(h => (Key: Key(h.Key), h.LastAt))
            .Concat(telemetry.Where(t => t.DeviceId is not null).Select(t => (Key: Key(t.DeviceId!), t.LastAt)))
            .ToLookup(h => h.Key, h => h.LastAt);
        var heardByAsset = telemetry.Where(t => FindAsset(t.AssetId) is not null).ToLookup(t => FindAsset(t.AssetId)!.Id, t => t.LastAt);

        var links = new List<(string AssetId, IotLink Link, IEnumerable<DateTime> Heard)>();
        foreach (var device in devices)
        {
            if (FindAsset(device.AssetId) is { } asset)
            {
                links.Add((asset.Id, new IotLink(Device, device.DeviceId, device.Name, device.Type, device.CreatedAt, LastSeen(device), device.Battery, null, device.Firmware),
                    _heard[Key(device.DeviceId)]));
            }
        }

        foreach (var tag in tags.Where(t => t.Technology is null || Transmitting.Contains(t.Technology, StringComparer.OrdinalIgnoreCase)))
        {
            if (FindAsset(tag.AssetId) is { } asset)
            {
                var readings = TagKeys(tag).SelectMany(key => _heard[key]).ToList();
                links.Add((asset.Id, new IotLink(Tag, tag.TagId, null, tag.Technology, tag.AssignedAt, Latest(readings.Append(tag.LastSeenAt ?? default)), tag.Battery, tag.Signal, tag.Firmware), readings));
            }
        }

        // An asset whose own asset tag is the id of a tag being heard, unless that id is registered in Tag Management or as a device.
        var registered = tags.SelectMany(TagKeys).Concat(_deviceByKey.Keys).ToHashSet();
        foreach (var asset in assets.Assets.Where(a => a.Tag is not null))
        {
            var key = Key(asset.Tag!);
            if (!registered.Contains(key) && _heard[key].Any())
            {
                links.Add((asset.Id, new IotLink(Tag, asset.Tag!, null, null, asset.CreatedAt, _heard[key].Max(), null, null, null), _heard[key]));
            }
        }

        var byAsset = links.ToLookup(l => l.AssetId);
        Connected = filtered.Where(a => byAsset.Contains(a.Id)).Select(a =>
        {
            var moments = byAsset[a.Id].SelectMany(l => l.Heard).Concat(heardByAsset[a.Id]).ToList();
            var last = Latest(moments.Concat(byAsset[a.Id].Select(l => l.Link.LastSeenAt ?? default)));
            return new IotConnectedAsset(a, assets.SiteOf(a), byAsset[a.Id].Select(l => l.Link).ToList(), last, StateOf(last, now), moments);
        }).ToList();
    }

    /// <summary>Every asset record, with the site and health rules.</summary>
    public AssetOverviewSnapshot Records { get; }

    /// <summary>The assets of the filter.</summary>
    public IReadOnlyList<OverviewAsset> Assets { get; }

    /// <summary>Those of the filter that are connected.</summary>
    public IReadOnlyList<IotConnectedAsset> Connected { get; }

    public OverviewAsset? FindAsset(string? key) => string.IsNullOrWhiteSpace(key) ? null : _assetByKey.GetValueOrDefault(key.Trim());

    /// <summary>The asset a record names, else the one its device is on.</summary>
    public OverviewAsset? AssetOf(string? assetKey, string? deviceId) =>
        FindAsset(assetKey) ?? (deviceId is null ? null : FindAsset(_deviceByKey.GetValueOrDefault(Key(deviceId))?.AssetId));

    /// <summary>The site of a record: its asset's, else the one it names, else its device's.</summary>
    public OverviewSite? SiteOf(string? assetKey, string? deviceId, params string?[] siteKeys)
    {
        var device = deviceId is null ? null : _deviceByKey.GetValueOrDefault(Key(deviceId));
        return (AssetOf(assetKey, deviceId) is { } asset ? Records.SiteOf(asset) : null)
            ?? siteKeys.Concat([device?.SiteId, device?.SiteName]).Select(Records.FindSite).FirstOrDefault(s => s is not null);
    }

    /// <summary>Whether a record belongs to the filter: through its asset, or through its site when only a site is chosen.</summary>
    public bool Covers(string? assetKey, string? deviceId, params string?[] siteKeys)
    {
        if (_everything) return true;
        return AssetOf(assetKey, deviceId) is { } asset
            ? _inFilter.Contains(asset.Id)
            : _siteOnly && SiteOf(assetKey, deviceId, siteKeys)?.Id == _site?.Id;
    }

    public DateTime? LastSeen(IotDevice device) => Latest(_heard[Key(device.DeviceId)].Append(device.LastSeenAt ?? default));

    public static string StateOf(DateTime? lastSeen, DateTime now) => lastSeen is null ? Unknown : DeviceStatusReader.Classify(lastSeen, now);

    /// <summary>Every id the network readings may hold for these tags, devices and assets.</summary>
    public static List<string> ReadingIds(IEnumerable<IotTag> tags, IEnumerable<IotDevice> devices, IEnumerable<OverviewAsset> assets) => tags
        .SelectMany(t => new[] { t.TagId, t.Value }).Concat(devices.Select(d => d.DeviceId)).Concat(assets.Select(a => a.Tag))
        .OfType<string>().SelectMany(id => new[] { id, Key(id) }).Where(id => id.Length > 0).Distinct().ToList();

    private static IEnumerable<string> TagKeys(IotTag tag) => new[] { tag.TagId, tag.Value }.OfType<string>().Select(Key).Where(k => k.Length > 0).Distinct();

    /// <summary>Ids that differ only in case or separators are one tag.</summary>
    private static string Key(string id) => DeviceStatusReader.Normalize(id).Replace(" ", string.Empty);

    private static DateTime? Latest(IEnumerable<DateTime> moments) => moments.DefaultIfEmpty().Max() is var last && last == default ? null : last;
}
