using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.AuditCompliance.Domain.AssetAudit;

public static class AuditStatuses
{
    public const string Verified = "Verified";
    public const string Variance = "Variance";
    public const string NotFound = "Not Found";
    public const string NotChecked = "Not Checked";
    public const string NotApplicable = "Not Applicable";
    public static readonly string[] All = [Verified, Variance, NotFound, NotChecked, NotApplicable];
}

public static class ReconStatuses
{
    public const string Matched = "Matched";
    public const string Variance = "Variance";
    public const string NotFound = "Not Found";
    public const string FoundExtra = "Found (Not in System)";
    public static readonly string[] All = [Matched, Variance, NotFound, FoundExtra];
}

public static class ReconActions
{
    public const string UpdateSystem = "Update System";
    public const string CreateAsset = "Create New Asset";
    public const string MarkMissing = "Mark as Missing";
    public const string KeepAsIs = "Keep as Is";
    public static readonly string[] All = [UpdateSystem, CreateAsset, MarkMissing, KeepAsIs];
}

public static class ApprovalStatuses
{
    public const string Pending = "Pending";
    public const string Approved = "Approved";
    public const string Rework = "Rework";
    public const string Rejected = "Rejected";
    public static readonly string[] All = [Pending, Approved, Rework, Rejected];
}

public static class RegisterStates
{
    /// <summary>The Asset service is being called; set first, so the same change is never sent twice.</summary>
    public const string Applying = "Applying";
    public const string Applied = "Applied";
    public const string Failed = "Failed";

    /// <summary>Can't be done from here; the message says what to do in Assets.</summary>
    public const string Manual = "Manual";
}

/// <summary>One asset of a campaign, from physical verification through reconciliation to approval.</summary>
[BsonIgnoreExtraElements]
public sealed class CampaignAsset : VersionedEntity
{
    [BsonElement("campaign_id")] public string CampaignId { get; set; } = string.Empty;

    /// <summary>"R-0001" for an asset of the register, "F-0001" for one found that the register doesn't have.</summary>
    [BsonElement("key")] public string Key { get; set; } = string.Empty;

    /// <summary>Null for an asset that isn't in the register (yet).</summary>
    [BsonElement("asset_registration_id"), BsonIgnoreIfNull] public string? RegistrationId { get; set; }
    [BsonElement("asset_tag")] public string? AssetTag { get; set; }

    /// <summary>Barcode, QR, RFID and NFC values a scan may give.</summary>
    [BsonElement("scan_codes")] public List<string> ScanCodes { get; set; } = [];
    [BsonElement("name")] public string Name { get; set; } = string.Empty;
    [BsonElement("category")] public string? Category { get; set; }
    [BsonElement("asset_type")] public string? AssetType { get; set; }
    [BsonElement("serial")] public string? Serial { get; set; }
    [BsonElement("assigned_to")] public string? AssignedTo { get; set; }
    [BsonElement("assigned_to_user_id")] public string? AssignedToUserId { get; set; }
    [BsonElement("site_id")] public string? SiteId { get; set; }
    [BsonElement("site_name")] public string? SiteName { get; set; }

    /// <summary>What the register said when the asset joined the campaign, plus what reconciliation changed since.</summary>
    [BsonElement("system")] public SystemRecord? System { get; set; }

    [BsonElement("audit_status")] public string AuditStatus { get; set; } = AuditStatuses.NotChecked;
    [BsonElement("verified_on")] public DateTime? VerifiedOn { get; set; }
    [BsonElement("verified_by")] public string? VerifiedBy { get; set; }
    [BsonElement("remarks")] public string? Remarks { get; set; }
    [BsonElement("evidence")] public List<AuditEvidence> Evidence { get; set; } = [];
    [BsonElement("audit")] public AuditRecord? Audit { get; set; }

    /// <summary>Null until the asset is checked.</summary>
    [BsonElement("recon_status")] public string? ReconStatus { get; set; }
    [BsonElement("variance")] public string? Variance { get; set; }
    [BsonElement("resolution")] public string? Resolution { get; set; }
    [BsonElement("recon_remarks")] public string? ReconRemarks { get; set; }
    [BsonElement("reconciled_by")] public string? ReconciledBy { get; set; }
    [BsonElement("reconciled_on")] public DateTime? ReconciledOn { get; set; }

    /// <summary>What became of the change to the asset register; null when none was made.</summary>
    [BsonElement("register")] public RegisterUpdate? Register { get; set; }

    /// <summary>Null when there is nothing to approve.</summary>
    [BsonElement("approval_status")] public string? ApprovalStatus { get; set; }
    [BsonElement("proposed_action")] public string? ProposedAction { get; set; }
    [BsonElement("decided_by")] public string? DecidedBy { get; set; }
    [BsonElement("decided_on")] public DateTime? DecidedOn { get; set; }

    [BsonIgnore] public bool IsExtra => Key.StartsWith("F-", StringComparison.Ordinal);
}

public sealed class SystemRecord
{
    [BsonElement("qty")] public double Qty { get; set; } = 1;
    [BsonElement("location")] public string? Location { get; set; }
    [BsonElement("location_id")] public string? LocationId { get; set; }
    [BsonElement("condition")] public string? Condition { get; set; }
    [BsonElement("status")] public string? Status { get; set; }
    [BsonElement("owner")] public string? Owner { get; set; }
}

public sealed class AuditRecord
{
    [BsonElement("qty")] public double Qty { get; set; }
    [BsonElement("location")] public string? Location { get; set; }

    /// <summary>Set when the place is one the register knows; needed to update the register.</summary>
    [BsonElement("location_id")] public string? LocationId { get; set; }
    [BsonElement("condition")] public string? Condition { get; set; }
}

public sealed class RegisterUpdate
{
    [BsonElement("state")] public string State { get; set; } = string.Empty;
    [BsonElement("message")] public string? Message { get; set; }
    [BsonElement("at")] public DateTime At { get; set; }
}

/// <summary>A photo uploaded through the Media service.</summary>
public sealed class AuditEvidence
{
    [BsonElement("name")] public string Name { get; set; } = string.Empty;

    /// <summary>"tag", "asset" or "photo".</summary>
    [BsonElement("kind")] public string Kind { get; set; } = "photo";
    [BsonElement("url")] public string? Url { get; set; }
}
