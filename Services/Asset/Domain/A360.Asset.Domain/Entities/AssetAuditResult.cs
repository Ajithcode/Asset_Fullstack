using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.Asset.Domain.Entities;

/// <summary>
/// What an auditor found for one asset in one audit (asset_audit_results). Recording the asset again in the same audit
/// replaces the result. Movement &amp; Custody reads these: Found / Misplaced / Damaged set the asset's verified location,
/// Missing opens a missing-asset exception.
/// </summary>
[BsonIgnoreExtraElements]
public sealed class AssetAuditResult : BaseEntity
{
    [BsonElement("audit_id")]
    public string AuditId { get; set; } = string.Empty;

    [BsonElement("audit_reference")]
    public string AuditReference { get; set; } = string.Empty;

    [BsonElement("asset_registration_id")]
    public string AssetRegistrationId { get; set; } = string.Empty;

    [BsonElement("asset_tag")]
    public string? AssetTag { get; set; }

    [BsonElement("asset_name")]
    public string? AssetName { get; set; }

    /// <summary>See <see cref="AssetAuditResultTypes"/>.</summary>
    [BsonElement("result")]
    public string Result { get; set; } = AssetAuditResultTypes.Found;

    /// <summary>Where the register said the asset is, when the audit was planned.</summary>
    [BsonElement("expected_location")]
    public string? ExpectedLocation { get; set; }

    /// <summary>Where the auditor saw it (not set for Missing).</summary>
    [BsonElement("verified_location")]
    public string? VerifiedLocation { get; set; }

    [BsonElement("verified_location_id")]
    public string? VerifiedLocationId { get; set; }

    /// <summary>The tag / barcode read, when scanned.</summary>
    [BsonElement("scanned_tag")]
    public string? ScannedTag { get; set; }

    /// <summary>Manual, Barcode, QR Code, RFID Handheld, NFC.</summary>
    [BsonElement("verification_method")]
    public string? VerificationMethod { get; set; }

    [BsonElement("condition")]
    public string? Condition { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    [BsonElement("photo_url")]
    public string? PhotoUrl { get; set; }

    [BsonElement("verified_by")]
    public string? VerifiedBy { get; set; }

    /// <summary>When the auditor checked the asset.</summary>
    [BsonElement("verified_at")]
    public DateTime VerifiedAt { get; set; }

    /// <summary>When this result was (last) saved; other modules read new results by it.</summary>
    [BsonElement("recorded_at")]
    public DateTime RecordedAt { get; set; }
}

public static class AssetAuditResultTypes
{
    public const string Found = "Found";
    public const string Missing = "Missing";

    /// <summary>Found, but not where the register says.</summary>
    public const string Misplaced = "Misplaced";

    /// <summary>Found, but damaged.</summary>
    public const string Damaged = "Damaged";

    public static readonly string[] All = [Found, Missing, Misplaced, Damaged];

    public static bool IsDiscrepancy(string result) => result != Found;
}
