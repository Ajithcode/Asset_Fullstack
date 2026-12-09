using MongoDB.Bson.Serialization.Attributes;

namespace A360.MovementCustody.Domain.Entities;

/// <summary>
/// The latest known location of one asset (Current Location screen), one document per asset keyed by the asset's
/// _id. Tracking fields are kept up to date by the current location worker from tag readings; Verified fields
/// are set by a person (manual update or handheld scan). The two are kept apart: the screen shows whichever is
/// newer, and a device reading never overwrites what a person verified, or the other way round.
/// </summary>
[BsonIgnoreExtraElements]
public sealed class AssetCurrentLocation
{
    // The asset's AssetRegistration _id.
    [BsonId]
    public string AssetId { get; set; } = string.Empty;

    // ---- Observed by tracking (Tracking & IoT readings) ----

    [BsonElement("tag_id")]
    public string? TagId { get; set; }

    // e.g. BLE, Passive RFID.
    [BsonElement("technology")]
    public string? Technology { get; set; }

    [BsonElement("gateway_id")]
    public string? GatewayId { get; set; }

    [BsonElement("gateway_name")]
    public string? GatewayName { get; set; }

    [BsonElement("floor_plan_id")]
    public string? FloorPlanId { get; set; }

    [BsonElement("floor_name")]
    public string? FloorName { get; set; }

    [BsonElement("zone_id")]
    public string? ZoneId { get; set; }

    [BsonElement("zone_name")]
    public string? ZoneName { get; set; }

    // e.g. "Plant A › Shop Floor › Line-02"; the gateway id when the gateway is not plotted.
    [BsonElement("location_path")]
    public string? LocationPath { get; set; }

    // Position of the gateway that heard the asset, percent of the floor plan. Zone level, not an exact fix.
    [BsonElement("x")]
    public double? X { get; set; }

    [BsonElement("y")]
    public double? Y { get; set; }

    [BsonElement("rssi")]
    public double? Rssi { get; set; }

    [BsonElement("battery")]
    public double? Battery { get; set; }

    /// <summary>What the device reported with its last reading ("online", ...).</summary>
    [BsonElement("device_status")]
    public string? DeviceStatus { get; set; }

    /// <summary>Where the reading came from: Gateway, RFID Read.</summary>
    [BsonElement("source")]
    public string? Source { get; set; }

    // GPS fix of the last reading that had one; speed from the last two fixes.
    [BsonElement("latitude")]
    public double? Latitude { get; set; }

    [BsonElement("longitude")]
    public double? Longitude { get; set; }

    [BsonElement("fix_at")]
    public DateTime? FixAt { get; set; }

    [BsonElement("speed_kmh")]
    public double? SpeedKmh { get; set; }

    [BsonElement("first_seen_at")]
    public DateTime? FirstSeenAt { get; set; }

    [BsonElement("last_seen_at")]
    public DateTime? LastSeenAt { get; set; }

    // zone:{id} or gw:{gateway}; when it changes, the previous place is kept below.
    [BsonElement("place_key")]
    public string? PlaceKey { get; set; }

    // When the asset arrived in its current place.
    [BsonElement("place_since")]
    public DateTime? PlaceSince { get; set; }

    [BsonElement("previous_location_path")]
    public string? PreviousLocationPath { get; set; }

    // Last reading in the previous place.
    [BsonElement("previous_left_at")]
    public DateTime? PreviousLeftAt { get; set; }

    // ---- Verified by a person ----

    [BsonElement("verified_location")]
    public string? VerifiedLocation { get; set; }

    [BsonElement("verified_location_id")]
    public string? VerifiedLocationId { get; set; }

    // Manual, Barcode, QR Code, RFID Handheld.
    [BsonElement("verification_method")]
    public string? VerificationMethod { get; set; }

    [BsonElement("verified_by")]
    public string? VerifiedBy { get; set; }

    [BsonElement("verified_at")]
    public DateTime? VerifiedAt { get; set; }

    [BsonElement("verification_remarks")]
    public string? VerificationRemarks { get; set; }

    [BsonElement("client_id")]
    public string? ClientId { get; set; }

    [BsonElement("updated_at")]
    public DateTime UpdatedAt { get; set; }
}

public static class LocationVerificationMethods
{
    public static readonly string[] All = ["Manual", "Barcode", "QR Code", "RFID Handheld", "NFC"];
}
