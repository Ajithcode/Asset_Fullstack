using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.MovementCustody.Domain.Entities;

/// <summary>
/// One temporary issue of an asset (Check-Out / Check-In screen): checked out to a person for a purpose until an
/// expected return date, then checked back in. Checking out also opens a Temporary custody record
/// (<see cref="CustodyRecordId"/>) and checking in closes it, so custody never needs a second transaction.
/// The status is BaseEntity.Status (see <see cref="CheckOutStatus"/>); "Overdue" is worked out when read.
/// </summary>
[BsonIgnoreExtraElements]
public sealed class AssetCheckOut : BaseEntity
{
    // e.g. "CO-2026-0456": the count restarts every year.
    [BsonElement("transaction_number")]
    public string TransactionNumber { get; set; } = string.Empty;

    [BsonElement("asset_id")]
    public string AssetId { get; set; } = string.Empty;

    // Copied from the asset when checked out, so the transaction reads the same later.
    [BsonElement("asset_code")]
    public string? AssetCode { get; set; }

    [BsonElement("asset_tag")]
    public string? AssetTag { get; set; }

    [BsonElement("asset_name")]
    public string? AssetName { get; set; }

    [BsonElement("checked_out_to")]
    public Custodian CheckedOutTo { get; set; } = new();

    [BsonElement("purpose")]
    public string Purpose { get; set; } = string.Empty;

    // Where the asset will be used, e.g. "Site A - Client Location".
    [BsonElement("check_out_location")]
    public CheckOutLocation? CheckOutLocation { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    [BsonElement("checked_out_by")]
    public string? CheckedOutBy { get; set; }

    [BsonElement("checked_out_at")]
    public DateTime CheckedOutAt { get; set; }

    [BsonElement("condition_out")]
    public string? ConditionOut { get; set; }

    // The latest expected return; Extensions keeps the earlier ones.
    [BsonElement("expected_return_at")]
    public DateTime ExpectedReturnAt { get; set; }

    [BsonElement("extensions")]
    public List<CustodyExtension> Extensions { get; set; } = [];

    // Who brought the asset back, when not the person it was checked out to.
    [BsonElement("returned_by")]
    public string? ReturnedBy { get; set; }

    // The user who received it at check-in.
    [BsonElement("checked_in_by")]
    public string? CheckedInBy { get; set; }

    [BsonElement("checked_in_at")]
    public DateTime? CheckedInAt { get; set; }

    [BsonElement("condition_in")]
    public string? ConditionIn { get; set; }

    [BsonElement("return_location")]
    public CheckOutLocation? ReturnLocation { get; set; }

    [BsonElement("check_in_remarks")]
    public string? CheckInRemarks { get; set; }

    // The Temporary custody record opened by this check-out.
    [BsonElement("custody_record_id")]
    public string? CustodyRecordId { get; set; }

    // The reservation this check-out fulfils, when made from Reservation Management.
    [BsonElement("reservation_id")]
    public string? ReservationId { get; set; }

    [BsonElement("reservation_number")]
    public string? ReservationNumber { get; set; }
}

/// <summary>A location picked from Master Data (the name is copied when saved) or typed in.</summary>
public sealed class CheckOutLocation
{
    [BsonElement("id")]
    public string? Id { get; set; }

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;
}

public static class CheckOutStatus
{
    public const string CheckedOut = "Checked-Out";
    public const string CheckedIn = "Checked-In";

    // Not stored: a Checked-Out transaction past its expected return.
    public const string Overdue = "Overdue";

    public static readonly string[] All = [CheckedOut, Overdue, CheckedIn];
}
