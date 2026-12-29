using System.Globalization;
using MongoDB.Bson;
using A360.ReportAnalytics.Api.Contracts;
using A360.ReportAnalytics.Repository.Repositories;
using static A360.ReportAnalytics.Api.Analytics.Pages.AnalyticsMath;

namespace A360.ReportAnalytics.Api.Analytics.Pages;

/// <summary>A site with monitored devices; Count is its assets whose device is connected now.</summary>
public sealed record IoTSiteRow(string Name, string? Code, string? Org, double? Lat, double? Lng, int Count);

/// <summary>
/// One monitored device and the asset it is fitted to. Health is null until a device health record exists. History is the asset's
/// utilization in each of the last 12 weeks, oldest first, whatever the period; null for a week without readings.
/// </summary>
public sealed record IoTAssetRow(
    string Id, string Name, string? Category, string? Site, string? Org, string DeviceType, string DeviceId, string Status, string? Health, double? Utilization, double Target,
    double? Availability, double? Signal, int? LastSeenMin, IReadOnlyList<double?> History);

public sealed record IoTAlertRow(string Id, IoTAssetRow? Asset, string AssetName, string? Site, string Type, string Severity, string Reading, int RaisedMin);

/// <summary>Utilization and telemetry availability in %, messages and events as counts, per label.</summary>
public sealed record IoTUtilizationView(
    IReadOnlyList<string> Labels,
    IReadOnlyList<IoTSiteRow> Sites,
    IReadOnlyList<IoTAssetRow> Assets,
    IReadOnlyList<IoTAlertRow> Alerts,
    IReadOnlyList<TrendSeries> UtilizationTrend,
    IReadOnlyList<TrendSeries> TelemetryTrend,
    IReadOnlyList<TrendSeries> EventTrend);

/// <summary>IoT / Utilization Analytics from the Tracking service's devices, device health, telemetry, utilization and alerts.</summary>
public sealed class IoTUtilizationAnalyticsPage : IAnalyticsPage
{
    private const int HistoryWeeks = 12;
    private const double UtilizationTarget = Contracts.AssetPerformanceOptions.DefaultUtilizationTarget;
    private static readonly string[] DeviceTypes = ["Asset Tags", "Telematics", "Environment Sensors", "Power Meters", "Vibration Sensors", "CCTV Cameras"];
    private static readonly string[] Connectivity = ["Online", "Intermittent", "Offline", "Never Connected"];

    public string Key => "iot-utilization-analytics";

    public string Title => "IoT / Utilization Analytics";

    public string ViewPrefix => "UAV";

    public IReadOnlyList<string> FilterNames { get; } = ["organization", "location", "category", "deviceType", "connectivity"];

    private sealed record Device(string Id, IReadOnlyList<string> Keys, string Type, DashboardAssetRef Asset, string? Site, string Status, string? Health, double? Signal, DateTime? LastSeen, DateTime? CreatedAt);

    private sealed record DashboardAssetRef(string? Key, string Id, string Name, string? Category);

    private sealed record Alert(string Id, Device? Device, string AssetName, string? Site, string Type, string Severity, string Reading, DateTime Raised, DateTime? Resolved)
    {
        public bool OpenAt(DateTime at) => Raised < at && (Resolved is null || Resolved >= at);
    }

    private sealed record Fleet(IReadOnlyList<Device> Devices, IReadOnlyList<Alert> Alerts);

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> FilterOptionsAsync(AnalyticsPageContext context)
    {
        var options = await context.Data.GetFilterOptionsAsync(context.TenantId, context.ClientId, context.CancellationToken);
        return new Dictionary<string, IReadOnlyList<string>>
        {
            ["organization"] = options.Organizations.Select(option => option.Label).ToList(),
            ["location"] = options.Locations.Select(option => option.Label).ToList(),
            ["category"] = options.AssetCategories.Select(option => option.Label).ToList(),
            ["deviceType"] = DeviceTypes,
            ["connectivity"] = Connectivity
        };
    }

