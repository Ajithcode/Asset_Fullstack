using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IotEngine.DeviceIntegration;

/// <summary>
/// A way devices reach the platform: a gateway, network server or device fleet that pushes messages to
/// /api/iot-engine/ingest with its own key. Only the key's SHA-256 hash is kept; the key itself is shown once, when it is
/// issued or rotated. The protocol says how the devices talk upstream (MQTT, LoRaWAN, OPC UA, …); the bridge in front of
/// them posts JSON over HTTPS. Status (BaseEntity): Active or Inactive (<see cref="IotConnectionStatus"/>).
/// </summary>
public sealed class IotConnection : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>See <see cref="IotProtocols"/>.</summary>
    [BsonElement("protocol")]
    public string Protocol { get; set; } = IotProtocols.Http;

    /// <summary>Hex SHA-256 of the ingest key (unique).</summary>
    [BsonElement("key_hash")]
    public string KeyHash { get; set; } = null!;

    /// <summary>The key's first characters, to tell keys apart on screen.</summary>
    [BsonElement("key_prefix")]
    public string KeyPrefix { get; set; } = null!;

    [BsonElement("key_issued_at")]
    public DateTime KeyIssuedAt { get; set; }

    /// <summary>A message from a device nobody registered adds it as Pending (its data waits for approval); otherwise it is rejected.</summary>
    [BsonElement("auto_register")]
    public bool AutoRegister { get; set; }

    /// <summary>Device type given to devices this connection registers by itself.</summary>
    [BsonElement("default_device_type")]
    public string? DefaultDeviceType { get; set; }

    [BsonElement("site_id")]
    public string? SiteId { get; set; }

    [BsonElement("site_name")]
    [BsonIgnoreIfNull]
    public string? SiteName { get; set; }

    [BsonElement("manufacturer")]
    [BsonIgnoreIfNull]
    public string? Manufacturer { get; set; }

    /// <summary>How often the bridge sends: see <see cref="IotSyncModes"/>.</summary>
    [BsonElement("sync_mode")]
    [BsonIgnoreIfNull]
    public string? SyncMode { get; set; }

    /// <summary>How many devices are planned on it, to compare with those registered.</summary>
    [BsonElement("planned_devices")]
    [BsonIgnoreIfNull]
    public int? PlannedDevices { get; set; }

    [BsonElement("last_message_at")]
    public DateTime? LastMessageAt { get; set; }

    [BsonElement("messages_accepted")]
    public long MessagesAccepted { get; set; }

    [BsonElement("messages_rejected")]
    public long MessagesRejected { get; set; }

    /// <summary>Data Mapping: how this integration's own payloads (sent to /api/iot-engine/ingest/raw) become device readings.</summary>
    [BsonElement("mappings")]
    public List<IotFieldMapping> Mappings { get; set; } = [];

    /// <summary>The connector template the mapping started from, if any.</summary>
    [BsonElement("connector")]
    public string? Connector { get; set; }

    [BsonElement("mappings_updated_at")]
    public DateTime? MappingsUpdatedAt { get; set; }

    [BsonElement("mappings_updated_by")]
    public string? MappingsUpdatedBy { get; set; }
}

public static class IotConnectionStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];
}

public static class IotProtocols
{
    public const string Http = "HTTP";
    public const string Mqtt = "MQTT";
    public const string LoRaWan = "LoRaWAN";
    public const string OpcUa = "OPC UA";
    public const string Modbus = "Modbus";
    public const string ModbusTcp = "Modbus TCP";
    public const string ModbusRtu = "Modbus RTU";
    public const string Onvif = "ONVIF / RTSP";
    public const string Osdp = "OSDP / Wiegand";
    public const string BacNet = "BACnet/IP";
    public const string Snmp = "SNMP";
    public const string Ble = "BLE";
    public const string Other = "Other";

    public static readonly string[] All = [Http, Mqtt, LoRaWan, OpcUa, Modbus, ModbusTcp, ModbusRtu, Ble, Onvif, Osdp, BacNet, Snmp, Other];
}

/// <summary>How an integration's bridge sends its data; the minutes are how long it may be silent before that is worth a look.</summary>
public static class IotSyncModes
{
    public const string Push = "Real-time (Push)";
    public const string Every1Minute = "Polling (1 min)";
    public const string Every5Minutes = "Polling (5 min)";
    public const string Hourly = "Batch (Hourly)";

    public static readonly string[] All = [Push, Every1Minute, Every5Minutes, Hourly];

    public static int QuietMinutes(string? mode) => mode switch { Every1Minute => 5, Every5Minutes => 15, Hourly => 120, _ => 60 };
}
