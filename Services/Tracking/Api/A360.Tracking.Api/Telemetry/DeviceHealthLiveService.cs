using A360.Repository.Repositories;
using A360.Tracking.Domain.Entities;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Tracking.Api.Telemetry;

/// <summary>One monitored (registered, active, plotted) gateway or repeater with its live figures.</summary>
public sealed record DeviceHealthLiveItem(
    string DeviceId, string Name, string Type, string? Model, string? Manufacturer, string? SiteId, string? SiteName,
    string ZoneId, string? ZoneName, string? FloorName,
    string Status, DateTime? LastSeenAt, int TagsHeard, double MessagesPerMinute, double? AvgRssi, double? MinRssi,
    double UptimePercent24h, int OpenOfflineAlerts, DateTime? LastOfflineAlertAt);

/// <summary>A registered device that is not monitored: not plotted on a floor plan zone, or deactivated. Never counted as Offline.</summary>
public sealed record DeviceNotInUse(string DeviceId, string Name, string Type, string? Model, string? SiteName, DateTime? LastSeenAt, string Reason);

public sealed record DeviceHealthLiveSummary(int Total, int Online, int Idle, int Offline, int NotInUse, int OpenOfflineAlerts, double? AvgUptimePercent24h);

public sealed record DeviceHealthLive(DateTime GeneratedAt, int WindowHours, int BucketMinutes, DeviceHealthLiveSummary Summary, IReadOnlyList<DeviceHealthLiveItem> Items, IReadOnlyList<DeviceNotInUse> NotInUse);

/// <summary>A registered device in the roster (shared with Analytics &amp; Insights).</summary>
public sealed record RosterDevice(string Key, string DeviceId, string Name, string Type, string? Model, string? Manufacturer, string? Connectivity,
    string? SiteId, string? SiteName, string? ZoneId, string? ZoneName, string? FloorName, string? NotInUseReason)
{
    public bool InUse => NotInUseReason is null;
}

/// <summary>
/// GET /api/device-health/live: Device Health &amp; Status and Firmware &amp; Connectivity from real data, in one call.
/// Roster = IoTDevice; a device is IN USE only when it is registered, not deactivated and plotted on a floor-plan zone (the rule of the
/// Device Offline engine), otherwise it is listed separately and never counted Offline. Status / last seen / tags heard = the shared
/// <see cref="DeviceStatusReader"/> rule (Online ≤ 2 min, Idle ≤ 10 min). Uptime = share of 2-minute buckets of the last 24 h with data.
/// Read-only; never writes and never touches the worker, alerts or the network server.
/// </summary>
public sealed class DeviceHealthLiveService(IMongoDatabase database, IConfiguration configuration)
{
    public const int WindowHours = 24;
    private static readonly string[] InactiveStatuses = ["inactive", "decommissioned", "retired", "disabled"];

    public string TimeZoneId => configuration["Alerts:DeviceOffline:TimeZone"] is { Length: > 0 } tz ? tz : "Asia/Kolkata";

    private static string? Text(BsonDocument? d, string name) =>
        d is not null && d.TryGetValue(name, out var v) && v.IsString && !string.IsNullOrWhiteSpace(v.AsString) ? v.AsString : null;

    private static FilterDefinition<BsonDocument> Own(string field, string? caller)
    {
        var b = Builders<BsonDocument>.Filter;
        return string.IsNullOrWhiteSpace(caller)
            ? b.Or(b.Exists(field, false), b.Eq<BsonValue>(field, BsonNull.Value), b.Eq(field, ""))
            : b.Or(b.Exists(field, false), b.Eq<BsonValue>(field, BsonNull.Value), b.Eq(field, ""), b.Eq(field, caller.Trim()));
    }

