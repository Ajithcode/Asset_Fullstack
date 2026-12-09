using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.MovementCustody.Domain.Entities;

/// <summary>
/// Something about an asset's movement or custody that needs a person: it left through an exit gate without an
/// approved movement, crossed a geofence, was lost by tracking, or was not found in an audit. Raised automatically
/// from other modules' signals; acknowledged and resolved (with a reason) by people. One open exception per
/// <see cref="DedupeKey"/>: the same signal again only counts another occurrence.
/// </summary>
[BsonIgnoreExtraElements]
public sealed class MovementCustodyException : BaseEntity
{
    [BsonElement("exception_number")]
    public string ExceptionNumber { get; set; } = string.Empty;

    [BsonElement("exception_type")]
    public string ExceptionType { get; set; } = string.Empty;

    [BsonElement("severity")]
    public string Severity { get; set; } = MovementCustodyExceptionSeverity.Medium;

    [BsonElement("asset_id")]
    public string AssetId { get; set; } = string.Empty;

    // Snapshot at detection time, as for other history records.
    [BsonElement("asset_code")]
    public string? AssetCode { get; set; }

    [BsonElement("asset_name")]
    public string? AssetName { get; set; }

    [BsonElement("title")]
    public string Title { get; set; } = string.Empty;

    [BsonElement("details")]
    public string? Details { get; set; }

    /// <summary>The module whose signal raised it, e.g. Tracking &amp; IoT, Audit &amp; Compliance.</summary>
    [BsonElement("source_module")]
    public string SourceModule { get; set; } = string.Empty;

    /// <summary>The signal: an IoT alert id, gateway / reader name, audit id.</summary>
    [BsonElement("source_reference")]
    public string? SourceReference { get; set; }

    [BsonElement("location")]
    public string? Location { get; set; }

    [BsonElement("detected_at")]
    public DateTime DetectedAt { get; set; }

    [BsonElement("last_detected_at")]
    public DateTime LastDetectedAt { get; set; }

    [BsonElement("occurrences")]
    public int Occurrences { get; set; } = 1;

    /// <summary>Open exceptions with the same key are one exception.</summary>
    [BsonElement("dedupe_key")]
    public string DedupeKey { get; set; } = string.Empty;

    /// <summary>True while Open or Acknowledged (unique per dedupe key).</summary>
    [BsonElement("active")]
    public bool Active { get; set; } = true;

    [BsonElement("related_movement_id")]
    public string? RelatedMovementId { get; set; }

    [BsonElement("related_custody_id")]
    public string? RelatedCustodyId { get; set; }

    [BsonElement("acknowledged_by")]
    public string? AcknowledgedBy { get; set; }

    [BsonElement("acknowledged_at")]
    public DateTime? AcknowledgedAt { get; set; }

    [BsonElement("resolved_by")]
    public string? ResolvedBy { get; set; }

    [BsonElement("resolved_at")]
    public DateTime? ResolvedAt { get; set; }

    [BsonElement("resolution")]
    public string? Resolution { get; set; }
}

public static class MovementCustodyExceptionStatus
{
    public const string Open = "Open";
    public const string Acknowledged = "Acknowledged";
    public const string Resolved = "Resolved";

    public static readonly string[] All = [Open, Acknowledged, Resolved];
}

public static class MovementCustodyExceptionType
{
    public const string UnauthorizedExit = "Unauthorized Exit";
    public const string GeofenceBreach = "Geofence Breach";
    public const string LocationLost = "Location Lost";
    public const string MissingAsset = "Missing Asset";

    public static readonly string[] All = [UnauthorizedExit, GeofenceBreach, LocationLost, MissingAsset];
}

public static class MovementCustodyExceptionSeverity
{
    public const string Low = "Low";
    public const string Medium = "Medium";
    public const string High = "High";
    public const string Critical = "Critical";
}
