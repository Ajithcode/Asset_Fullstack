using MongoDB.Bson;
using MongoDB.Driver;
using static A360.Dashboard.Repository.Repositories.SharedRecords;

namespace A360.Dashboard.Repository.IotTracking;

public sealed class IotTrackingRepository(IMongoDatabase database) : IIotTrackingRepository
{
    public const string TagCollection = "TrackingTag";
    public const string DeviceCollection = "IoTDevice";
    public const string FirmwareCollection = "FirmwareVersion";
    public const string SensorCollection = "Sensor";
    public const string AlertCollection = "IoTAlert";
    public const string NetworkCollection = "NetworkTimeSeries";
    public const string BeaconCollection = "GatewayTimeSeries";
    public const string TelemetryCollection = "TelemetryReading";
    public const string LocationEventCollection = "LocationEvent";
    public const string UtilizationCollection = "AssetUtilization";

    private static readonly FilterDefinitionBuilder<BsonDocument> F = Builders<BsonDocument>.Filter;

    public async Task<IReadOnlyList<IotTag>> GetLinkedTagsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, TagCollection, Visible(clientId) & F.Ne("status", "Inactive") & F.Ne("asset_registration_id", BsonNull.Value),
            ["tag_id", "value", "technology", "asset_registration_id", "assigned_at", "created_at", "last_seen_at", "battery_percent", "signal_dbm", "firmware_version"], cancellationToken);
        return rows.Where(d => Text(d, "tag_id") is not null && Text(d, "asset_registration_id") is not null).Select(d => new IotTag(
            Text(d, "tag_id")!, Text(d, "value"), Text(d, "technology"), Text(d, "asset_registration_id")!, Date(d, "assigned_at") ?? Date(d, "created_at"),
            Date(d, "last_seen_at"), Number(d, "battery_percent"), Number(d, "signal_dbm"), Text(d, "firmware_version"))).ToList();
    }

    public async Task<IReadOnlyList<IotDevice>> GetDevicesAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, DeviceCollection, Visible(clientId),
            ["device_id", "device_name", "device_type", "model", "asset_registration_id", "site_id", "site_name", "firmware_version", "last_seen_at", "battery_level", "created_at"],
            cancellationToken);
        return rows.Where(d => Text(d, "device_id") is not null).Select(d => new IotDevice(
            IdOf(d), Text(d, "device_id")!, Text(d, "device_name"), Text(d, "device_type"), Text(d, "model"), Text(d, "asset_registration_id"),
            Text(d, "site_id"), Text(d, "site_name"), Text(d, "firmware_version"), Date(d, "last_seen_at"), Number(d, "battery_level"), Date(d, "created_at"))).ToList();
    }

    public async Task<IReadOnlyList<IotFirmware>> GetLatestFirmwareAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, FirmwareCollection, Visible(clientId), ["device_model", "latest_version"], cancellationToken);
        return rows.Where(d => Text(d, "device_model") is not null && Text(d, "latest_version") is not null)
            .Select(d => new IotFirmware(Text(d, "device_model")!, Text(d, "latest_version")!)).ToList();
    }

    public async Task<IReadOnlyList<IotSensor>> GetSensorsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, SensorCollection, Visible(clientId),
            ["sensor_id", "name", "sensor_type", "measured_parameter", "unit", "device_id", "asset_registration_id", "site_id", "site_name", "status",
             "live_reading", "low_alarm", "high_alarm"], cancellationToken);
        return rows.Select(d => new IotSensor(
            IdOf(d), Text(d, "sensor_id"), Text(d, "name"), Text(d, "sensor_type"), Text(d, "measured_parameter"), Text(d, "unit"), Text(d, "device_id"),
            Text(d, "asset_registration_id"), Text(d, "site_id"), Text(d, "site_name"), Text(d, "status"),
            Number(d, "live_reading"), Number(d, "low_alarm"), Number(d, "high_alarm"))).ToList();
    }

    public async Task<IReadOnlyList<IotAlertRecord>> GetAlertsAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, AlertCollection, Visible(clientId) & Between("raised_at", fromUtc, toUtc),
            ["alert_id", "raised_at", "asset_registration_id", "asset_name", "device_id", "site_id", "site_name", "event_type", "severity", "status", "message"], cancellationToken);
        return rows.Select(d => new IotAlertRecord(
                IdOf(d), Text(d, "alert_id"), Date(d, "raised_at")!.Value, Text(d, "asset_registration_id"), Text(d, "asset_name"), Text(d, "device_id"),
                Text(d, "site_id"), Text(d, "site_name"), Text(d, "event_type"), Text(d, "severity"), Text(d, "status"), Text(d, "message")))
            .OrderByDescending(a => a.RaisedAt).ThenBy(a => a.Id, StringComparer.Ordinal).ToList();
    }

    public async Task<IReadOnlyList<IotHeardDay>> GetHeardAsync(
        IReadOnlyCollection<string> ids, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        if (ids.Count == 0) return [];

        // Readings hold ids in either case; an exact list lets Mongo use the meta index.
        var wanted = new BsonArray(ids.SelectMany(id => new[] { id, id.ToLowerInvariant(), id.ToUpperInvariant() }).Distinct());

        // As the shared device status rule: a device's own readings are under gatewayid, and a repeater's beacon is a tag heard by a gateway.
        var sources = await Task.WhenAll(
            HeardAsync(NetworkCollection, "meta.tagid", wanted, fromUtc, toUtc, cancellationToken),
            HeardAsync(NetworkCollection, "meta.gatewayid", wanted, fromUtc, toUtc, cancellationToken),
            HeardAsync(BeaconCollection, "meta.tagid", wanted, fromUtc, toUtc, cancellationToken));
        return sources.SelectMany(rows => rows).ToList();
    }

    public async Task<IReadOnlyList<IotTelemetryDay>> GetTelemetryAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        var rows = await PerDayAsync(TelemetryCollection, clientId, "recorded_at", fromUtc, toUtc, ["device_id", "asset_registration_id"], cancellationToken);
        return rows.Select(d => new IotTelemetryDay(
            Date(d, "_id.day")!.Value, Text(d, "_id.device_id"), Text(d, "_id.asset_registration_id"), d["count"].ToInt32(), Date(d, "last")!.Value)).ToList();
    }

    public async Task<IReadOnlyList<IotLocationDay>> GetLocationEventsAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        var rows = await PerDayAsync(LocationEventCollection, clientId, "event_time", fromUtc, toUtc, ["asset_id", "event_type"], cancellationToken);
        return rows.Select(d => new IotLocationDay(Date(d, "_id.day")!.Value, Text(d, "_id.asset_id"), Text(d, "_id.event_type"), d["count"].ToInt32())).ToList();
    }

    public async Task<IReadOnlyList<IotUtilization>> GetUtilizationAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, UtilizationCollection, Visible(clientId) & Between("date", fromUtc, toUtc),
            ["asset_registration_id", "asset_type", "site_name", "running_minutes", "idle_minutes"], cancellationToken);
        return rows.Select(d => new IotUtilization(
            Text(d, "asset_registration_id"), Text(d, "asset_type"), Text(d, "site_name"), Number(d, "running_minutes") ?? 0, Number(d, "idle_minutes") ?? 0)).ToList();
    }

    private async Task<List<IotHeardDay>> HeardAsync(string collection, string field, BsonArray ids, DateTime fromUtc, DateTime toUtc, CancellationToken ct)
    {
        // device_trigger = out marks the worker's own documents, not readings.
        var rows = await database.GetCollection<BsonDocument>(collection).Aggregate(new AggregateOptions { AllowDiskUse = true })
            .Match(Between("timestamp", fromUtc, toUtc) & F.In(field, ids) & F.Ne("device_trigger", "out"))
            .Group(new BsonDocument
            {
                { "_id", new BsonDocument { { "key", new BsonDocument("$toLower", "$" + field) }, { "day", Day("timestamp") } } },
                { "last", new BsonDocument("$max", "$timestamp") }
            })
            .ToListAsync(ct);
        return rows.Select(d => new IotHeardDay(Text(d, "_id.key")!, Date(d, "last")!.Value)).ToList();
    }

    /// <summary>Counts records per UTC day and key in Mongo, so the logs themselves are never loaded.</summary>
    private Task<List<BsonDocument>> PerDayAsync(
        string collection, string? clientId, string dateField, DateTime fromUtc, DateTime toUtc, string[] keys, CancellationToken ct)
    {
        var id = new BsonDocument("day", Day(dateField));
        foreach (var key in keys) id.Add(key, "$" + key);

        return database.GetCollection<BsonDocument>(collection).Aggregate(new AggregateOptions { AllowDiskUse = true })
            .Match(Visible(clientId) & Between(dateField, fromUtc, toUtc))
            .Group(new BsonDocument { { "_id", id }, { "count", new BsonDocument("$sum", 1) }, { "last", new BsonDocument("$max", "$" + dateField) } })
            .ToListAsync(ct);
    }

    private static BsonDocument Day(string field) => new("$dateTrunc", new BsonDocument { { "date", "$" + field }, { "unit", "day" } });
}
