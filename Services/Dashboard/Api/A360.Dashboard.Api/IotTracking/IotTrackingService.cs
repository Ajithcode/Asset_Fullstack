using A360.Dashboard.Api.AssetOverview;
using A360.Dashboard.Api.Contracts;
using A360.Dashboard.Repository.AssetOverview;
using A360.Dashboard.Repository.IotTracking;

namespace A360.Dashboard.Api.IotTracking;

/// <summary>
/// Dashboard › IoT &amp; Tracking Overview, worked out from the asset register and the Tracking service's records. Read-only.
/// Connection, map, sites, device, firmware, health and sensor figures are those of now; alerts, coverage, utilization and the
/// timeline are those of the period. A figure without data is null, never 0 or an assumed value.
/// </summary>
public sealed class IotTrackingService(IIotTrackingRepository repository, IAssetOverviewRepository assetRepository, AssetOverviewService assetOverview)
{
    public const string All = "all";
    public const string Critical = "critical";
    public const string Unresolved = "unresolved";
    public const string Attention = "attention";
    public static readonly string[] AlertViews = [All, Critical, Unresolved];
    public static readonly string[] SensorViews = [Attention, All];

    public const int FreshnessHours = 24;

    private const int RecentAlertRows = 5;
    private const int LastSeenDays = 30; // as in the shared device status rule

    // As in Tracking's own IoT events timeline.
    private static readonly string[] LocationUpdates = ["Entered Zone", "Departed Zone"];
    private static readonly string[] GeofenceEvents = ["Geofence Alert", "Dwell Exceeded"];

    private static readonly string[] HealthBands =
        [AssetOverviewSnapshot.Healthy, AssetOverviewSnapshot.Warning, AssetOverviewSnapshot.CriticalHealth, AssetOverviewSnapshot.Unknown];

    public async Task<IotTrackingFiltersResponse> GetFiltersAsync(string? clientId, CancellationToken ct)
    {
        var options = await assetOverview.GetFiltersAsync(clientId, ct);
        return new IotTrackingFiltersResponse(options.Sites, options.AssetTypes, options.Statuses, [7, 30, 90], DashboardFilterQuery.DefaultDays);
    }

    public async Task<(IotTrackingResponse? Overview, Dictionary<string, string[]>? Errors)> GetAsync(string? clientId, IotTrackingQuery query, CancellationToken ct)
    {
        var (overview, _, _, errors) = await GetReportAsync(clientId, query, ct);
        return (overview, errors);
    }

    /// <summary>The dashboard with every alert and sensor it counts, as the Export Report file holds them.</summary>
    public async Task<(IotTrackingResponse? Overview, List<IotAlertRow>? Alerts, List<IotSensorRow>? Sensors, Dictionary<string, string[]>? Errors)> GetReportAsync(
        string? clientId, IotTrackingQuery query, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var period = query.Dates.Period(now);

        // The day before the previous period is needed for its freshness, 30 days for the last time something was heard.
        var since = Earliest(period.Previous.From.AddHours(-FreshnessHours), now.Date.AddDays(-LastSeenDays));

        var alertsTask = repository.GetAlertsAsync(clientId, period.Previous.From, period.To, ct);
        var locationsTask = repository.GetLocationEventsAsync(clientId, period.From, period.To, ct);
        var utilizationTask = repository.GetUtilizationAsync(clientId, period.From, period.To, ct);
        var sensorsTask = repository.GetSensorsAsync(clientId, ct);
        var firmwareTask = repository.GetLatestFirmwareAsync(clientId, ct);
        var loadTask = LoadAsync(clientId, query, since, now, ct);
        await Task.WhenAll(alertsTask, locationsTask, utilizationTask, sensorsTask, firmwareTask, loadTask);

        var (data, devices, telemetry, errors) = loadTask.Result;
        if (errors is not null) return (null, null, null, errors);

        var allAlerts = alertsTask.Result.Where(a => Covers(data!, a)).ToList();
        var alerts = allAlerts.Where(a => period.Contains(a.RaisedAt)).ToList();
        var alertRows = alerts.Select(a => AlertRow(data!, a)).ToList();
        var sensorRows = SensorRows(data!, sensorsTask.Result, attentionOnly: true);

        var overview = new IotTrackingResponse(
            period.From,
            period.To,
            now,
            Cards(data!, alerts, allAlerts.Count - alerts.Count, period, now),
            Locations(data!, alerts),
            Sites(data!),
            TrackingHealth(data!, devices.Where(d => data!.Covers(d.AssetId, d.DeviceId)).ToList(), firmwareTask.Result, now),
            Health(data!),
            Utilization(data!, utilizationTask.Result),
            Timeline(data!, telemetry, locationsTask.Result, alerts, period),
            sensorRows.Count,
            alertRows.Take(RecentAlertRows).ToList());
        return (overview, alertRows, sensorRows, null);
    }

