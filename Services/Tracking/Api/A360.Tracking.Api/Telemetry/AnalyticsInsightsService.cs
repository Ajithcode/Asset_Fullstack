using A360.Repository.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Tracking.Api.Telemetry;

public sealed record AnalyticsZone(string ZoneId, string Name, string? FloorName, string? SiteName, int OccupancyNow, int Visits, double? AvgDwellMinutes, double TotalDwellHours, int Alerts);
public sealed record AnalyticsAssetMoves(string AssetId, string? AssetName, string? AssetType, int Total, int[] PerDay);
public sealed record AnalyticsZoneAlerts(string ZoneId, string Name, int Total, int[] PerDay);
public sealed record AnalyticsCategory(string Category, int Count);
public sealed record AnalyticsUtilisation(string AssetId, string? AssetName, string? AssetType, double InZoneHours, double Percent);
public sealed record AnalyticsDay(string Date, int Online, int Warning, int Offline);
public sealed record AnalyticsSite(string Name, int Devices, double? UptimePercent, int Alerts);
public sealed record AnalyticsOfflineRise(string Site, int Percent, string Device);
public sealed record AnalyticsLowBattery(string TagId, string? AssetId, string? AssetName, double Battery);
public sealed record AnalyticsDeviceMix(int Online, int Idle, int Offline, int NotInUse);

public sealed record AnalyticsKpis(
    double? AvgUptimePercent, double? CoveragePercent, double? CoverageDelta, int Events, double? EventsDeltaPercent,
    double? ResolutionPercent, double? ResolutionDelta, int AlertsRaised, int AlertsResolved);

/// <summary>GET /api/real-time-location/analytics. Every figure is aggregated from ZoneVisit, TagLocationState, IoTAlert and the gateway data gaps.</summary>
public sealed record AnalyticsInsights(
    DateTime GeneratedAt, int Days, string TimeZone, string From, string To, IReadOnlyList<string> DayKeys,
    AnalyticsKpis Kpis, AnalyticsDeviceMix Devices, IReadOnlyList<AnalyticsDay> Connectivity, IReadOnlyList<AnalyticsSite> Sites,
    IReadOnlyList<AnalyticsZone> Zones, IReadOnlyList<AnalyticsAssetMoves> MovesPerAsset, int[] BusiestHours, int[][] Heat,
    IReadOnlyList<AnalyticsCategory> AlertCategories, IReadOnlyList<AnalyticsZoneAlerts> AlertsPerZone,
    IReadOnlyList<AnalyticsUtilisation> Utilisation, double? UtilisationOverallPercent,
    AnalyticsOfflineRise? OfflineRise, IReadOnlyList<AnalyticsLowBattery> LowBattery, int UptimeDays);

