namespace A360.Dashboard.Repository.IotTracking;

// Read-only views of records the Tracking service and the network worker own in the shared Asset360 database.

/// <summary>A tag of Tag Management linked to an asset; AssetId is a registration id or an asset tag.</summary>
public sealed record IotTag(
    string TagId, string? Value, string? Technology, string AssetId, DateTime? AssignedAt, DateTime? LastSeenAt, double? Battery, double? Signal, string? Firmware);

public sealed record IotDevice(
    string Id, string DeviceId, string? Name, string? Type, string? Model, string? AssetId, string? SiteId, string? SiteName,
    string? Firmware, DateTime? LastSeenAt, double? Battery, DateTime? CreatedAt);

/// <summary>The latest firmware recorded for a device model.</summary>
public sealed record IotFirmware(string Model, string LatestVersion);

public sealed record IotSensor(
    string Id, string? SensorId, string? Name, string? Type, string? Parameter, string? Unit, string? DeviceId, string? AssetId, string? SiteId, string? SiteName,
    string? Status, double? LiveReading, double? LowAlarm, double? HighAlarm);

public sealed record IotAlertRecord(
    string Id, string? AlertId, DateTime RaisedAt, string? AssetId, string? AssetName, string? DeviceId, string? SiteId, string? SiteName,
    string? EventType, string? Severity, string? Status, string? Message);

/// <summary>When a tag or device (lower case) was last heard on one UTC day.</summary>
public sealed record IotHeardDay(string Key, DateTime LastAt);

/// <summary>The telemetry readings of one device and asset on one UTC day.</summary>
public sealed record IotTelemetryDay(DateTime Day, string? DeviceId, string? AssetId, int Count, DateTime LastAt);

public sealed record IotLocationDay(DateTime Day, string? AssetId, string? EventType, int Count);

public sealed record IotUtilization(string? AssetId, string? AssetType, string? SiteName, double RunningMinutes, double IdleMinutes);
