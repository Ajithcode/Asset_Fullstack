using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IntegrationEngine.DataSync;

/// <summary>
/// A record a sync job keeps, once per key: its mapped data, a hash to tell changes, and versions. Inbound: as last
/// received (marked deleted when the system stopped listing it). Outbound: as handed in, with whether it was sent.
/// </summary>
public sealed class SyncRecord
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = null!;

    [BsonElement("client_id")]
    public string? ClientId { get; set; }

    [BsonElement("job_id")]
    public string JobId { get; set; } = null!;

    [BsonElement("job_code")]
    public string JobCode { get; set; } = null!;

    [BsonElement("key")]
    public string Key { get; set; } = null!;

    [BsonElement("data")]
    public BsonDocument Data { get; set; } = [];

    /// <summary>Hex SHA-256 of the data (keys sorted).</summary>
    [BsonElement("hash")]
    public string Hash { get; set; } = null!;

    [BsonElement("version")]
    public int Version { get; set; } = 1;

    [BsonElement("first_synced_at")]
    public DateTime FirstSyncedAt { get; set; }

    /// <summary>Last time the record came in (or was handed in), changed or not.</summary>
    [BsonElement("last_synced_at")]
    public DateTime LastSyncedAt { get; set; }

    [BsonElement("last_changed_at")]
    public DateTime LastChangedAt { get; set; }

    [BsonElement("last_run_number")]
    public string? LastRunNumber { get; set; }

    [BsonElement("deleted")]
    public bool Deleted { get; set; }

    [BsonElement("deleted_at")]
    public DateTime? DeletedAt { get; set; }

    /// <summary>Outbound only: <see cref="SyncOutboundStatus"/>.</summary>
    [BsonElement("outbound_status")]
    public string? OutboundStatus { get; set; }

    [BsonElement("outbound_attempts")]
    public int OutboundAttempts { get; set; }

    [BsonElement("outbound_error")]
    public string? OutboundError { get; set; }

    [BsonElement("sent_at")]
    public DateTime? SentAt { get; set; }

    /// <summary>The hash of the data last sent successfully.</summary>
    [BsonElement("sent_hash")]
    public string? SentHash { get; set; }
}

public static class SyncOutboundStatus
{
    public const string Pending = "Pending";
    public const string Sent = "Sent";
    public const string Failed = "Failed";

    public static readonly string[] All = [Pending, Sent, Failed];
}