    /// <summary>The IoT Events Timeline alone, for its own period dropdown.</summary>
    public async Task<(IotTimeline? Timeline, Dictionary<string, string[]>? Errors)> GetTimelineAsync(string? clientId, IotTrackingQuery query, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var period = query.Dates.Period(now);
        var alerts = repository.GetAlertsAsync(clientId, period.From, period.To, ct);
        var locations = repository.GetLocationEventsAsync(clientId, period.From, period.To, ct);
        var load = LoadAsync(clientId, query, period.From, now, ct, network: false);
        await Task.WhenAll(alerts, locations, load);

        var (data, _, telemetry, errors) = load.Result;
        return errors is not null
            ? (null, errors)
            : (Timeline(data!, telemetry, locations.Result, alerts.Result.Where(a => Covers(data!, a)).ToList(), period), null);
    }

    /// <summary>The alerts of the period, newest first.</summary>
    public async Task<(List<IotAlertRow>? Rows, Dictionary<string, string[]>? Errors)> GetAlertsAsync(string? clientId, IotTrackingQuery query, string view, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var period = query.Dates.Period(now);
        var alerts = repository.GetAlertsAsync(clientId, period.From, period.To, ct);
        var load = LoadAsync(clientId, query, now, now, ct, network: false);
        await Task.WhenAll(alerts, load);

        var (data, _, _, errors) = load.Result;
        if (errors is not null) return (null, errors);

        return (alerts.Result
            .Where(a => Covers(data!, a) && (view == All || (view == Critical ? IsCritical(a) : IsUnresolved(a))))
            .Select(a => AlertRow(data!, a)).ToList(), null);
    }

    /// <summary>The sensors behind Sensors Requiring Attention, or every sensor.</summary>
    public async Task<(List<IotSensorRow>? Rows, Dictionary<string, string[]>? Errors)> GetSensorsAsync(string? clientId, IotTrackingQuery query, string view, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var sensors = repository.GetSensorsAsync(clientId, ct);
        var load = LoadAsync(clientId, query, now, now, ct, network: false);
        await Task.WhenAll(sensors, load);

        var (data, _, _, errors) = load.Result;
        return errors is not null ? (null, errors) : (SensorRows(data!, sensors.Result, view == Attention), null);
    }