    /// <summary>Every registered device of the caller's client / tenant, split into in use (plotted, active) and not in use.</summary>
    public async Task<List<RosterDevice>> RosterAsync(string? clientId, string? tenantId, CancellationToken ct)
    {
        var plots = await database.GetCollection<BsonDocument>("maps_plots")
            .Find(new BsonDocument { { "kind", "device" }, { "is_deleted", new BsonDocument("$ne", true) }, { "zone_id", new BsonDocument("$nin", new BsonArray { BsonNull.Value, "" }) } })
            .ToListAsync(ct);
        var plotByKey = new Dictionary<string, BsonDocument>(StringComparer.Ordinal);
        foreach (var plot in plots)
        {
            var id = Text(plot, "device_id") ?? Text(plot, "item_id");
            if (id is not null) plotByKey.TryAdd(DeviceStatusReader.Normalize(id), plot);
        }

        var zoneNames = await ZoneNames.GetAsync(database, ct);
        var repeaters = RepeaterDevices.Load(configuration);
        var b = Builders<BsonDocument>.Filter;
        var devices = await database.GetCollection<BsonDocument>("IoTDevice")
            .Find(b.Ne("is_deleted", true) & Own("client_id", clientId) & Own("tenant_id", tenantId)).ToListAsync(ct);
        var manufacturers = (await database.GetCollection<BsonDocument>("DeviceModel").Find(b.Ne("is_deleted", true)).ToListAsync(ct))
            .Where(m => Text(m, "model_number") is not null)
            .GroupBy(m => Text(m, "model_number")!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => Text(g.First(), "manufacturer"), StringComparer.OrdinalIgnoreCase);

        var result = new List<RosterDevice>();
        foreach (var row in devices)
        {
            var id = Text(row, "device_id");
            if (id is null) continue;
            var key = DeviceStatusReader.Normalize(id);
            var type = repeaters.Contains(key) || (Text(row, "device_type") ?? string.Empty).Contains("repeater", StringComparison.OrdinalIgnoreCase) ? "Repeater" : "Gateway";
            var model = Text(row, "model");
            string? reason = null;
            plotByKey.TryGetValue(key, out var plot);
            if (InactiveStatuses.Contains((Text(row, "status") ?? string.Empty).ToLowerInvariant())) reason = "Deactivated";
            else if (plot is null) reason = "Not plotted on a floor plan";

            var loc = plot is not null && plot.TryGetValue("location", out var l) && l.IsBsonDocument ? l.AsBsonDocument : null;
            var zoneId = plot is null ? null : Text(plot, "zone_id");
            result.Add(new RosterDevice(
                key, id, Text(row, "device_name") ?? id, type, model, model is not null && manufacturers.TryGetValue(model, out var man) ? man : null, Text(row, "connectivity"),
                Text(row, "site_id") ?? Text(loc, "site_id"), Text(row, "site_name") ?? Text(loc, "site_name"),
                zoneId, zoneId is null ? null : zoneNames.Resolve(zoneId, Text(plot, "zone_name")), Text(loc, "floor_name"), reason));
        }

        return result;
    }

    public async Task<DeviceHealthLive> GetAsync(string? clientId, string? tenantId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var roster = await RosterAsync(clientId, tenantId, ct);
        var inUse = roster.Where(d => d.InUse).ToList();
        var status = roster.Count == 0 ? [] : await new DeviceStatusReader(database).GetAsync(roster.Select(d => d.Key), ct, now);

        var since = now.AddHours(-WindowHours);
        var reader = new GatewayActivityReader(database);
        var activity = (await reader.GetAsync(inUse.Select(d => d.Key), since, now, null, ct)).ToDictionary(r => r.Key);
        var recent = await reader.RecentMessagesAsync(inUse.Select(d => d.Key), now, 5, ct);
        var totalBuckets = GatewayActivityReader.BucketCount(since, now);

        var open = (await database.GetCollection<IoTAlert>("IoTAlert")
                .Find(a => a.EventType == "Device Offline" && !a.IsDeleted && IoTAlertStatus.Unresolved.Contains(a.Status!)).ToListAsync(ct))
            .Where(a => !string.IsNullOrWhiteSpace(a.DeviceId))
            .GroupBy(a => DeviceStatusReader.Normalize(a.DeviceId!))
            .ToDictionary(g => g.Key, g => (Count: g.Count(), Last: g.Max(a => (DateTime?)a.RaisedAt)));

        var items = inUse.Select(d =>
        {
            status.TryGetValue(d.Key, out var st);
            activity.TryGetValue(d.Key, out var act);
            open.TryGetValue(d.Key, out var op);
            return new DeviceHealthLiveItem(
                d.DeviceId, d.Name, d.Type, d.Model, d.Manufacturer, d.SiteId, d.SiteName, d.ZoneId!, d.ZoneName, d.FloorName,
                st?.Status ?? "Offline", st?.LastSeen, st?.TagsInRange ?? 0,
                Math.Round((recent.TryGetValue(d.Key, out var n) ? n : 0) / 5.0, 1),
                act is { RssiCount: > 0 } ? Math.Round(act.RssiSum / act.RssiCount, 1) : null, act?.RssiMin,
                act is null ? 0 : Math.Round(Math.Min(100.0, act.Buckets * 100.0 / totalBuckets), 1), op.Count, op.Last);
        }).OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();

        var notInUse = roster.Where(d => !d.InUse).Select(d =>
        {
            status.TryGetValue(d.Key, out var st);
            return new DeviceNotInUse(d.DeviceId, d.Name, d.Type, d.Model, d.SiteName, st?.LastSeen, d.NotInUseReason!);
        }).OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();

        var summary = new DeviceHealthLiveSummary(
            items.Count, items.Count(i => i.Status == "Online"), items.Count(i => i.Status == "Idle"), items.Count(i => i.Status == "Offline"),
            notInUse.Count, items.Sum(i => i.OpenOfflineAlerts), items.Count == 0 ? null : Math.Round(items.Average(i => i.UptimePercent24h), 1));
        return new DeviceHealthLive(now, WindowHours, GatewayActivityReader.BucketSeconds / 60, summary, items, notInUse);
    }
}
