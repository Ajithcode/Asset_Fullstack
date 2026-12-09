using A360.MovementCustody.Domain.Entities;

namespace A360.MovementCustody.Api.Contracts;

// ---------------------------------------------------------------- Requests

/// <summary>
/// The Reservation Request form (all three steps). POST saves a draft unless Submit is true; PUT changes a draft,
/// a pending request or a booking (Modify Booking). On an Approved or Booked reservation, changing the assets or the
/// period sends it back for approval and needs ChangeReason.
/// </summary>
/// <param name="From">Reservation From (UTC).</param>
/// <param name="To">Reservation To (UTC). With a recurrence, the first occurrence ends here.</param>
/// <param name="Location">Where the assets are collected (Current Location).</param>
/// <param name="ReserveFor">Who will hold the assets; defaults to the requestor.</param>
/// <param name="AssetIds">Asset _id, registration id (AR000001) or tag of each selected asset.</param>
/// <param name="Approvers">Approval levels; the configured levels (Reservation:ApprovalLevels) when left out.</param>
/// <param name="Attachments">Files uploaded through the Media service.</param>
/// <param name="Submit">True: Submit for Approval. False or left out: Save as Draft (on POST and on a draft).</param>
/// <param name="ChangeReason">Why a booking is modified; kept in its change history.</param>
public sealed record ReservationRequest(
    string? RequestType,
    string? Purpose,
    Custodian? Requestor,
    string? Department,
    string? CostCenter,
    string? ProjectReference,
    string? Remarks,
    DateTime? From,
    DateTime? To,
    ReservationRecurrenceRequest? Recurrence,
    CheckOutLocation? Location,
    Custodian? ReserveFor,
    bool? AutoCheckOut,
    bool? AutoCheckIn,
    List<string>? AssetIds,
    List<MovementApproverRequest>? Approvers,
    List<MovementAttachment>? Attachments,
    bool? Submit,
    string? ChangeReason);

/// <summary>Recurring Reservation: repeat the period every Interval days, weeks or months.</summary>
/// <param name="Pattern">Daily, Weekly or Monthly.</param>
/// <param name="Occurrences">Number of periods, the first included. Give this or Until.</param>
/// <param name="Until">Last day an occurrence may start (UTC).</param>
public sealed record ReservationRecurrenceRequest(string? Pattern, int? Interval, int? Occurrences, DateTime? Until);

public sealed record ApproveReservationRequest(string? Remarks);

/// <summary>Reject (Reason required) or Cancel (Reason required).</summary>
public sealed record ReservationReasonRequest(string? Reason);

/// <summary>Check out the reserved assets for the current period (all not yet checked out when AssetIds is left out).</summary>
public sealed record ReservationCheckOutRequest(List<string>? AssetIds, string? ConditionOut, string? Remarks);

/// <summary>Check in the reserved assets that are out (all when AssetIds is left out).</summary>
public sealed record ReservationCheckInRequest(
    List<string>? AssetIds,
    DateTime? CheckedInAt,
    string? ReturnedBy,
    string? ConditionIn,
    CheckOutLocation? ReturnLocation,
    string? Remarks,
    List<MeterReadingInput>? MeterReadings = null);

/// <summary>Availability Check: are these assets free for the period (and its occurrences)?</summary>
/// <param name="ExcludeReservationId">The reservation being modified, so it does not conflict with itself.</param>
public sealed record AvailabilityCheckRequest(
    List<string>? AssetIds,
    DateTime? From,
    DateTime? To,
    ReservationRecurrenceRequest? Recurrence,
    string? ExcludeReservationId);

// ---------------------------------------------------------------- Reservation

/// <param name="Status">Stored status, or Overdue when an asset is kept past the end of its period.</param>
/// <param name="From">Start of the first period.</param>
/// <param name="To">End of the first period.</param>
/// <param name="Duration">Length of one period, e.g. "1 Day 8.5 Hours".</param>
/// <param name="NextPeriod">The current period, else the next one to come; null when all have passed.</param>
public sealed record ReservationResponse(
    string Id,
    string? ReservationNumber,
    string Status,
    bool IsOverdue,
    string RequestType,
    string? Purpose,
    Custodian? Requestor,
    string? Department,
    string? CostCenter,
    string? ProjectReference,
    string? Remarks,
    DateTime? From,
    DateTime? To,
    double DurationHours,
    string? Duration,
    IReadOnlyList<ReservationPeriod> Periods,
    ReservationPeriod? NextPeriod,
    ReservationRecurrence? Recurrence,
    CheckOutLocation? Location,
    Custodian? ReserveFor,
    bool AutoCheckOut,
    bool AutoCheckIn,
    IReadOnlyList<ReservationItem> Items,
    IReadOnlyList<ReservationUsage> Usages,
    IReadOnlyList<MovementApprovalStep> ApprovalSteps,
    string? CurrentApprover,
    IReadOnlyList<MovementAttachment> Attachments,
    string? RequestedBy,
    DateTime? SubmittedAt,
    DateTime? ApprovedAt,
    string? BookedBy,
    DateTime? BookedAt,
    string? RejectedBy,
    DateTime? RejectedAt,
    string? RejectionReason,
    string? CancelledBy,
    DateTime? CancelledAt,
    string? CancellationReason,
    DateTime? CompletedAt,
    IReadOnlyList<ReservationChange> Changes,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId);

