using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.MovementCustody.Domain.Entities;

/// <summary>
/// A physical verification campaign (Asset Verification › Schedule Verification Campaign): a site, optionally some
/// of its zones, checked with the chosen scan methods between two dates by one owner. The site, zones and owner are
/// checked against Master Data and Administration when saved; their names are kept as a snapshot. The status is
/// BaseEntity.Status (see <see cref="VerificationCampaignStatus"/>).
/// </summary>
[BsonIgnoreExtraElements]
public sealed class VerificationCampaign : BaseEntity
{
    // e.g. "PV-2026-0036": the count restarts every year.
    [BsonElement("campaign_number")]
    public string CampaignNumber { get; set; } = string.Empty;

    [BsonElement("campaign_name")]
    public string CampaignName { get; set; } = string.Empty;

    // master_sites _id.
    [BsonElement("site_id")]
    public string SiteId { get; set; } = string.Empty;

    [BsonElement("site_code")]
    public string? SiteCode { get; set; }

    [BsonElement("site_name")]
    public string SiteName { get; set; } = string.Empty;

    // Cycle Count, Full Audit, Spot Check... (see VerificationScopes).
    [BsonElement("scope")]
    public string Scope { get; set; } = string.Empty;

    // The zones to verify; empty means the whole site.
    [BsonElement("zones")]
    public List<VerificationZone> Zones { get; set; } = [];

    // Barcode, RFID, BLE, Manual (see VerificationScanMethods).
    [BsonElement("scan_methods")]
    public List<string> ScanMethods { get; set; } = [];

    // Dates only (midnight UTC); the campaign runs to the end of EndDate.
    [BsonElement("start_date")]
    public DateTime StartDate { get; set; }

    [BsonElement("end_date")]
    public DateTime EndDate { get; set; }

    [BsonElement("owner")]
    public VerificationOwner Owner { get; set; } = new();

    [BsonElement("notes")]
    public string? Notes { get; set; }

    // Registered assets in the site / zones (Assets module), counted when the campaign was last saved.
    [BsonElement("expected_assets")]
    public int ExpectedAssets { get; set; }

    [BsonElement("expected_counted_at")]
    public DateTime? ExpectedCountedAt { get; set; }

    // Filled while the campaign runs (scans).
    [BsonElement("verified_assets")]
    public int VerifiedAssets { get; set; }

    [BsonElement("missing_assets")]
    public int MissingAssets { get; set; }

    [BsonElement("unexpected_assets")]
    public int UnexpectedAssets { get; set; }

    [BsonElement("started_at")]
    public DateTime? StartedAt { get; set; }

    [BsonElement("completed_at")]
    public DateTime? CompletedAt { get; set; }

    [BsonElement("cancelled_at")]
    public DateTime? CancelledAt { get; set; }

    [BsonElement("cancel_reason")]
    public string? CancelReason { get; set; }
}

/// <summary>A zone of the campaign's site (master_zones), with the assets registered there when last counted.</summary>
public sealed class VerificationZone
{
    [BsonElement("zone_id")]
    public string ZoneId { get; set; } = string.Empty;

    [BsonElement("zone_code")]
    public string? ZoneCode { get; set; }

    [BsonElement("zone_name")]
    public string ZoneName { get; set; } = string.Empty;

    [BsonElement("expected_assets")]
    public int ExpectedAssets { get; set; }
}

/// <summary>The person running the campaign (Administration › User Management).</summary>
public sealed class VerificationOwner
{
    // user_management_users user_id (or _id when the user has none).
    [BsonElement("user_id")]
    public string UserId { get; set; } = string.Empty;

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("department")]
    public string? Department { get; set; }

    [BsonElement("email")]
    public string? Email { get; set; }
}

public static class VerificationCampaignStatus
{
    public const string Planned = "Planned";
    public const string InProgress = "In Progress";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";

    public static readonly IReadOnlyList<string> All = [Planned, InProgress, Completed, Cancelled];

    /// <summary>Planned and in-progress campaigns hold their zones: another campaign may not cover them at the same time.</summary>
    public static readonly IReadOnlyList<string> Active = [Planned, InProgress];

    public static bool IsClosed(string? status) => status is Completed or Cancelled;
}

public static class VerificationScopes
{
    public const string CycleCount = "Cycle Count";
    public const string FullAudit = "Full Audit";
    public const string SpotCheck = "Spot Check";
    public const string Reconciliation = "Reconciliation";

    public static readonly IReadOnlyList<string> All = [CycleCount, FullAudit, SpotCheck, Reconciliation];
}

public static class VerificationScanMethods
{
    public const string Barcode = "Barcode";
    public const string Rfid = "RFID";
    public const string Ble = "BLE";
    public const string Manual = "Manual";

    public static readonly IReadOnlyList<string> All = [Barcode, Rfid, Ble, Manual];
}