    /// <summary>The Asset Overview quick view with the IoT / Telemetry tab. A null view means the asset is not in the filtered list.</summary>
    public async Task<(IotQuickViewResponse? View, Dictionary<string, string[]>? Errors)> GetQuickViewAsync(
        string? clientId, IotTrackingQuery query, int index, string? assetId, CancellationToken ct)
    {
        var (view, errors) = await assetOverview.GetQuickViewAsync(clientId, query.Assets, index, assetId, ct);
        if (errors is not null || view is null) return (null, errors);
        if (view.Asset is not { } asset) return (new IotQuickViewResponse(view.Index, view.Total, null, null), null);

        var now = DateTime.UtcNow;
        var sensorsTask = repository.GetSensorsAsync(clientId, ct);
        var load = LoadAsync(clientId, query, now.Date.AddDays(-LastSeenDays), now, ct);
        await Task.WhenAll(sensorsTask, load);
        if (load.Result.Errors is not null) return (null, load.Result.Errors);

        var data = load.Result.Data!;
        var connected = data.Connected.FirstOrDefault(c => c.Asset.Id == asset.Id);
        var telemetry = new IotQuickTelemetry(
            connected?.State ?? AssetOverviewSnapshot.NotConnected,
            connected?.LastSeenAt,
            connected?.Links.Select(l => new IotQuickLink(
                l.Kind, l.Id, l.Name, l.Type, IotTrackingSnapshot.StateOf(l.LastSeenAt, now), l.LastSeenAt, l.Battery, l.Signal, l.Firmware)).ToList() ?? [],
            SensorRows(data, sensorsTask.Result.Where(s => data.AssetOf(s.AssetId, s.DeviceId)?.Id == asset.Id), attentionOnly: false));

        // The Overview tab shows the same connection as this dashboard, which also knows IoT devices.
        var detail = asset with { Overview = asset.Overview with { Connectivity = telemetry.State, LastSeenAt = telemetry.LastSeenAt } };
        return (new IotQuickViewResponse(view.Index, view.Total, detail, telemetry), null);
    }

    // ------------------------------------------------------------------ data

    /// <param name="network">False skips the network readings, for lists that do not show a connection.</param>
    private async Task<(IotTrackingSnapshot? Data, IReadOnlyList<IotDevice> Devices, IReadOnlyList<IotTelemetryDay> Telemetry, Dictionary<string, string[]>? Errors)> LoadAsync(
        string? clientId, IotTrackingQuery query, DateTime since, DateTime now, CancellationToken ct, bool network = true)
    {
        var assets = assetRepository.GetAssetsAsync(clientId, ct);
        var sites = assetRepository.GetSitesAsync(clientId, ct);
        var assessments = assetRepository.GetAssessmentsAsync(clientId, now, ct);
        var tags = repository.GetLinkedTagsAsync(clientId, ct);
        var devices = repository.GetDevicesAsync(clientId, ct);
        var telemetry = since < now ? repository.GetTelemetryAsync(clientId, since, now, ct) : Task.FromResult<IReadOnlyList<IotTelemetryDay>>([]);
        await Task.WhenAll(assets, sites, assessments, tags, devices, telemetry);

        var records = new AssetOverviewSnapshot(now, now, assets.Result, sites.Result, [], assessments.Result, [], new Dictionary<string, int>(), [], []);

        var siteKey = AssetOverviewQuery.Clean(query.SiteId);
        var type = AssetOverviewQuery.Clean(query.AssetType);
        var status = AssetOverviewQuery.Clean(query.Status);
        var noSite = Same(siteKey, AssetOverviewService.Unassigned);
        var site = noSite ? null : records.FindSite(siteKey);
        if (siteKey is not null && !noSite && site is null) return (null, [], [], new() { ["siteId"] = ["Site not found."] });

        var filtered = records.Assets
            .Where(a => siteKey is null || records.SiteOf(a)?.Id == site?.Id)
            .Where(a => type is null || Same(a.AssetType, type))
            .Where(a => status is null || Same(AssetOverviewService.StatusOf(a), status))
            .ToList();

        var heard = network
            ? await repository.GetHeardAsync(IotTrackingSnapshot.ReadingIds(tags.Result, devices.Result, records.Assets), since, now, ct)
            : [];

        return (new IotTrackingSnapshot(
            records, filtered, everything: siteKey is null && type is null && status is null, siteOnly: siteKey is not null && type is null && status is null,
            site, now, tags.Result, devices.Result, heard, telemetry.Result), devices.Result, telemetry.Result, null);
    }

    // ------------------------------------------------------------------ widgets

