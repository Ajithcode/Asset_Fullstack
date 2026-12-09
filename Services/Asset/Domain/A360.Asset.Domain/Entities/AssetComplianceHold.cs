using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.Asset.Domain.Entities;

/// <summary>
/// A compliance restriction on an asset (asset_compliance_holds): while active, Movement &amp; Custody refuses the
/// blocked operations (check-out, reservation, movement; none listed: all of them). Released by hand with a reason,
/// or ends on its own at <see cref="Until"/>.
/// </summary>
[BsonIgnoreExtraElements]
public sealed class AssetComplianceHold : BaseEntity
{
    [BsonElement("hold_number")]
    public string HoldNumber { get; set; } = string.Empty;

    [BsonElement("asset_registration_id")]
    public string AssetRegistrationId { get; set; } = string.Empty;

    [BsonElement("asset_tag")]
    public string? AssetTag { get; set; }

    [BsonElement("asset_name")]
    public string? AssetName { get; set; }

    /// <summary>See <see cref="ComplianceHoldTypes"/>.</summary>
    [BsonElement("hold_type")]
    public string HoldType { get; set; } = ComplianceHoldTypes.Regulatory;

    [BsonElement("reason")]
    public string Reason { get; set; } = string.Empty;

    /// <summary>e.g. a regulator's notice number or an audit reference.</summary>
    [BsonElement("reference")]
    public string? Reference { get; set; }

    /// <summary>CheckOut, Reservation, Movement; empty: all.</summary>
    [BsonElement("blocked_operations")]
    public List<string> BlockedOperations { get; set; } = [];

    [BsonElement("from")]
    public DateTime From { get; set; }

    /// <summary>Open-ended when null.</summary>
    [BsonElement("until")]
    public DateTime? Until { get; set; }

    [BsonElement("active")]
    public bool Active { get; set; } = true;

    [BsonElement("released_at")]
    public DateTime? ReleasedAt { get; set; }

    [BsonElement("released_by")]
    public string? ReleasedBy { get; set; }

    [BsonElement("release_reason")]
    public string? ReleaseReason { get; set; }
}

public static class ComplianceHoldTypes
{
    public const string LegalHold = "Legal Hold";
    public const string Regulatory = "Regulatory";
    public const string Quarantine = "Quarantine";
    public const string Investigation = "Investigation";
    public const string AuditDiscrepancy = "Audit Discrepancy";

    public static readonly string[] All = [LegalHold, Regulatory, Quarantine, Investigation, AuditDiscrepancy];
}

public static class ComplianceHoldOperations
{
    public static readonly string[] All = ["CheckOut", "Reservation", "Movement"];
}