    public async Task<AnalyticsPageResult> BuildAsync(AnalyticsPageContext context)
    {
        var fleet = await context.SharedAsync("iot.fleet", () => LoadAsync(context));
        var (from, end, zone) = (context.Period.FromUtc, context.EndUtc, context.Period.Zone);
        var buckets = context.Buckets;

        // Messages per device per local day.
        var offset = zone.GetUtcOffset(from);
        var messages = (await context.AggregateAsync("TelemetryReading", Between("recorded_at", from, end),
                new BsonDocument("$group", new BsonDocument
                {
                    { "_id", new BsonDocument { { "device", "$device_id" }, { "day", new BsonDocument("$dateToString", new BsonDocument
                    {
                        { "format", "%Y-%m-%d" }, { "date", "$recorded_at" }, { "timezone", $"{(offset < TimeSpan.Zero ? "-" : "+")}{offset:hh\\:mm}" }
                    }) } } },
                    { "count", new BsonDocument("$sum", 1) }
                })))
            .Select(row => (Device: row.Text("_id.device") ?? string.Empty, Count: row.Number("count") ?? 0,
                Day: DashboardPeriods.StartOfDayUtc(DateOnly.ParseExact(row.Text("_id.day")!, "yyyy-MM-dd", CultureInfo.InvariantCulture), zone)))
            .ToLookup(row => row.Device, StringComparer.OrdinalIgnoreCase);

        double Expected(Device device, DateTime start, DateTime stop)
        {
            var since = device.CreatedAt > start ? device.CreatedAt.Value : start;
            return since >= stop ? 0 : Math.Max(1, Math.Ceiling((stop - since).TotalDays));
        }

        double Reported(Device device, DateTime start, DateTime stop) =>
            device.Keys.SelectMany(key => messages[key]).Where(row => row.Day >= start && row.Day < stop).Select(row => row.Day).Distinct().Count();

        double? Availability(IReadOnlyCollection<Device> devices, DateTime start, DateTime stop)
        {
            var expected = devices.Sum(device => Expected(device, start, stop));
            return Percent(devices.Sum(device => Math.Min(Reported(device, start, stop), Expected(device, start, stop))), expected);
        }

        var assetIndex = await context.AssetsAsync();
        var usage = (await context.ReadAsync("AssetUtilization", Between("date", from, end), "date", "asset_registration_id", "running_minutes", "idle_minutes"))
            .Select(row => (Asset: assetIndex.Find(row.Text("asset_registration_id"))?.MongoId ?? row.Text("asset_registration_id"), Date: row.Date("date"),
                Running: row.Number("running_minutes") ?? 0, Idle: row.Number("idle_minutes") ?? 0))
            .ToLookup(row => row.Asset ?? string.Empty);
        var fitted = fleet.Devices.Select(device => device.Asset.Key).OfType<string>().Distinct().ToList();
        double? Utilization(IEnumerable<string> assets, DateTime start, DateTime stop)
        {
            var rows = assets.SelectMany(asset => usage[asset]).Where(row => row.Date >= start && row.Date < stop).ToList();
            return Percent(rows.Sum(row => row.Running), rows.Sum(row => row.Running + row.Idle));
        }

        var history = await context.SharedAsync("iot.history", async () =>
            (await context.ReadAsync("AssetUtilization", Between("date", context.UtcNow.AddDays(-7 * HistoryWeeks), context.UtcNow), "date", "asset_registration_id", "running_minutes", "idle_minutes"))
            .Where(row => row.Date("date") is not null)
            .Select(row => (Asset: assetIndex.Find(row.Text("asset_registration_id"))?.MongoId ?? row.Text("asset_registration_id") ?? string.Empty,
                Week: Math.Clamp(HistoryWeeks - 1 - (int)((context.UtcNow - row.Date("date")!.Value).TotalDays / 7), 0, HistoryWeeks - 1),
                Running: row.Number("running_minutes") ?? 0, Idle: row.Number("idle_minutes") ?? 0))
            .ToLookup(row => row.Asset));
        IReadOnlyList<double?> HistoryOf(string? asset)
        {
            var used = asset is null ? [] : history[asset].ToList();
            return used.Count == 0 ? [] : Enumerable.Range(0, HistoryWeeks)
                .Select(week => used.Where(row => row.Week == week).ToList())
                .Select(rows => Percent(rows.Sum(row => row.Running), rows.Sum(row => row.Running + row.Idle))).ToList();
        }

        var sites = await context.ReadAsync("master_sites", null, "site_name", "code", "organization", "latitude", "longitude");
        string? OrganizationOf(string? site) => sites.FirstOrDefault(row => AnalyticsPageContext.Same(row.Text("site_name"), site))?.Text("organization.name");

        var rows = fleet.Devices.ToDictionary(device => device, device => new IoTAssetRow(
            device.Asset.Id, device.Asset.Name, device.Asset.Category, device.Site, OrganizationOf(device.Site), device.Type, device.Id, device.Status, device.Health,
            device.Asset.Key is null ? null : Utilization([device.Asset.Key], from, end), UtilizationTarget,
            device.Status == "Never Connected" ? null : Availability([device], from, end), device.Signal, Minutes(device.LastSeen, context.UtcNow), HistoryOf(device.Asset.Key)));

        var openAlerts = fleet.Alerts.Where(alert => alert.OpenAt(end)).OrderBy(alert => alert.Severity).ThenByDescending(alert => alert.Raised).ToList();
        var siteRows = fleet.Devices.Where(device => device.Site is not null)
            .GroupBy(device => device.Site!, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var site = sites.FirstOrDefault(row => AnalyticsPageContext.Same(row.Text("site_name"), group.Key));
                return new IoTSiteRow(group.Key, site?.Text("code"), site?.Text("organization.name"), site?.Number("latitude"), site?.Number("longitude"),
                    group.Where(device => device.Status is "Online" or "Intermittent").Select(device => device.Asset.Id).Distinct().Count());
            }).OrderByDescending(site => site.Count).ToList();

