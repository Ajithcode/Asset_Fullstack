using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IotEngine.DeviceIntegration;

/// <summary>
/// A device known to the IoT Engine: the key it reports under on its connection, what it measures (metrics: unit, type,
/// valid range, calibration) and what it belongs to — an asset, a Tracking › IoT Devices record, or any module record.
/// Connectivity (Online / Offline) follows its messages: Offline once nothing arrived for <see cref="OfflineAfterMinutes"/>.
/// Status (BaseEntity): see <see cref="IotDeviceStatus"/>; only Active devices have their data processed.
/// </summary>
public sealed class IotDevice : BaseEntity
{
    [BsonElement("number")]
    public string Number { get; set; } = null!;

    /// <summary>The id the device reports in its messages; unique per connection (ignoring case).</summary>
    [BsonElement("device_key")]
    public string DeviceKey { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    /// <summary>e.g. Temperature Sensor, Vibration Sensor, Energy Meter, GPS Tracker.</summary>
    [BsonElement("device_type")]
    public string DeviceType { get; set; } = null!;

    [BsonElement("connection_id")]
    public string ConnectionId { get; set; } = null!;

    [BsonElement("connection_code")]
    public string ConnectionCode { get; set; } = null!;

    [BsonElement("manufacturer")]
    public string? Manufacturer { get; set; }

    [BsonElement("model")]
    public string? Model { get; set; }

    [BsonElement("serial_number")]
    public string? SerialNumber { get; set; }

    [BsonElement("firmware_version")]
    public string? FirmwareVersion { get; set; }

    /// <summary>Device id in Tracking › IoT Devices (e.g. VS-30018), when the device is managed there too.</summary>
    [BsonElement("tracking_device_id")]
    public string? TrackingDeviceId { get; set; }

    [BsonElement("asset_id")]
    public string? AssetId { get; set; }

    [BsonElement("asset_code")]
    public string? AssetCode { get; set; }

    [BsonElement("site_id")]
    public string? SiteId { get; set; }

    [BsonElement("site_name")]
    public string? SiteName { get; set; }

    /// <summary>How the device was added: <see cref="IotRegisteredVia"/>.</summary>
    [BsonElement("registered_via")]
    public string? RegisteredVia { get; set; }

    [BsonElement("location")]
    public string? Location { get; set; }

    /// <summary>A module record the device serves (e.g. Maintenance › Equipment 123).</summary>
    [BsonElement("source_module")]
    public string? SourceModule { get; set; }

    [BsonElement("record_type")]
    public string? RecordType { get; set; }

    [BsonElement("record_id")]
    public string? RecordId { get; set; }

    /// <summary>What the device measures. None: every value is kept as sent.</summary>
    [BsonElement("metrics")]
    public List<IotMetric> Metrics { get; set; } = [];

    /// <summary>With metrics declared, also keep values of metrics that aren't (as sent, no checks).</summary>
    [BsonElement("accept_undeclared_metrics")]
    public bool AcceptUndeclaredMetrics { get; set; }

    [BsonElement("offline_after_minutes")]
    public int OfflineAfterMinutes { get; set; } = 15;

    /// <summary>See <see cref="IotConnectivity"/>.</summary>
    [BsonElement("connectivity")]
    public string Connectivity { get; set; } = IotConnectivity.Never;

    [BsonElement("last_seen_at")]
    public DateTime? LastSeenAt { get; set; }

    /// <summary>When the device counts as Offline if nothing else arrives (last seen + <see cref="OfflineAfterMinutes"/>).</summary>
    [BsonElement("offline_due_at")]
    public DateTime? OfflineDueAt { get; set; }

    [BsonElement("went_offline_at")]
    public DateTime? WentOfflineAt { get; set; }

    /// <summary>The newest good value of each metric, by metric key.</summary>
    [BsonElement("last_values")]
    public Dictionary<string, IotLatestValue> LastValues { get; set; } = [];

    [BsonElement("messages_received")]
    public long MessagesReceived { get; set; }
}

/// <summary>One measurement of a device. Numbers are stored as <c>raw × Scale + Offset</c>, rounded to <see cref="Decimals"/>.</summary>
public sealed class IotMetric
{
    /// <summary>The key in the device's message, e.g. temperature (letters, digits, '_' or '-').</summary>
    [BsonElement("key")]
    public string Key { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("unit")]
    public string? Unit { get; set; }

    /// <summary>See <see cref="IotDataTypes"/>.</summary>
    [BsonElement("data_type")]
    public string DataType { get; set; } = IotDataTypes.Number;

    /// <summary>Values outside [MinValid, MaxValid] (after calibration) are kept as OutOfRange and never trigger events.</summary>
    [BsonElement("min_valid")]
    public double? MinValid { get; set; }

    [BsonElement("max_valid")]
    public double? MaxValid { get; set; }

    [BsonElement("scale")]
    public double Scale { get; set; } = 1;

    [BsonElement("offset")]
    public double Offset { get; set; }

    [BsonElement("decimals")]
    public int? Decimals { get; set; }
}

public sealed class IotLatestValue
{
    [BsonElement("number")]
    public double? Number { get; set; }

    [BsonElement("flag")]
    public bool? Flag { get; set; }

    [BsonElement("text")]
    public string? Text { get; set; }

    [BsonElement("unit")]
    public string? Unit { get; set; }

    /// <summary>When the device measured it.</summary>
    [BsonElement("at")]
    public DateTime At { get; set; }
}

public static class IotRegisteredVia
{
    public const string Registry = "Device Registry";
    public const string Onboarding = "Onboarding";
    public const string AutoRegistered = "Auto-registered";
}

public static class IotDeviceStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    /// <summary>Registered by its connection on first contact; its messages are set aside until someone approves it.</summary>
    public const string Pending = "Pending";

    public const string Decommissioned = "Decommissioned";

    public static readonly string[] All = [Active, Inactive, Pending, Decommissioned];
}

public static class IotConnectivity
{
    public const string Never = "Never";
    public const string Online = "Online";
    public const string Offline = "Offline";

    public static readonly string[] All = [Never, Online, Offline];
}

public static class IotDataTypes
{
    public const string Number = "Number";
    public const string Boolean = "Boolean";
    public const string Text = "Text";

    public static readonly string[] All = [Number, Boolean, Text];
}
