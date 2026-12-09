using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.MovementCustody.Domain.Entities;

/// <summary>
/// A reservation (Reservation Management): one or more assets held for a person over one period, or several
/// periods when recurring. It goes Draft → Pending Approval → Approved → Booked (Confirm Booking) → In Use
/// (checked out through Check-Out / Check-In) → Completed. The status is BaseEntity.Status
/// (see <see cref="ReservationStatus"/>); "Overdue" is worked out when read.
/// </summary>
[BsonIgnoreExtraElements]
public sealed class AssetReservation : BaseEntity
{
    // e.g. "RV-2026-0146": the count restarts every year. Empty while a draft.
    [BsonElement("reservation_number")]
    public string ReservationNumber { get; set; } = string.Empty;

    // Asset Reservation, Project, Event / Training, Maintenance... (see ReservationRequestTypes).
    [BsonElement("request_type")]
    public string RequestType { get; set; } = string.Empty;

    [BsonElement("purpose")]
    public string? Purpose { get; set; }

    // Who asked for the assets.
    [BsonElement("requestor")]
    public Custodian? Requestor { get; set; }

    [BsonElement("department")]
    public string? Department { get; set; }

    [BsonElement("cost_center")]
    public string? CostCenter { get; set; }

    [BsonElement("project_reference")]
    public string? ProjectReference { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    // The reserved periods, earliest first: one, or one per occurrence when recurring.
    [BsonElement("periods")]
    public List<ReservationPeriod> Periods { get; set; } = [];

    // First start and last end of Periods, for queries.
    [BsonElement("start_at")]
    public DateTime? StartAt { get; set; }

    [BsonElement("end_at")]
    public DateTime? EndAt { get; set; }

    [BsonElement("recurrence")]
    public ReservationRecurrence? Recurrence { get; set; }

    // Where the assets are collected (Current Location on the form).
    [BsonElement("location")]
    public CheckOutLocation? Location { get; set; }

    // Who will hold the assets; the check-outs are made to this person.
    [BsonElement("reserve_for")]
    public Custodian? ReserveFor { get; set; }

    [BsonElement("auto_check_out")]
    public bool AutoCheckOut { get; set; }

    [BsonElement("auto_check_in")]
    public bool AutoCheckIn { get; set; }

    [BsonElement("items")]
    public List<ReservationItem> Items { get; set; } = [];

    // One entry per asset and period that was checked out (or failed to be, for automatic check-outs).
    [BsonElement("usages")]
    public List<ReservationUsage> Usages { get; set; } = [];

    [BsonElement("approval_steps")]
    public List<MovementApprovalStep> ApprovalSteps { get; set; } = [];

    [BsonElement("attachments")]
    public List<MovementAttachment> Attachments { get; set; } = [];

    [BsonElement("requested_by")]
    public string? RequestedBy { get; set; }

    [BsonElement("submitted_at")]
    public DateTime? SubmittedAt { get; set; }

    [BsonElement("approved_at")]
    public DateTime? ApprovedAt { get; set; }

    [BsonElement("booked_by")]
    public string? BookedBy { get; set; }

    [BsonElement("booked_at")]
    public DateTime? BookedAt { get; set; }

    [BsonElement("rejected_by")]
    public string? RejectedBy { get; set; }

    [BsonElement("rejected_at")]
    public DateTime? RejectedAt { get; set; }

    [BsonElement("rejection_reason")]
    public string? RejectionReason { get; set; }

    [BsonElement("cancelled_by")]
    public string? CancelledBy { get; set; }

    [BsonElement("cancelled_at")]
    public DateTime? CancelledAt { get; set; }

    [BsonElement("cancellation_reason")]
    public string? CancellationReason { get; set; }

    [BsonElement("completed_at")]
    public DateTime? CompletedAt { get; set; }

    // Modify Booking history: what changed, by whom, and why.
    [BsonElement("changes")]
    public List<ReservationChange> Changes { get; set; } = [];

    // Raised on every save; a save based on an older revision is refused, so the worker and users never
    // overwrite each other's changes.
    [BsonElement("revision")]
    public int Revision { get; set; }
}

public sealed class ReservationPeriod
{
    [BsonElement("start")]
    public DateTime Start { get; set; }