/// <summary>
/// Analytics &amp; Insights in one batch call. Read-only. Window = the last <c>days</c> whole local days (configured time zone) including today.
/// Filters (site name, asset type, device technology) restrict the devices, zones and assets before aggregating.
/// Utilisation of an asset = time its tag spent inside a zone ÷ window length (the rest is "no location").
/// Device uptime per day: Online ≥ 95 % of the day's 2-minute buckets with data, Warning &gt; 0 %, Offline = no data (plotted, active devices only).
/// </summary>
public sealed class AnalyticsInsightsService(IMongoDatabase database, DeviceHealthLiveService live)
{
    public const int MaxDays = 30;
    /// <summary>Data-gap scans read every reading of the window (about 150k / day here): uptime and the connectivity trend cover at most this many days.</summary>
    public const int UptimeMaxDays = 7;
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(60);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime At, AnalyticsInsights Value)> _cache = new();
    private static readonly string[] ResolvedStatuses = ["Resolved", "Closed"];

    private static string? Text(BsonDocument? d, string name) =>
        d is not null && d.TryGetValue(name, out var v) && v.IsString && !string.IsNullOrWhiteSpace(v.AsString) ? v.AsString : null;

    private static DateTime? Date(BsonDocument d, string name) => d.TryGetValue(name, out var v) && v.IsValidDateTime ? v.ToUniversalTime() : null;

    private static double? Pct(int n, int d) => d == 0 ? null : Math.Round(n * 100.0 / d, 1);

    private sealed record Visit(string TagId, string? AssetId, string ZoneId, DateTime Entered, DateTime? Exited);

    public async Task<AnalyticsInsights> GetAsync(int days, string? site, string? assetType, string? tech, string? clientId, string? tenantId, CancellationToken ct)
    {
        days = Math.Clamp(days, 1, MaxDays);
        var cacheKey = $"{clientId}|{tenantId}|{days}|{site}|{assetType}|{tech}";
        if (_cache.TryGetValue(cacheKey, out var hit) && DateTime.UtcNow - hit.At < CacheFor) return hit.Value;
        var result = await ComputeAsync(days, site, assetType, tech, clientId, tenantId, ct);
        _cache[cacheKey] = (DateTime.UtcNow, result);
        return result;
    }

    private async Task<AnalyticsInsights> ComputeAsync(int days, string? site, string? assetType, string? tech, string? clientId, string? tenantId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        TimeZoneInfo tz;
        try { tz = TimeZoneInfo.FindSystemTimeZoneById(live.TimeZoneId); } catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { tz = TimeZoneInfo.Utc; }
        DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz);
        var localToday = Local(now).Date;
        var firstDay = localToday.AddDays(-(days - 1));
        var from = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(firstDay, DateTimeKind.Unspecified), tz);
        var prevFrom = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(firstDay.AddDays(-days), DateTimeKind.Unspecified), tz);
        var dayKeys = Enumerable.Range(0, days).Select(i => firstDay.AddDays(i).ToString("yyyy-MM-dd")).ToList();
        var dayIndex = dayKeys.Select((k, i) => (k, i)).ToDictionary(x => x.k, x => x.i);

        // ---- roster (devices in scope) and zones in scope
        var roster = await live.RosterAsync(clientId, tenantId, ct);
        bool SiteOk(string? s) => string.IsNullOrWhiteSpace(site) || string.Equals(s, site, StringComparison.OrdinalIgnoreCase);
        bool TechOk(string? c) => string.IsNullOrWhiteSpace(tech) || (c ?? string.Empty).Contains(tech, StringComparison.OrdinalIgnoreCase);
        var scoped = roster.Where(d => SiteOk(d.SiteName) && TechOk(d.Connectivity)).ToList();
        var inUse = scoped.Where(d => d.InUse).ToList();

        var zoneNames = await ZoneNames.GetAsync(database, ct);
        var zoneDocs = await database.GetCollection<BsonDocument>("maps_zones").Find(Builders<BsonDocument>.Filter.Ne("is_deleted", true)).ToListAsync(ct);
        var zones = new Dictionary<string, (string Name, string? Floor, string? Site)>(StringComparer.OrdinalIgnoreCase);
        foreach (var z in zoneDocs)
        {
            var id = Text(z, "zone_id");
            if (id is null) continue;
            var loc = z.TryGetValue("location", out var l) && l.IsBsonDocument ? l.AsBsonDocument : null;
            var zoneSite = Text(loc, "site_name");
            if (!SiteOk(zoneSite)) continue;
            zones[id] = (zoneNames.Resolve(id, Text(z, "name")) ?? id, Text(loc, "floor_name"), zoneSite);
        }

        // ---- asset identity (name / type) and the assets that carry a tag
        var assetDocs = await database.GetCollection<BsonDocument>("AssetRegistration")
            .Find(Builders<BsonDocument>.Filter.Ne("is_deleted", true))
            .Project(Builders<BsonDocument>.Projection.Include("asset_registration_id").Include("basic_information.asset_name").Include("basic_information.asset_tag").Include("classification.asset_type"))
            .ToListAsync(ct);
        var assets = new Dictionary<string, (string? Name, string? Type)>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in assetDocs)
        {
            var id = Text(a, "asset_registration_id");
            if (id is null) continue;
            var basic = a.TryGetValue("basic_information", out var bi) && bi.IsBsonDocument ? bi.AsBsonDocument : null;
            var cls = a.TryGetValue("classification", out var ci) && ci.IsBsonDocument ? ci.AsBsonDocument : null;
            assets[id] = (Text(basic, "asset_name") ?? Text(basic, "asset_tag"), Text(cls, "asset_type"));
        }

        bool AssetOk(string? id) => string.IsNullOrWhiteSpace(assetType) || (id is not null && assets.TryGetValue(id, out var a) && string.Equals(a.Type, assetType, StringComparison.OrdinalIgnoreCase));
        var linkedAssets = (await database.GetCollection<BsonDocument>("TrackingTag")
                .Find(Builders<BsonDocument>.Filter.Ne("is_deleted", true) & Builders<BsonDocument>.Filter.Nin("asset_registration_id", new BsonValue[] { BsonNull.Value, "" }))
                .Project(Builders<BsonDocument>.Projection.Include("asset_registration_id")).ToListAsync(ct))
            .Select(t => Text(t, "asset_registration_id")).Where(a => a is not null && AssetOk(a)).Select(a => a!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        // ---- zone visits overlapping [prevFrom, now] (one read; the previous period gives the deltas)
        var visitDocs = await database.GetCollection<BsonDocument>("ZoneVisit").Find(new BsonDocument
        {
            { "enteredAt", new BsonDocument("$lte", now) },
            { "$or", new BsonArray { new BsonDocument("exitedAt", BsonNull.Value), new BsonDocument("exitedAt", new BsonDocument("$gte", prevFrom)) } },
        }).ToListAsync(ct);
        var visits = visitDocs
            .Select(d => (Doc: d, Entered: Date(d, "enteredAt")))
            .Where(x => x.Entered is not null && Text(x.Doc, "tagId") is not null && Text(x.Doc, "zoneId") is not null)
            .Select(x => new Visit(Text(x.Doc, "tagId")!, Text(x.Doc, "assetId"), Text(x.Doc, "zoneId")!, x.Entered!.Value, Date(x.Doc, "exitedAt")))
            .Where(v => zones.ContainsKey(v.ZoneId) && AssetOk(v.AssetId))
            .ToList();

        var cur = visits.Where(v => v.Entered >= from).ToList();
        var curOverlap = visits.Where(v => (v.Exited ?? now) >= from).ToList();
        var prev = visits.Where(v => v.Entered >= prevFrom && v.Entered < from).ToList();

        // ---- alerts (current + previous period)
        var alertFilter = Builders<BsonDocument>.Filter.Gte("raised_at", prevFrom) & Builders<BsonDocument>.Filter.Ne("is_deleted", true);
        var alertDocs = (await database.GetCollection<BsonDocument>("IoTAlert").Find(alertFilter).ToListAsync(ct)).ToList();
        string? ZoneOfAlert(BsonDocument a) => Text(a, "geofence_id") is { } g && g.StartsWith("zone:", StringComparison.Ordinal) ? g[5..] : null;
        var noFilter = string.IsNullOrWhiteSpace(site) && string.IsNullOrWhiteSpace(assetType) && string.IsNullOrWhiteSpace(tech);
        bool AlertOk(BsonDocument a)
        {
            if (noFilter) return true;
            var asset = Text(a, "asset_registration_id");
            if (ZoneOfAlert(a) is { } z) return zones.ContainsKey(z) && (string.IsNullOrWhiteSpace(assetType) || AssetOk(asset));
            if (Text(a, "device_id") is { } dev) return scoped.Any(d => d.Key == DeviceStatusReader.Normalize(dev)) && string.IsNullOrWhiteSpace(assetType);
            return string.IsNullOrWhiteSpace(site) && string.IsNullOrWhiteSpace(tech) && AssetOk(asset);
        }
        var alerts = alertDocs.Where(AlertOk).Select(a => (Doc: a, At: Date(a, "raised_at"))).Where(x => x.At is not null).ToList();
        var alertsCur = alerts.Where(x => x.At >= from).ToList();
        var alertsPrev = alerts.Where(x => x.At < from).ToList();
        bool Resolved(BsonDocument a) => Text(a, "status") is { } s && ResolvedStatuses.Contains(s, StringComparer.OrdinalIgnoreCase);

        // ---- zones table
        var openByZone = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var freshTags = (await database.GetCollection<BsonDocument>("TagLocationState")
            .Find(Builders<BsonDocument>.Filter.Gte("updated_at", now.AddMinutes(-10))).ToListAsync(ct))
            .Where(t => Text(t, "zone_id") is not null).ToList();
        var assetByTag = visits.Where(v => v.AssetId is not null).GroupBy(v => v.TagId, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.OrderByDescending(v => v.Entered).First().AssetId!, StringComparer.OrdinalIgnoreCase);
        foreach (var t in freshTags)
        {
            var zid = Text(t, "zone_id")!;
            var tagId = t["_id"].ToString()!;
            if (!zones.ContainsKey(zid)) continue;
            if (!string.IsNullOrWhiteSpace(assetType) && !(assetByTag.TryGetValue(tagId, out var asset) && AssetOk(asset))) continue;
            if (!openByZone.TryGetValue(zid, out var set)) openByZone[zid] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            set.Add(tagId);
        }

        double DwellSeconds(Visit v) => Math.Max(0, ((v.Exited ?? now) - v.Entered).TotalSeconds);
        var alertsByZone = alertsCur.GroupBy(x => ZoneOfAlert(x.Doc)).Where(g => g.Key is not null).ToDictionary(g => g.Key!, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var zoneRows = zones.Select(z =>
        {
            var vs = cur.Where(v => string.Equals(v.ZoneId, z.Key, StringComparison.OrdinalIgnoreCase)).ToList();
            var dwell = vs.Select(DwellSeconds).ToList();
            return new AnalyticsZone(z.Key, z.Value.Name, z.Value.Floor, z.Value.Site, openByZone.TryGetValue(z.Key, out var o) ? o.Count : 0, vs.Count,
                dwell.Count == 0 ? null : Math.Round(dwell.Average() / 60, 1), Math.Round(dwell.Sum() / 3600, 1),
                alertsByZone.TryGetValue(z.Key, out var za) ? za.Count : 0);
        }).OrderBy(z => z.FloorName, StringComparer.OrdinalIgnoreCase).ThenBy(z => z.Name, StringComparer.OrdinalIgnoreCase).ToList();

        // ---- moves per asset per day, hours, heat map (a "move" = entering a zone)
        var perAsset = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
        var hours = new int[24];
        var heat = Enumerable.Range(0, 12).Select(_ => new int[7]).ToArray();
        foreach (var v in cur)
        {
            var local = Local(v.Entered);
            hours[local.Hour]++;
            heat[local.Hour / 2][((int)local.DayOfWeek + 6) % 7]++;
            if (v.AssetId is not null && dayIndex.TryGetValue(local.ToString("yyyy-MM-dd"), out var di))
            {
                if (!perAsset.TryGetValue(v.AssetId, out var arr)) perAsset[v.AssetId] = arr = new int[days];
                arr[di]++;
            }
        }
        var moves = perAsset.Select(kv => new AnalyticsAssetMoves(kv.Key, assets.GetValueOrDefault(kv.Key).Name, assets.GetValueOrDefault(kv.Key).Type, kv.Value.Sum(), kv.Value))
            .OrderByDescending(m => m.Total).ThenBy(m => m.AssetId, StringComparer.OrdinalIgnoreCase).ToList();

        // ---- alerts per zone / day, categories
        var perZoneAlerts = alertsByZone.Where(kv => zones.ContainsKey(kv.Key)).Select(kv =>
        {
            var arr = new int[days];
            foreach (var x in kv.Value) if (dayIndex.TryGetValue(Local(x.At!.Value).ToString("yyyy-MM-dd"), out var di)) arr[di]++;
            return new AnalyticsZoneAlerts(kv.Key, zones[kv.Key].Name, arr.Sum(), arr);
        }).OrderByDescending(z => z.Total).ThenBy(z => z.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var categories = alertsCur.GroupBy(x => Text(x.Doc, "event_type") ?? "Other")
            .Select(g => new AnalyticsCategory(g.Key, g.Count())).OrderByDescending(c => c.Count).ThenBy(c => c.Category, StringComparer.Ordinal).ToList();

        // ---- utilisation: time in a zone ÷ window (per asset; a tag's visits never overlap)
        var windowSeconds = Math.Max(1.0, (now - from).TotalSeconds);
        var utilisation = curOverlap.Where(v => v.AssetId is not null).GroupBy(v => v.AssetId!, StringComparer.OrdinalIgnoreCase).Select(g =>
        {
            var seconds = g.GroupBy(v => v.TagId, StringComparer.OrdinalIgnoreCase)
                .Max(t => t.Sum(v => Math.Max(0, ((v.Exited ?? now) - (v.Entered < from ? from : v.Entered)).TotalSeconds)));
            return new AnalyticsUtilisation(g.Key, assets.GetValueOrDefault(g.Key).Name, assets.GetValueOrDefault(g.Key).Type, Math.Round(seconds / 3600, 1), Math.Round(Math.Min(100, seconds * 100 / windowSeconds), 1));
        }).OrderByDescending(u => u.Percent).ThenBy(u => u.AssetId, StringComparer.OrdinalIgnoreCase).ToList();
        double? utilisationOverall = linkedAssets.Count == 0 ? null
            : Math.Round(utilisation.Sum(u => u.Percent) / linkedAssets.Count, 1);

        // ---- devices: uptime / connectivity per day from the data gaps, current mix
        var uptimeDays = Math.Min(days, UptimeMaxDays);
        var uptimeFrom = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localToday.AddDays(-(uptimeDays - 1)), DateTimeKind.Unspecified), tz);
        var activity = await new GatewayActivityReader(database).GetAsync(inUse.Select(d => d.Key), uptimeFrom, now, tz.Id, ct);
        var bucketsPerDay = 86400 / GatewayActivityReader.BucketSeconds;
        var connectivity = dayKeys.Skip(days - uptimeDays).Select(k => new { Key = k, Rows = activity.Where(r => r.Day == k).ToList() }).Select(x =>
        {
            // today is partial: judge it against the buckets elapsed so far
            var elapsed = x.Key == dayKeys[^1] ? Math.Max(1, (int)((now - TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localToday, DateTimeKind.Unspecified), tz)).TotalSeconds / GatewayActivityReader.BucketSeconds)) : bucketsPerDay;
            var online = x.Rows.Count(r => r.Buckets * 100.0 / elapsed >= 95);
            var some = x.Rows.Count(r => r.Buckets * 100.0 / elapsed < 95);
            return new AnalyticsDay(x.Key, online, some, Math.Max(0, inUse.Count - online - some));
        }).ToList();
        var totalBuckets = GatewayActivityReader.BucketCount(uptimeFrom, now);
        var uptimeByDevice = inUse.ToDictionary(d => d.Key, d => Math.Min(100.0, activity.Where(r => r.Key == d.Key).Sum(r => r.Buckets) * 100.0 / totalBuckets));
        double? avgUptime = inUse.Count == 0 ? null : Math.Round(uptimeByDevice.Values.Average(), 1);

        var status = roster.Count == 0 ? [] : await new DeviceStatusReader(database).GetAsync(inUse.Select(d => d.Key), ct, now);
        var mix = new AnalyticsDeviceMix(
            inUse.Count(d => status.TryGetValue(d.Key, out var s) && s.Status == "Online"),
            inUse.Count(d => status.TryGetValue(d.Key, out var s) && s.Status == "Idle"),
            inUse.Count(d => !status.TryGetValue(d.Key, out var s) || s.Status == "Offline"),
            scoped.Count(d => !d.InUse));

        var sites = inUse.GroupBy(d => d.SiteName ?? "No site").Select(g => new AnalyticsSite(
            g.Key, g.Count(), Math.Round(g.Average(d => uptimeByDevice[d.Key]), 1),
            alertsCur.Count(x => (ZoneOfAlert(x.Doc) is { } z && zones.TryGetValue(z, out var zi) && (zi.Site ?? "No site") == g.Key)
                || (ZoneOfAlert(x.Doc) is null && Text(x.Doc, "device_id") is { } dev && g.Any(d => d.Key == DeviceStatusReader.Normalize(dev))))))
            .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();

        // offline rise: Device Offline alerts per site, this period vs the previous one
        AnalyticsOfflineRise? rise = null;
        var offline = alerts.Where(x => Text(x.Doc, "event_type") == "Device Offline" && Text(x.Doc, "device_id") is not null).ToList();
        foreach (var g in roster.Where(d => SiteOk(d.SiteName)).GroupBy(d => d.SiteName ?? "No site"))
        {
            var keys = g.Select(d => d.Key).ToHashSet();
            bool Of(BsonDocument a) => keys.Contains(DeviceStatusReader.Normalize(Text(a, "device_id")!));
            var c = offline.Where(x => x.At >= from && Of(x.Doc)).ToList();
            var p = offline.Count(x => x.At < from && Of(x.Doc));
            if (p == 0 || c.Count <= p) continue;
            var pct = (int)Math.Round((c.Count - p) * 100.0 / p);
            if (rise is not null && pct <= rise.Percent) continue;
            var worst = c.GroupBy(x => Text(x.Doc, "device_id")!).OrderByDescending(x => x.Count()).First().Key;
            rise = new AnalyticsOfflineRise(g.Key, pct, g.FirstOrDefault(d => d.Key == DeviceStatusReader.Normalize(worst))?.Name ?? worst);
        }

        var lowBattery = freshTags.Where(t => t.TryGetValue("battery", out var b) && b.IsNumeric && b.ToDouble() < 20)
            .Select(t => { var id = t["_id"].ToString()!; assetByTag.TryGetValue(id, out var asset); return new { id, asset, battery = t["battery"].ToDouble() }; })
            .Where(x => AssetOk(x.asset) || string.IsNullOrWhiteSpace(assetType))
            .Select(x => new AnalyticsLowBattery(x.id, x.asset, x.asset is null ? null : assets.GetValueOrDefault(x.asset).Name, Math.Round(x.battery)))
            .OrderBy(x => x.Battery).ToList();

        // ---- KPIs
        int Located(IEnumerable<Visit> vs) => vs.Where(v => v.AssetId is not null).Select(v => v.AssetId!).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var coverage = Pct(Located(cur), linkedAssets.Count);
        var coveragePrev = Pct(Located(prev), linkedAssets.Count);
        int Events(DateTime a, DateTime b) => visits.Count(v => v.Entered >= a && v.Entered < b) + visits.Count(v => v.Exited is not null && v.Exited >= a && v.Exited < b);
        var eventsCur = Events(from, now.AddSeconds(1)) + alertsCur.Count;
        var eventsPrev = Events(prevFrom, from) + alertsPrev.Count;
        var resCur = Pct(alertsCur.Count(x => Resolved(x.Doc)), alertsCur.Count);
        var resPrev = Pct(alertsPrev.Count(x => Resolved(x.Doc)), alertsPrev.Count);
        var kpis = new AnalyticsKpis(
            avgUptime, coverage, coverage is null || coveragePrev is null ? null : Math.Round(coverage.Value - coveragePrev.Value, 1),
            eventsCur, eventsPrev == 0 ? null : Math.Round((eventsCur - eventsPrev) * 100.0 / eventsPrev, 1),
            resCur, resCur is null || resPrev is null ? null : Math.Round(resCur.Value - resPrev.Value, 1),
            alertsCur.Count, alertsCur.Count(x => Resolved(x.Doc)));

        return new AnalyticsInsights(now, days, tz.Id, dayKeys[0], dayKeys[^1], dayKeys, kpis, mix, connectivity, sites, zoneRows, moves, hours, heat,
            categories, perZoneAlerts, utilisation, utilisationOverall, rise, lowBattery, uptimeDays);
    }
}