/// <summary>
/// The View button and the panels below the table: Approval Workflow, Reservation / Booking Details (with the
/// assets and their state now) and the buttons the user may press.
/// </summary>
public sealed record ReservationDetailsResponse(
    ReservationResponse Reservation,
    IReadOnlyList<MovementWorkflowStage> Workflow,
    IReadOnlyList<ReservationAssetInfo> Assets,
    IReadOnlyList<CustodyActionInfo> Actions);

/// <param name="Availability">Available, Reserved, In Use, Overdue, Maintenance or Unavailable, now.</param>
public sealed record ReservationAssetInfo(
    string AssetId,
    string? AssetCode,
    string? AssetName,
    string? Category,
    string? AssetType,
    string? Model,
    string? ImageUrl,
    string? Location,
    string Availability,
    string? CheckOutId,
    string? CheckOutNumber,
    DateTime? CheckedOutAt,
    DateTime? ExpectedReturnAt);

public sealed record ReservationOptionsResponse(
    IReadOnlyList<string> RequestTypes,
    IReadOnlyList<string> Statuses,
    IReadOnlyList<string> RecurrencePatterns,
    IReadOnlyList<string> BoardTabs,
    IReadOnlyList<string> OverdueTabs,
    IReadOnlyList<string> OverdueDurations,
    IReadOnlyList<string> CalendarViews,
    IReadOnlyList<string> Conditions,
    IReadOnlyList<ReservationApproverOption> DefaultApprovers,
    ReservationPolicyInfo Policy);

/// <param name="Optional">Only needed when the condition is met, else shown as Not Required.</param>
/// <param name="Condition">e.g. "Duration over 72 hours".</param>
public sealed record ReservationApproverOption(int Level, string Role, string? UserName, string? Name, bool Optional, string? Condition);

public sealed record ReservationPolicyInfo(
    int DefaultMaxDurationHours,
    IReadOnlyDictionary<string, int> MaxDurationHoursByCategory,
    int MaxAdvanceDays,
    int MaxOccurrences,
    int MaxAssets,
    bool RequireConfirmation,
    int EarlyCheckOutMinutes,
    int WorkdayStartHour,
    int WorkdayEndHour,
    int SlotMinutes,
    IReadOnlyList<string> WorkingDays);

// ---------------------------------------------------------------- Availability

/// <param name="Type">Reservation, Pending Request, Check-Out, Custody, Maintenance, Policy or Asset.</param>
/// <param name="Blocking">True: the asset cannot be reserved. False: a warning (e.g. a pending request for the same time).</param>
public sealed record AvailabilityConflict(
    string Type,
    bool Blocking,
    string? Reference,
    string? ReferenceId,
    string? Holder,
    DateTime? From,
    DateTime? To,
    string Message);

/// <param name="Status">Available, Reserved, In Use, Maintenance or Unavailable for the requested period.</param>
public sealed record AssetAvailabilityResult(
    string AssetId,
    string? AssetCode,
    string? AssetName,
    string? Category,
    bool Available,
    string Status,
    IReadOnlyList<AvailabilityConflict> Conflicts,
    IReadOnlyList<AvailabilityConflict> Warnings);

/// <param name="Message">e.g. "All selected assets are available for the requested period."</param>
public sealed record AvailabilityCheckResponse(
    bool AllAvailable,
    string Message,
    IReadOnlyList<ReservationPeriod> Periods,
    IReadOnlyList<AssetAvailabilityResult> Assets);

/// <summary>An asset in the Add Assets list, with whether it is free for the chosen period.</summary>
public sealed record ReservationAssetOption(
    string AssetId,
    string AssetCode,
    string? AssetName,
    string? Model,
    string? Category,
    string? AssetType,
    string? Location,
    string? ImageUrl,
    bool Available,
    string Status,
    string? Reason);

