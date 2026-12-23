using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IotEngine.DeviceIntegration;

/// <summary>
/// Data Mapping: one row of an integration's table. <see cref="SourceField"/> is a path in the device's own payload
/// (payload.temp_c, rx_metadata[0].rssi); <see cref="PlatformField"/> is where it lands (Telemetry.Temperature (°C),
/// Device.Battery (%), Asset.Serial Number, Telemetry.Timestamp, People360.Employee ID); <see cref="Transform"/> converts it on the way.
/// </summary>
public sealed class IotFieldMapping
{
    /// <summary>Short id, so a row can be changed or removed on its own.</summary>
    [BsonElement("id")]
    public string Id { get; set; } = null!;

    [BsonElement("source_field")]
    public string SourceField { get; set; } = null!;

    [BsonElement("platform_field")]
    public string PlatformField { get; set; } = null!;

    /// <summary>See <see cref="IotTransforms"/>.</summary>
    [BsonElement("transform")]
    public string Transform { get; set; } = IotTransforms.None;

    [BsonElement("options")]
    public IotTransformOptions? Options { get; set; }
}

/// <summary>Settings of a transform: mV → % (MinMillivolts / MaxMillivolts), Scale (Factor / Offset), Lookup (Table, Default), decimals.</summary>
public sealed class IotTransformOptions
{
    [BsonElement("min_millivolts")]
    public double? MinMillivolts { get; set; }

    [BsonElement("max_millivolts")]
    public double? MaxMillivolts { get; set; }

    [BsonElement("factor")]
    public double? Factor { get; set; }

    [BsonElement("offset")]
    public double? Offset { get; set; }

    [BsonElement("decimals")]
    public int? Decimals { get; set; }

    /// <summary>Lookup: value sent → value kept (ignoring case). With none, People360.Employee ID is looked up in the employee master.</summary>
    [BsonElement("table")]
    public Dictionary<string, string>? Table { get; set; }

    /// <summary>Lookup: kept when the value isn't in the table; none: the value is dropped with a warning.</summary>
    [BsonElement("default")]
    public string? Default { get; set; }
}

public static class IotTransforms
{
    public const string None = "None";
    public const string MillivoltsToPercent = "mV → %";
    public const string Uppercase = "Uppercase";
    public const string Lowercase = "Lowercase";
    public const string Trim = "Trim";
    public const string EpochToIso = "Epoch → ISO 8601";
    public const string Lookup = "Lookup";
    public const string Scale = "Scale";
    public const string FahrenheitToCelsius = "°F → °C";
    public const string Boolean = "Boolean";

    /// <summary>Rounded to Options.Decimals places (2 when not given).</summary>
    public const string Round = "Round";

    public static readonly string[] All = [None, MillivoltsToPercent, Uppercase, Lowercase, Trim, EpochToIso, Lookup, Scale, FahrenheitToCelsius, Boolean, Round];
}

/// <summary>Integration Logs: what happened on an integration (set-up changes, onboarding, batches with problems). Kept a while (TTL).</summary>
public sealed class IotIntegrationLog
{
    [BsonId]
    [BsonRepresentation(MongoDB.Bson.BsonType.ObjectId)]
    public string Id { get; set; } = null!;

    [BsonElement("client_id")]
    public string? ClientId { get; set; }

    [BsonElement("connection_id")]
    public string? ConnectionId { get; set; }

    [BsonElement("connection_code")]
    public string? ConnectionCode { get; set; }

    [BsonElement("device_id")]
    public string? DeviceId { get; set; }

    [BsonElement("device_number")]
    public string? DeviceNumber { get; set; }

    /// <summary>See <see cref="IotLogKinds"/>.</summary>
    [BsonElement("kind")]
    public string Kind { get; set; } = null!;

    /// <summary>See <see cref="IotLogLevels"/>.</summary>
    [BsonElement("level")]
    public string Level { get; set; } = IotLogLevels.Info;

