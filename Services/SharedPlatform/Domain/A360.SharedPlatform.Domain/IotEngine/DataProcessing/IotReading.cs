using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IotEngine.DataProcessing;

/// <summary>
/// One processed message of a device: its values after checks and calibration, each with a quality. Kept for the
/// retention period (TTL on <see cref="ReceivedAt"/>). Unique per device and message id, so a message sent twice is kept once.
/// </summary>
public sealed class IotReading
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = null!;

    [BsonElement("client_id")]
    public string? ClientId { get; set; }

    [BsonElement("device_id")]
    public string DeviceId { get; set; } = null!;

    [BsonElement("device_number")]
    public string DeviceNumber { get; set; } = null!;

    [BsonElement("device_key")]
    public string DeviceKey { get; set; } = null!;

    [BsonElement("connection_id")]
    public string ConnectionId { get; set; } = null!;

    [BsonElement("asset_id")]
    public string? AssetId { get; set; }

    [BsonElement("message_id")]
    [BsonIgnoreIfNull]
    public string? MessageId { get; set; }

    [BsonElement("site_id")]
    [BsonIgnoreIfNull]
    public string? SiteId { get; set; }

    /// <summary>Of a message without an id: what it said, to recognise repeats.</summary>
    [BsonElement("content_hash")]
    [BsonIgnoreIfNull]
    public string? ContentHash { get; set; }

    /// <summary>When the device measured (its timestamp, or arrival when it sent none).</summary>
    [BsonElement("timestamp")]
    public DateTime Timestamp { get; set; }

    [BsonElement("received_at")]
    public DateTime ReceivedAt { get; set; }

    [BsonElement("values")]
    public List<IotReadingValue> Values { get; set; } = [];
}

public sealed class IotReadingValue
{
    [BsonElement("key")]
    public string Key { get; set; } = null!;

    [BsonElement("number")]
    [BsonIgnoreIfNull]
    public double? Number { get; set; }

    [BsonElement("flag")]
    [BsonIgnoreIfNull]
    public bool? Flag { get; set; }

    [BsonElement("text")]
    [BsonIgnoreIfNull]
    public string? Text { get; set; }

    /// <summary>The value as sent, when calibration or a type change altered it.</summary>
    [BsonElement("raw")]
    [BsonIgnoreIfNull]
    public string? Raw { get; set; }

    [BsonElement("unit")]
    [BsonIgnoreIfNull]
    public string? Unit { get; set; }

    /// <summary>See <see cref="IotQualities"/>.</summary>
    [BsonElement("quality")]
    public string Quality { get; set; } = IotQualities.Good;

    [BsonElement("note")]
    [BsonIgnoreIfNull]
    public string? Note { get; set; }
}

/// <summary>A message that could not be processed, kept a short while (TTL) so integrators can see why.</summary>
public sealed class IotRejectedMessage
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = null!;

    [BsonElement("client_id")]
    public string? ClientId { get; set; }

    [BsonElement("connection_id")]
    public string ConnectionId { get; set; } = null!;

    [BsonElement("connection_code")]
    public string ConnectionCode { get; set; } = null!;

    [BsonElement("device_key")]
    public string? DeviceKey { get; set; }

    [BsonElement("message_id")]
    public string? MessageId { get; set; }

    /// <summary>See <see cref="IotRejectionReasons"/>.</summary>
    [BsonElement("reason")]
    public string Reason { get; set; } = null!;

    [BsonElement("detail")]
    public string? Detail { get; set; }

    /// <summary>The message as received (JSON, cut at 4000 characters).</summary>
    [BsonElement("payload")]
    public string? Payload { get; set; }

    [BsonElement("received_at")]
    public DateTime ReceivedAt { get; set; }
}

public static class IotQualities
{
    public const string Good = "Good";

    /// <summary>A number outside the metric's valid range: kept, never used for events or latest values.</summary>
    public const string OutOfRange = "OutOfRange";

    /// <summary>Not the metric's type (e.g. text for a number), or an undeclared metric: kept as sent.</summary>
    public const string Invalid = "Invalid";

    public static readonly string[] All = [Good, OutOfRange, Invalid];
}

public static class IotRejectionReasons
{
    public const string UnknownDevice = "UnknownDevice";
    public const string DevicePending = "DevicePending";
    public const string DeviceInactive = "DeviceInactive";
    public const string InvalidMessage = "InvalidMessage";
    public const string FutureTimestamp = "FutureTimestamp";

    public static readonly string[] All = [UnknownDevice, DevicePending, DeviceInactive, InvalidMessage, FutureTimestamp];
}