/// <summary>Availability &amp; Booking panel: the month's days and the time slots of one day for one asset.</summary>
/// <param name="Month">yyyy-MM.</param>
/// <param name="Date">The day of Slots (yyyy-MM-dd).</param>
public sealed record AssetAvailabilityCalendarResponse(
    string AssetId,
    string? AssetCode,
    string? AssetName,
    string Month,
    string Date,
    int UtcOffsetMinutes,
    IReadOnlyList<AvailabilityDay> Days,
    IReadOnlyList<AvailabilitySlot> Slots);

/// <param name="State">available, reserved, pending, in-use, maintenance or partial (part of the working day is taken).</param>
public sealed record AvailabilityDay(string Date, string State, double BusyHours, bool WorkingDay);

/// <param name="State">Booked, Reserved, Pending, In Use, Maintenance or Available.</param>
/// <param name="Label">Local time, e.g. "09:00 AM – 05:00 PM".</param>
public sealed record AvailabilitySlot(
    DateTime Start,
    DateTime End,
    string Label,
    string State,
    string? ReservationId,
    string? ReservationNumber,
    string? Holder);

/// <summary>Asset Utilization panel.</summary>
/// <param name="UtilizationPercent">Reserved and in-use working hours out of all working hours of the period.</param>
public sealed record ReservationUtilizationResponse(
    DateTime From,
    DateTime To,
    IReadOnlyList<string> Categories,
    int TotalAssets,
    int Reserved,
    int InUse,
    int UnderMaintenance,
    int Available,
    decimal UtilizationPercent);

// ---------------------------------------------------------------- Approval / Booking board

/// <param name="Requestor">Requestor name or department.</param>
/// <param name="From">Reservations overlapping From–To (UTC).</param>
/// <param name="Tab">requests (Pending Approval, default), approved (Approved &amp; Booked), rejected, all or drafts.</param>
public sealed record ReservationBoardQuery(
    string? Category,
    string? AssetType,
    string? Requestor,
    string? RequestType,
    string? Status,
    DateTime? From,
    DateTime? To,
    string? Search,
    string? Tab,
    string? ClientId);

public static class ReservationBoardTabs
{
    public const string Requests = "requests";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    public const string All = "all";
    public const string Drafts = "drafts";

    public static readonly string[] Values = [Requests, Approved, Rejected, All, Drafts];