    [BsonElement("end")]
    public DateTime End { get; set; }
}

/// <summary>Recurring Reservation: the first period repeated every Interval days, weeks or months.</summary>
public sealed class ReservationRecurrence
{
    // Daily, Weekly or Monthly.
    [BsonElement("pattern")]
    public string Pattern { get; set; } = string.Empty;

    [BsonElement("interval")]
    public int Interval { get; set; } = 1;

    // Periods in total, the first included; or until a date.
    [BsonElement("occurrences")]
    public int? Occurrences { get; set; }

    [BsonElement("until")]
    public DateTime? Until { get; set; }
}

/// <summary>A reserved asset; the asset's details are copied when reserved so the reservation reads the same later.</summary>
public sealed class ReservationItem
{
    [BsonElement("asset_id")]
    public string AssetId { get; set; } = string.Empty;

    [BsonElement("asset_code")]
    public string? AssetCode { get; set; }

    [BsonElement("asset_tag")]
    public string? AssetTag { get; set; }

    [BsonElement("asset_name")]
    public string? AssetName { get; set; }

    [BsonElement("category")]
    public string? Category { get; set; }

    [BsonElement("asset_type")]
    public string? AssetType { get; set; }
}

/// <summary>An asset checked out for one period of the reservation.</summary>
public sealed class ReservationUsage
{
    [BsonElement("asset_id")]
    public string AssetId { get; set; } = string.Empty;

    // Start of the period the check-out belongs to.
    [BsonElement("period_start")]
    public DateTime PeriodStart { get; set; }

    [BsonElement("check_out_id")]
    public string? CheckOutId { get; set; }

    [BsonElement("check_out_number")]
    public string? CheckOutNumber { get; set; }

    [BsonElement("checked_out_at")]
    public DateTime? CheckedOutAt { get; set; }

    [BsonElement("expected_return_at")]
    public DateTime? ExpectedReturnAt { get; set; }

    [BsonElement("checked_in_at")]
    public DateTime? CheckedInAt { get; set; }

    // Why an automatic check-out could not be made, e.g. the asset was still out with someone else.
    [BsonElement("error")]
    public string? Error { get; set; }

    [BsonElement("error_at")]
    public DateTime? ErrorAt { get; set; }
}

public sealed class ReservationChange
{
    [BsonElement("changed_by")]
    public string? ChangedBy { get; set; }

    [BsonElement("changed_at")]
    public DateTime ChangedAt { get; set; }

    [BsonElement("summary")]
    public string Summary { get; set; } = string.Empty;

    [BsonElement("reason")]
    public string? Reason { get; set; }
}

public static class ReservationStatus
{
    // Being filled in; seen only by its creator.
    public const string Draft = "Draft";
    public const string PendingApproval = "Pending Approval";
    // Every approval level agreed; waiting for Confirm Booking.
    public const string Approved = "Approved";
    public const string Booked = "Booked";
    // At least one asset is checked out for the reservation.
    public const string InUse = "In Use";
    public const string Completed = "Completed";
    public const string Rejected = "Rejected";
    public const string Cancelled = "Cancelled";
    // Its time passed without any asset being checked out (no-show).
    public const string Expired = "Expired";

    // Not stored: In Use with an asset kept past the end of its period.
    public const string Overdue = "Overdue";

    public static readonly string[] All =
        [Draft, PendingApproval, Approved, Booked, InUse, Overdue, Completed, Rejected, Cancelled, Expired];

    /// <summary>Statuses that hold the assets: nobody else may reserve or check them out for the same time.</summary>
    public static readonly string[] Holding = [Approved, Booked, InUse];

    /// <summary>Statuses that may still change.</summary>
    public static readonly string[] Open = [Draft, PendingApproval, Approved, Booked, InUse];
}

public static class ReservationRequestTypes
{
    public const string AssetReservation = "Asset Reservation";
    // Shown as a Maintenance block on the Availability Calendar.
    public const string Maintenance = "Maintenance";

    public static readonly string[] All = [AssetReservation, "Project", "Event / Training", "Demo", Maintenance, "Other"];
}

public static class ReservationRecurrencePatterns
{
    public const string Daily = "Daily";
    public const string Weekly = "Weekly";
    public const string Monthly = "Monthly";

    public static readonly string[] All = [Daily, Weekly, Monthly];
}

public static class ReservationApprovalStepStatus
{
    // An optional level whose condition (duration, number of assets) the reservation does not meet.
    public const string NotRequired = "Not Required";
}
