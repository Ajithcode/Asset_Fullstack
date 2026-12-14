using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.MovementCustody.Domain.Entities;

/// <summary>
/// One period during which an asset was in someone's custody: checked out to a custodian, then returned.
/// The records of an asset, oldest first, are its chain of custody. Handing an asset over to another custodian
/// closes the current record and opens a new one linked to it. The status is BaseEntity.Status
/// (see <see cref="CustodyStatus"/>); "Overdue" is worked out when read, from ExpectedReturnDate.
/// </summary>
[BsonIgnoreExtraElements]
public sealed class CustodyRecord : BaseEntity
{
    // e.g. "CUS-000034".
    [BsonElement("custody_number")]
    public string CustodyNumber { get; set; } = string.Empty;

    [BsonElement("asset_id")]
    public string AssetId { get; set; } = string.Empty;

    [BsonElement("asset_tag")]
    public string? AssetTag { get; set; }

    [BsonElement("asset_name")]
    public string? AssetName { get; set; }

    [BsonElement("custodian")]
    public Custodian Custodian { get; set; } = new();

    // e.g. "Permanent", "Temporary", "Field Use".
    [BsonElement("custody_type")]
    public string? CustodyType { get; set; }

    [BsonElement("purpose")]
    public string? Purpose { get; set; }

    [BsonElement("checked_out_by")]
    public string? CheckedOutBy { get; set; }

    [BsonElement("checked_out_at")]
    public DateTime CheckedOutAt { get; set; }

    [BsonElement("condition_out")]
    public string? ConditionOut { get; set; }

    // Null when open ended.
    [BsonElement("expected_return_date")]
    public DateTime? ExpectedReturnDate { get; set; }

    // The custodian confirmed they received the asset.
    [BsonElement("acknowledged")]
    public bool Acknowledged { get; set; }

    [BsonElement("acknowledged_at")]
    public DateTime? AcknowledgedAt { get; set; }

    [BsonElement("returned_to")]
    public string? ReturnedTo { get; set; }

    [BsonElement("returned_at")]
    public DateTime? ReturnedAt { get; set; }

    [BsonElement("condition_in")]
    public string? ConditionIn { get; set; }

    [BsonElement("return_remarks")]
    public string? ReturnRemarks { get; set; }

    // Set on a record opened by a handover: the record it replaced.
    [BsonElement("previous_custody_id")]
    public string? PreviousCustodyId { get; set; }

    // Set on a record closed by a handover: the record that replaced it.
    [BsonElement("next_custody_id")]
    public string? NextCustodyId { get; set; }

    // The movement this custody belongs to, if any.
    [BsonElement("asset_movement_id")]
    public string? AssetMovementId { get; set; }

    // Set when the record was opened by a check-out (Check-Out / Check-In screen); that check-out then manages it:
    // its check-in returns the record and its extensions move ExpectedReturnDate.
    [BsonElement("check_out_id")]
    public string? CheckOutId { get; set; }

    [BsonElement("check_out_number")]
    public string? CheckOutNumber { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    // Each Extend Custody, oldest first; ExpectedReturnDate holds the latest date.
    [BsonElement("extensions")]
    public List<CustodyExtension> Extensions { get; set; } = [];

    // Why custody was released (Release Custody) without the asset being checked back in.
    [BsonElement("release_reason")]
    public string? ReleaseReason { get; set; }

    // Signatures and condition photos captured at the handover (Custody Compliance CR-04).
    [BsonElement("handover_evidence")]
    public HandoverEvidence? HandoverEvidence { get; set; }

    // Second custodian of a high-value asset (Custody Compliance CR-05).
    [BsonElement("secondary_custodian")]
    public Custodian? SecondaryCustodian { get; set; }

    // Periodic re-confirmations of possession and condition, oldest first (Custody Compliance CR-06).
    [BsonElement("confirmations")]
    public List<CustodyConfirmation> Confirmations { get; set; } = [];

    [BsonElement("last_confirmed_at")]
    public DateTime? LastConfirmedAt { get; set; }
}

/// <summary>Proof of a handover: both signatures and at least one condition photo (Media service URLs).</summary>
public sealed class HandoverEvidence
{
    [BsonElement("sender_signature_url")]
    public string? SenderSignatureUrl { get; set; }

    [BsonElement("receiver_signature_url")]
    public string? ReceiverSignatureUrl { get; set; }

    [BsonElement("photo_urls")]
    public List<string> PhotoUrls { get; set; } = [];

    // Web, Mobile or Field Device.
    [BsonElement("source")]
    public string? Source { get; set; }

    [BsonElement("captured_by")]
    public string? CapturedBy { get; set; }

    [BsonElement("captured_at")]
    public DateTime? CapturedAt { get; set; }

    public bool IsComplete =>
        !string.IsNullOrWhiteSpace(SenderSignatureUrl) && !string.IsNullOrWhiteSpace(ReceiverSignatureUrl) && PhotoUrls.Count > 0;
}

/// <summary>The custodian re-confirmed they hold the asset, and in what condition.</summary>
public sealed class CustodyConfirmation
{
    [BsonElement("confirmed_at")]
    public DateTime ConfirmedAt { get; set; }

    [BsonElement("confirmed_by")]
    public string? ConfirmedBy { get; set; }

    [BsonElement("condition")]
    public string? Condition { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    [BsonElement("photo_urls")]
    public List<string> PhotoUrls { get; set; } = [];
}

/// <summary>One change of the expected return date made through Extend Custody.</summary>
public sealed class CustodyExtension
{
    [BsonElement("previous_expected_return_date")]
    public DateTime? PreviousExpectedReturnDate { get; set; }

    [BsonElement("new_expected_return_date")]
    public DateTime NewExpectedReturnDate { get; set; }

    [BsonElement("reason")]
    public string Reason { get; set; } = string.Empty;

    [BsonElement("extended_by")]
    public string? ExtendedBy { get; set; }

    [BsonElement("extended_at")]
    public DateTime ExtendedAt { get; set; }
}

/// <summary>The person, department or outside party holding the asset; names are copied when saved.</summary>
public sealed class Custodian
{
    // "Employee", "Department", "Vendor" or "Other".
    [BsonElement("custodian_type")]
    public string CustodianType { get; set; } = string.Empty;

    [BsonElement("custodian_id")]
    public string? CustodianId { get; set; }

    [BsonElement("custodian_code")]
    public string? CustodianCode { get; set; }

    [BsonElement("custodian_name")]
    public string CustodianName { get; set; } = string.Empty;

    [BsonElement("department_name")]
    public string? DepartmentName { get; set; }

    // Job title, e.g. "IT Specialist".
    [BsonElement("designation")]
    public string? Designation { get; set; }

    [BsonElement("business_unit")]
    public string? BusinessUnit { get; set; }

    [BsonElement("email")]
    public string? Email { get; set; }

    [BsonElement("phone")]
    public string? Phone { get; set; }
}

public static class CustodyStatus
{
    public const string CheckedOut = "Checked Out";
    public const string Returned = "Returned";
    public const string HandedOver = "Handed Over";
    // Custody ended without a check-in, e.g. permanent custody no longer needed; the reason is kept.
    public const string Released = "Released";

    // Not stored: a Checked Out record past its expected return date.
    public const string Overdue = "Overdue";

    public static readonly string[] All = [CheckedOut, Returned, HandedOver, Released, Overdue];
}

public static class CustodianTypes
{
    public static readonly string[] All = ["Employee", "Department", "Vendor", "Other"];
}