    public static string? Normalize(string? tab) =>
        string.IsNullOrWhiteSpace(tab) ? Requests : Values.FirstOrDefault(value => string.Equals(value, tab.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <param name="AssetCode">The first asset; AssetCount tells how many are reserved.</param>
/// <param name="CanApprove">The signed-in user may approve or reject now.</param>
public sealed record ReservationBoardRow(
    string Id,
    string? ReservationNumber,
    string? AssetId,
    string? AssetCode,
    string? AssetName,
    int AssetCount,
    IReadOnlyList<string> AssetCodes,
    string? Requestor,
    string? Department,
    string? Purpose,
    string RequestType,
    DateTime? From,
    DateTime? To,
    string? Duration,
    int Occurrences,
    string Status,
    string? CurrentApprover,
    bool CanApprove);

public sealed record ReservationBoardPageResponse(
    string Tab,
    IReadOnlyList<ReservationBoardRow> Rows,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages,
    IReadOnlyDictionary<string, int> TabCounts);

/// <summary>The cards of the Approval / Booking screen, for the filters given.</summary>
/// <param name="Approved">Passed every approval level (Approved, Booked, In Use, Completed, Expired).</param>
/// <param name="Booked">Confirmed bookings (Booked, In Use, Completed).</param>
/// <param name="OnTimeBookingPercent">Confirmed bookings confirmed before the reservation started.</param>
public sealed record ReservationSummaryResponse(
    int TotalRequests,
    int Approved,
    int PendingApproval,
    int Booked,
    int Rejected,
    int Cancelled,
    int InUse,
    int Overdue,
    decimal OnTimeBookingPercent);

public sealed record ReservationFiltersResponse(
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> AssetTypes,
    IReadOnlyList<string> Requestors,
    IReadOnlyList<string> Departments,
    IReadOnlyList<string> RequestTypes,
    IReadOnlyList<string> Statuses);

// ---------------------------------------------------------------- Overdue Assets

/// <param name="OverdueDuration">"&lt; 1 Day", "1-3 Days", "3-7 Days" or "&gt; 7 Days".</param>
/// <param name="From">Expected returns between From and To (UTC).</param>
/// <param name="Tab">overdue (default), due-today or all (every reserved asset now out).</param>
/// <param name="UtcOffsetMinutes">The user's offset from UTC, for Due Today.</param>
public sealed record OverdueQuery(
    string? Category,
    string? AssetType,
    string? Department,
    string? Custodian,
    string? OverdueDuration,
    DateTime? From,
    DateTime? To,
    string? Search,
    string? Tab,
    int? UtcOffsetMinutes,
    string? ClientId);

public static class OverdueTabs
{
    public const string Overdue = "overdue";
    public const string DueToday = "due-today";
    public const string All = "all";

    public static readonly string[] Values = [Overdue, DueToday, All];

    public static readonly string[] Durations = ["< 1 Day", "1-3 Days", "3-7 Days", "> 7 Days"];

    public static string? Normalize(string? tab) =>
        string.IsNullOrWhiteSpace(tab) ? Overdue : Values.FirstOrDefault(value => string.Equals(value, tab.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <param name="Status">Overdue, Due Today or In Use.</param>
/// <param name="OverdueBy">e.g. "4 Days 18 Hours"; null when not overdue.</param>
public sealed record OverdueRow(
    string ReservationId,
    string? ReservationNumber,
    string CheckOutId,
    string? CheckOutNumber,
    string AssetId,
    string? AssetCode,
    string? AssetName,
    string? Category,
    string? AssetType,
    string? Custodian,
    string? CustodianCode,
    string? Department,
    DateTime CheckedOutAt,
    DateTime ExpectedReturnAt,
    string Status,
    double OverdueHours,
    string? OverdueBy,
    IReadOnlyList<CustodyActionInfo> Actions);

public sealed record OverduePageResponse(
    string Tab,
    IReadOnlyList<OverdueRow> Rows,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages,
    IReadOnlyDictionary<string, int> TabCounts);

public sealed record OverdueFiltersResponse(
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> AssetTypes,
    IReadOnlyList<string> Departments,
    IReadOnlyList<string> Custodians,
    IReadOnlyList<string> OverdueDurations);

// ---------------------------------------------------------------- Availability Calendar

/// <param name="Location">A location or the start of one ("HQ" matches "HQ › IT Dept.").</param>
/// <param name="Custodian">Owner or custodian name.</param>
/// <param name="View">day, week (default) or month.</param>
/// <param name="Date">A day inside the period to show (local, yyyy-MM-dd); today when left out.</param>
public sealed record CalendarQuery(
    string? Category,
    string? AssetType,
    string? Location,
    string? Custodian,
    string? Search,
    string? View,
    DateOnly? Date,
    int? UtcOffsetMinutes,
    string? ClientId);

public static class CalendarViews
{
    public static readonly string[] Values = ["day", "week", "month"];
}

/// <summary>Calendar View / List View: one row per reservable asset, with what keeps it busy in the period.</summary>
public sealed record CalendarResponse(
    string View,
    DateTime From,
    DateTime To,
    int UtcOffsetMinutes,
    IReadOnlyList<string> Days,
    IReadOnlyList<CalendarAssetRow> Assets,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages);

/// <param name="Status">Its state now: Available, Reserved, In Use, Overdue or Maintenance.</param>
public sealed record CalendarAssetRow(
    string AssetId,
    string AssetCode,
    string? AssetName,
    string? Category,
    string? AssetType,
    string? Location,
    string? ImageUrl,
    string Status,
    IReadOnlyList<CalendarBlock> Blocks);

/// <param name="Type">Reserved, Pending, In Use, Overdue or Maintenance.</param>
/// <param name="Label">Local times, e.g. "09:00 – 18:00".</param>
public sealed record CalendarBlock(
    string Type,
    DateTime Start,
    DateTime End,
    string Label,
    string? ReservationId,
    string? ReservationNumber,
    string? CheckOutId,
    string? Reference,
    string? Holder);

/// <summary>The cards of the Availability Calendar. Reserved + Available + InUse + Overdue + UnderMaintenance = ReservableAssets.</summary>
/// <param name="Reserved">Not out, with an approved or booked reservation in the period.</param>
/// <param name="InUse">Checked out (through a reservation or not), not overdue.</param>
public sealed record CalendarSummaryResponse(
    DateTime From,
    DateTime To,
    int ReservableAssets,
    int Reserved,
    int Available,
    int InUse,
    int Overdue,
    int UnderMaintenance,
    decimal UtilizationPercent);

/// <summary>Asset Details panel of the Availability Calendar.</summary>
/// <param name="ReservationPolicy">e.g. "3 Days (Max)".</param>
public sealed record CalendarAssetDetailsResponse(
    string AssetId,
    string AssetCode,
    string? AssetName,
    string? Category,
    string? AssetType,
    string? Model,
    string? ImageUrl,
    string Status,
    string? CurrentLocation,
    string? Owner,
    string? Custodian,
    string ReservationPolicy,
    int MaxDurationHours,
    IReadOnlyList<CalendarBlock> Upcoming,
    IReadOnlyList<CustodyActionInfo> Actions);