    private static IotTrackingCards Cards(IotTrackingSnapshot data, List<IotAlertRecord> alerts, int alertsBefore, DashboardPeriod period, DateTime now)
    {
        var connected = data.Connected;
        var online = connected.Count(c => c.State == IotTrackingSnapshot.Online);
        var end = Earliest(period.To, now);

        // Of the assets connected by the end of the window. Null when nothing at all was heard before it, so a new installation shows no false rise.
        double? Heard(DateTime from, DateTime to)
        {
            var linked = connected.Where(c => c.LinkedBefore(to)).ToList();
            return Percent(linked.Count(c => c.HeardIn(from, to)), linked.Count);
        }

        IotKpi Points(double? value, DateTime from, DateTime to)
        {
            var before = connected.Any(c => c.HeardIn(from, to)) ? Heard(from, to) : null;
            return new IotKpi(value, value is null || before is null ? null : Math.Round(value.Value - before.Value, 1), "pts");
        }

        return new IotTrackingCards(
            new IotKpi(connected.Count, Change(connected.Count, connected.Count(c => c.LinkedBefore(period.From))), "%"),
            new IotOnlineCard(online, Percent(online, connected.Count)),
            new IotAlertsCard(alerts.Count, alerts.Count(IsCritical), alerts.Count(IsUnresolved), Change(alerts.Count, alertsBefore)),
            Points(Heard(period.From, end), period.Previous.From, period.From),
            Points(Heard(end.AddHours(-FreshnessHours), end), period.From.AddHours(-FreshnessHours), period.From),
            FreshnessHours);
    }

    private static IotLocationWidget Locations(IotTrackingSnapshot data, List<IotAlertRecord> alerts)
    {
        var alerted = alerts.Where(IsUnresolved).Select(a => data.AssetOf(a.AssetId, a.DeviceId)?.Id).OfType<string>().ToHashSet();
        var located = data.Connected.Where(HasPosition).ToList();
        return new IotLocationWidget(
            Counts(IotTrackingSnapshot.States, data.Connected.Select(c => c.State).ToList()),
            data.Connected.Count(c => alerted.Contains(c.Asset.Id)),
            data.Connected.Count - located.Count,
            located.Select(c => new IotAssetLocation(
                c.Asset.Id, c.Asset.RegistrationId, c.Asset.Tag, c.Asset.Name, c.Asset.AssetType, c.Site?.Name,
                c.Asset.Location.Latitude!.Value, c.Asset.Location.Longitude!.Value, c.State, c.LastSeenAt, alerted.Contains(c.Asset.Id))).ToList());
    }