    [BsonElement("message")]
    public string Message { get; set; } = null!;

    [BsonElement("detail")]
    public string? Detail { get; set; }

    [BsonElement("received")]
    public int? Received { get; set; }

    [BsonElement("accepted")]
    public int? Accepted { get; set; }

    [BsonElement("rejected")]
    public int? Rejected { get; set; }

    [BsonElement("actor")]
    public string? Actor { get; set; }

    [BsonElement("at")]
    public DateTime At { get; set; }
}

public static class IotLogKinds
{
    public const string Integration = "Integration";
    public const string Device = "Device";
    public const string Onboarding = "Onboarding";
    public const string Mapping = "Data Mapping";
    public const string Ingest = "Ingest";
    public const string Settings = "Settings";

    public static readonly string[] All = [Integration, Device, Onboarding, Mapping, Ingest, Settings];
}

public static class IotLogLevels
{
    public const string Info = "Info";
    public const string Warning = "Warning";
    public const string Error = "Error";

    public static readonly string[] All = [Info, Warning, Error];
}

/// <summary>IoT Engine › Settings of one client: defaults for onboarding, the health target and logging. One per client.</summary>
public sealed class IotClientSettings : BaseEntity
{
    /// <summary>Silence after which a new device counts as Offline; none: the service default.</summary>
    [BsonElement("default_offline_after_minutes")]
    public int? DefaultOfflineAfterMinutes { get; set; }

    [BsonElement("default_site_id")]
    public string? DefaultSiteId { get; set; }

    [BsonElement("default_site_name")]
    public string? DefaultSiteName { get; set; }

    [BsonElement("default_device_type")]
    public string? DefaultDeviceType { get; set; }

    /// <summary>Onboarded devices wait as Pending until approved (otherwise they are Active at once).</summary>
    [BsonElement("onboard_as_pending")]
    public bool OnboardAsPending { get; set; }

    /// <summary>An onboarded device declares the metrics of its integration's data mapping (names and units).</summary>
    [BsonElement("metrics_from_mapping")]
    public bool MetricsFromMapping { get; set; } = true;

    /// <summary>Integration Health below this (%) shows as degraded.</summary>
    [BsonElement("health_target_percent")]
    public double HealthTargetPercent { get; set; } = 98;

    /// <summary>Share of an integration's devices offline (%) above which it shows as degraded.</summary>
    [BsonElement("offline_warning_percent")]
    public double OfflineWarningPercent { get; set; } = 10;

    /// <summary>Write a log entry for each batch with rejected messages or newly registered devices.</summary>
    [BsonElement("log_ingest_warnings")]
    public bool LogIngestWarnings { get; set; } = true;

    /// <summary>Seconds between a device's messages; with <see cref="MissedHeartbeats"/> it gives the default offline limit.</summary>
    [BsonElement("heartbeat_seconds")]
    [BsonIgnoreIfNull]
    public int? HeartbeatSeconds { get; set; }

    [BsonElement("missed_heartbeats")]
    [BsonIgnoreIfNull]
    public int? MissedHeartbeats { get; set; }

    /// <summary>Messages set aside because their device was unknown or pending are processed once it is registered or approved.</summary>
    [BsonElement("auto_retry")]
    public bool AutoRetry { get; set; }

    /// <summary>Device messages are refused unless they came over HTTPS.</summary>
    [BsonElement("require_tls")]
    public bool RequireTls { get; set; }

    /// <summary>The least important entry Integration Logs keep: Info (all), Warning or Error.</summary>
    [BsonElement("log_level")]
    public string LogLevel { get; set; } = IotLogLevels.Info;

    /// <summary>Data Processing screen.</summary>
    [BsonElement("processing")]
    public IotProcessingSettings Processing { get; set; } = new();

    /// <summary>Event Management screen.</summary>
    [BsonElement("events")]
    public IotEventSettings Events { get; set; } = new();
}