        IReadOnlyList<double?> Events(string severity) =>
            buckets.Select(bucket => (double?)fleet.Alerts.Count(alert => alert.Severity == severity && bucket.Contains(alert.Raised))).ToList();
        var view = new IoTUtilizationView(
            context.Labels, siteRows, [.. rows.Values.OrderBy(row => row.Name)],
            openAlerts.Select(alert => new IoTAlertRow(alert.Id, alert.Device is null ? null : rows[alert.Device], alert.AssetName, alert.Site, alert.Type, alert.Severity, alert.Reading,
                Minutes(alert.Raised, context.UtcNow)!.Value)).ToList(),
            [
                new TrendSeries("Utilization", buckets.Select(bucket => Utilization(fitted, bucket.FromUtc, bucket.ToUtc)).ToList()),
                new TrendSeries("Target", buckets.Select(_ => (double?)UtilizationTarget).ToList())
            ],
            [
                new TrendSeries("Telemetry Availability", buckets.Select(bucket => Availability(fleet.Devices, bucket.FromUtc, bucket.ToUtc)).ToList()),
                new TrendSeries("Messages", buckets.Select(bucket => (double?)fleet.Devices.SelectMany(device => device.Keys).SelectMany(key => messages[key])
                    .Where(row => bucket.Contains(row.Day)).Sum(row => row.Count)).ToList())
            ],
            [new TrendSeries("Critical", Events("Critical")), new TrendSeries("Warning", Events("Warning"))]);