    /// <summary>Every site that has assets in the filter, also when none of them is connected.</summary>
    private static List<IotSiteRow> Sites(IotTrackingSnapshot data)
    {
        var connected = data.Connected.ToLookup(c => c.Site?.Id);
        return data.Assets.Select(data.Records.SiteOf).DistinctBy(s => s?.Id)
            .Select(site =>
            {
                var assets = connected[site?.Id].ToList();
                var located = assets.Where(HasPosition).ToList();
                int In(string state) => assets.Count(a => a.State == state);
                return new IotSiteRow(
                    site?.Id, site?.Name ?? "Unassigned", assets.Count, In(IotTrackingSnapshot.Online), In(IotTrackingSnapshot.Idle), In(IotTrackingSnapshot.Offline),
                    In(IotTrackingSnapshot.Unknown), Percent(In(IotTrackingSnapshot.Online), assets.Count) ?? 0,
                    located.Count == 0 ? null : Math.Round(located.Average(a => a.Asset.Location.Latitude!.Value), 6),
                    located.Count == 0 ? null : Math.Round(located.Average(a => a.Asset.Location.Longitude!.Value), 6));
            })
            .OrderBy(s => s.Id is null).ThenByDescending(s => s.Online).ThenByDescending(s => s.Assets).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static IotTrackingHealthWidget TrackingHealth(IotTrackingSnapshot data, List<IotDevice> devices, IReadOnlyList<IotFirmware> firmware, DateTime now)
    {
        var latest = firmware.GroupBy(f => f.Model, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().LatestVersion, StringComparer.OrdinalIgnoreCase);
        var known = devices.Where(d => d.Firmware is not null && d.Model is not null && latest.ContainsKey(d.Model)).ToList();
        var upToDate = known.Count(d => Same(Version(d.Firmware!), Version(latest[d.Model!])));

        return new IotTrackingHealthWidget(
            devices.Count,
            Counts(IotTrackingSnapshot.States, devices.Select(d => IotTrackingSnapshot.StateOf(data.LastSeen(d), now)).ToList()),
            new IotFirmwareWidget(Percent(upToDate, known.Count), upToDate, known.Count, devices.Count));

        // "v1.4.0" and "1.4.0" are one version.
        static string Version(string text) => text.TrimStart('v', 'V');
    }

    private static IotAssetHealthWidget Health(IotTrackingSnapshot data)
    {
        var health = data.Assets.Select(data.Records.HealthOf).ToList();
        return new IotAssetHealthWidget(health.Count, Percent(health.Count(h => h == AssetOverviewSnapshot.Healthy), health.Count), Counts(HealthBands, health));
    }

    private static List<IotUtilizationRow> Utilization(IotTrackingSnapshot data, IReadOnlyList<IotUtilization> usage) => usage
        .Where(u => data.Covers(u.AssetId, null, u.SiteName))
        .GroupBy(u => data.FindAsset(u.AssetId)?.AssetType ?? u.AssetType ?? "Other", StringComparer.OrdinalIgnoreCase)
        .Select(g => (Type: g.Key, Assets: g.Select(u => u.AssetId).Distinct(StringComparer.OrdinalIgnoreCase).Count(), Running: g.Sum(u => u.RunningMinutes), Idle: g.Sum(u => u.IdleMinutes)))
        .Where(u => u.Running + u.Idle > 0)
        .Select(u =>
        {
            var running = Percent(u.Running, u.Running + u.Idle)!.Value;
            return new IotUtilizationRow(u.Type, u.Assets, Math.Round(u.Running / 60, 1), Math.Round(u.Idle / 60, 1), running, Math.Round(100 - running, 1));
        })
        .OrderByDescending(u => u.RunningPercent).ThenBy(u => u.AssetType, StringComparer.OrdinalIgnoreCase)
        .ToList();

    private static IotTimeline Timeline(
        IotTrackingSnapshot data, IReadOnlyList<IotTelemetryDay> telemetry, IReadOnlyList<IotLocationDay> locations, List<IotAlertRecord> alerts, DashboardPeriod period)
    {
        var telemetryByDay = telemetry.Where(t => period.Contains(t.Day) && data.Covers(t.AssetId, t.DeviceId)).ToLookup(t => t.Day, t => t.Count);
        var covered = locations.Where(l => data.Covers(l.AssetId, null)).ToList();
        var updatesByDay = covered.Where(l => LocationUpdates.Contains(l.EventType, StringComparer.OrdinalIgnoreCase)).ToLookup(l => l.Day, l => l.Count);
        var geofenceByDay = covered.Where(l => GeofenceEvents.Contains(l.EventType, StringComparer.OrdinalIgnoreCase)).ToLookup(l => l.Day, l => l.Count);
        var alertsByDay = alerts.ToLookup(a => a.RaisedAt.Date);

        var points = Enumerable.Range(0, period.Days).Select(i => period.From.AddDays(i))
            .Select(day => new IotTimelinePoint(day, telemetryByDay[day].Sum(), updatesByDay[day].Sum(), geofenceByDay[day].Sum(), alertsByDay[day].Count()))
            .ToList();
        return new IotTimeline(period.From, period.To,
            new IotTimelineTotals(points.Sum(p => p.TelemetryData), points.Sum(p => p.LocationUpdates), points.Sum(p => p.GeofenceEvents), points.Sum(p => p.Alerts)), points);
    }

    private static IotAlertRow AlertRow(IotTrackingSnapshot data, IotAlertRecord a)
    {
        var asset = data.AssetOf(a.AssetId, a.DeviceId);
        return new IotAlertRow(
            a.Id, a.AlertId, a.RaisedAt, asset?.RegistrationId ?? a.AssetId, asset?.Tag, asset?.Name ?? a.AssetName,
            data.SiteOf(a.AssetId, a.DeviceId, a.SiteId, a.SiteName)?.Name ?? a.SiteName, a.DeviceId, a.EventType, a.Severity, a.Status, a.Message);
    }

    private static List<IotSensorRow> SensorRows(IotTrackingSnapshot data, IEnumerable<IotSensor> sensors, bool attentionOnly) => sensors
        .Where(s => data.Covers(s.AssetId, s.DeviceId, s.SiteId, s.SiteName))
        .Select(s => (Sensor: s, Reason: ReasonOf(s)))
        .Where(s => !attentionOnly || s.Reason is not null)
        .Select(s =>
        {
            var asset = data.AssetOf(s.Sensor.AssetId, s.Sensor.DeviceId);
            return new IotSensorRow(
                s.Sensor.Id, s.Sensor.SensorId, s.Sensor.Name, s.Sensor.Type, s.Sensor.Parameter, s.Sensor.LiveReading, s.Sensor.Unit, s.Sensor.LowAlarm, s.Sensor.HighAlarm,
                s.Sensor.Status, s.Reason, s.Sensor.DeviceId, asset?.RegistrationId ?? s.Sensor.AssetId, asset?.Tag, asset?.Name,
                data.SiteOf(s.Sensor.AssetId, s.Sensor.DeviceId, s.Sensor.SiteId, s.Sensor.SiteName)?.Name ?? s.Sensor.SiteName);
        })
        .OrderBy(s => s.Reason is null).ThenBy(s => s.SensorId, StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// <summary>Why a sensor needs attention; an inactive sensor never does.</summary>
    private static string? ReasonOf(IotSensor sensor) =>
        Same(sensor.Status, "Inactive") ? null
        : sensor.LiveReading > sensor.HighAlarm ? "Above high alarm"
        : sensor.LiveReading < sensor.LowAlarm ? "Below low alarm"
        : Same(sensor.Status, "Attention") ? "Marked for attention" : null;

    // ------------------------------------------------------------------ helpers

    private static bool Covers(IotTrackingSnapshot data, IotAlertRecord alert) => data.Covers(alert.AssetId, alert.DeviceId, alert.SiteId, alert.SiteName);

    private static bool IsCritical(IotAlertRecord alert) => Same(alert.Severity, "Critical");

    private static bool IsUnresolved(IotAlertRecord alert) => !Same(alert.Status, "Resolved") && !Same(alert.Status, "Closed") && !Same(alert.Status, "Dismissed");

    private static bool HasPosition(IotConnectedAsset asset) => asset.Asset.Location.Latitude is not null && asset.Asset.Location.Longitude is not null;

    private static List<IotStateCount> Counts(string[] names, List<string> values) =>
        names.Select(name => (Name: name, Count: values.Count(v => v == name))).Select(c => new IotStateCount(c.Name, c.Count, Percent(c.Count, values.Count) ?? 0)).ToList();

    private static DateTime Earliest(DateTime a, DateTime b) => a < b ? a : b;

    private static double? Percent(double part, double total) => total <= 0 ? null : Math.Round(100 * part / total, 1);

    private static double? Change(double current, double before) => before <= 0 ? null : Math.Round(100 * (current - before) / before, 1);

    private static bool Same(string? a, string? b) => a is not null && a.Equals(b, StringComparison.OrdinalIgnoreCase);
}