        // Assets whose device sent data in the period: connectivity itself has no history to compare with.
        var connected = fleet.Devices.Where(device => Reported(device, from, end) > 0).Select(device => device.Asset.Id).Distinct().Count();
        return new AnalyticsPageResult(
            view,
            [
                new("connected", "Connected Assets", connected, "number"), new("utilization", "Average Utilization", Utilization(fitted, from, end), "percent", false),
                new("availability", "Telemetry Availability", Availability(fleet.Devices, from, end), "percent", false), new("alerts", "Active IoT Alerts", openAlerts.Count, "number")
            ],
            [
                new("Assets", ["Asset", "Name", "Category", "Site", "Device Type", "Device", "Connectivity", "Health", "Utilization (%)", "Target (%)", "Telemetry Availability (%)", "Signal (dBm)"],
                    view.Assets.Select(row => (object?[])[row.Id, row.Name, row.Category, row.Site, row.DeviceType, row.DeviceId, row.Status, row.Health, row.Utilization, row.Target, row.Availability, row.Signal])),
                new("Alerts", ["Alert", "Asset", "Site", "Type", "Severity", "Reading", "Raised (UTC)"],
                    openAlerts.Select(alert => (object?[])[alert.Id, alert.AssetName, alert.Site, alert.Type, alert.Severity, alert.Reading, alert.Raised]))
            ],
            context.Notes());
    }

    private static async Task<Fleet> LoadAsync(AnalyticsPageContext context)
    {
        var assets = await context.AssetsAsync();
        var sites = await context.SitesAsync();
        var health = (await context.ReadAsync("DeviceHealth")).Where(row => row.Text("device_id") is not null)
            .GroupBy(row => row.Text("device_id")!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.OrderByDescending(row => row.Date("last_seen_at")).First(), StringComparer.OrdinalIgnoreCase);
        var scoped = context.Filter("category") is not null || context.Filter("businessUnit") is not null;

        // An asset that exists but is filtered out takes its device with it; a device without an asset is placed by its own site.
        bool InScope(BsonDocument row, out DashboardAsset? asset)
        {
            asset = assets.Find(row.Text("asset_registration_id"), row.Text("asset_code"));
            return asset is not null || !scoped && (sites.Allowed is null || sites.Contains(row.Text("site_name"), row.Text("site_id")));
        }

        var devices = new List<Device>();
        foreach (var row in await context.ReadAsync("IoTDevice"))
        {
            if (!InScope(row, out var asset))
            {
                continue;
            }

            var id = row.Text("device_id") ?? row.Key();
            var record = health.GetValueOrDefault(id) ?? health.GetValueOrDefault(row.Key());
            var seen = new[] { row.Date("last_seen_at"), record?.Date("last_seen_at") }.Max();
            var device = new Device(id, id == row.Key() ? [id] : [id, row.Key()], TypeOf(row.Text("device_type")),
                new DashboardAssetRef(asset?.MongoId ?? row.Text("asset_registration_id"), asset?.AssetId ?? row.Text("asset_code") ?? id, asset?.AssetName ?? row.Text("asset_name") ?? row.Text("device_name") ?? id, asset?.Category),
                asset?.Location ?? row.Text("site_name"), StatusOf(record?.Text("connectivity"), seen, context.UtcNow), HealthOf(record?.Text("status")),
                record?.Number("signal_strength_dbm"), seen, row.Date("created_at"));
            if ((context.Filter("deviceType") is not { } type || AnalyticsPageContext.Same(device.Type, type))
                && (context.Filter("connectivity") is not { } status || AnalyticsPageContext.Same(device.Status, status)))
            {
                devices.Add(device);
            }
        }

        var byKey = devices.SelectMany(device => device.Keys.Select(key => (key, device))).GroupBy(row => row.key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().device, StringComparer.OrdinalIgnoreCase);
        var byAsset = devices.Where(device => device.Asset.Key is not null).GroupBy(device => device.Asset.Key!).ToDictionary(group => group.Key, group => group.First());
        var deviceFiltered = context.Filter("deviceType") is not null || context.Filter("connectivity") is not null;

        var alerts = new List<Alert>();
        foreach (var row in await context.ReadAsync("IoTAlert"))
        {
            if (row.Date("raised_at") is not { } raised || !InScope(row, out var asset))
            {
                continue;
            }

            var device = byKey.GetValueOrDefault(row.Text("device_id") ?? string.Empty) ?? byAsset.GetValueOrDefault(asset?.MongoId ?? row.Text("asset_registration_id") ?? string.Empty);
            if (device is null && deviceFiltered)
            {
                continue;
            }

            var resolved = row.Date("resolved_at") ?? (Has(row.Text("status"), "resolved", "closed") ? row.Date("updated_at") ?? raised : null);
            alerts.Add(new Alert(row.Text("alert_id") ?? row.Key(), device, asset?.AssetName ?? row.Text("asset_name") ?? device?.Asset.Name ?? "Unknown asset",
                asset?.Location ?? row.Text("site_name"), row.Text("event_type") ?? "Alert", Has(row.Text("severity"), "critical", "high") ? "Critical" : "Warning",
                row.Text("message") ?? row.Text("event_type") ?? string.Empty, raised, resolved));
        }

        return new Fleet(devices, alerts);
    }

    private static int? Minutes(DateTime? at, DateTime now) => at is null ? null : (int)Math.Max(0, (now - at.Value).TotalMinutes);

    /// <summary>The health record's connectivity, unless nothing has been heard for a day; without a record, how recently it was seen.</summary>
    private static string StatusOf(string? connectivity, DateTime? seen, DateTime now)
    {
        if (seen is null)
        {
            return "Never Connected";
        }

        var silent = now - seen.Value;
        return silent.TotalHours > 24 || Has(connectivity, "offline") ? "Offline"
            : Has(connectivity, "warning", "intermittent") || connectivity is null && silent.TotalHours > 1 ? "Intermittent" : "Online";
    }

    private static string? HealthOf(string? status) =>
        status is null ? null : Has(status, "critical", "fail") ? "Failed" : Has(status, "healthy", "good") ? "Healthy" : "Warning";

    private static string TypeOf(string? type) =>
        Has(type, "vibration") ? "Vibration Sensors"
        : Has(type, "camera", "cctv") ? "CCTV Cameras"
        : Has(type, "power", "energy", "meter") ? "Power Meters"
        : Has(type, "gps", "telemat", "vehicle", "obd") ? "Telematics"
        : Has(type, "tag", "beacon", "rfid", "ble") ? "Asset Tags"
        : Has(type, "temp", "humid", "environment", "gas", "air") ? "Environment Sensors"
        : type ?? "Other";
}
