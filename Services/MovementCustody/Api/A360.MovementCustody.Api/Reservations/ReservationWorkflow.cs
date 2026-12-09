using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Domain.Entities;

namespace A360.MovementCustody.Api.Reservations;

/// <summary>Approval levels of a reservation: building them, whose turn it is, and the Approval Workflow panel.</summary>
public static class ReservationWorkflow
{
    /// <summary>
    /// Levels from the request (all required), else the configured ones; an optional configured level whose condition
    /// the reservation does not meet is Not Required.
    /// </summary>
    public static List<MovementApprovalStep> BuildSteps(
        IReadOnlyCollection<MovementApproverRequest>? approvers, ReservationSettings settings, AssetReservation reservation)
    {
        var chosen = approvers?.Where(approver => !string.IsNullOrWhiteSpace(approver?.Role)).ToList();
        if (chosen is { Count: > 0 })
        {
            return chosen
                .Select((approver, index) => new MovementApprovalStep
                {
                    Level = index + 1,
                    Role = approver.Role!.Trim(),
                    UserName = Clean(approver.UserName),
                    Name = Clean(approver.Name) ?? Clean(approver.UserName),
                    Status = MovementApprovalStepStatus.Waiting
                })
                .ToList();
        }

        var longest = reservation.Periods.Count == 0 ? 0 : reservation.Periods.Max(period => (period.End - period.Start).TotalHours);
        return settings.Levels
            .Select((level, index) => new MovementApprovalStep
            {
                Level = index + 1,
                Role = level.Role.Trim(),
                UserName = Clean(level.UserName),
                Name = Clean(level.Name) ?? Clean(level.UserName),
                Status = Required(level, longest, reservation.Items.Count)
                    ? MovementApprovalStepStatus.Waiting
                    : ReservationApprovalStepStatus.NotRequired
            })
            .ToList();
    }

    private static bool Required(ReservationApprovalLevelSetting level, double hours, int assets) =>
        !level.Optional
        || (level.RequiredWhenHoursOver is { } maxHours && hours > maxHours)
        || (level.RequiredWhenAssetsOver is { } maxAssets && assets > maxAssets);

    /// <summary>The approver levels the request gave, so they can be rebuilt after a change.</summary>
    public static List<MovementApproverRequest>? ChosenApprovers(AssetReservation reservation, ReservationSettings settings)
    {
        // Steps built from settings match the configured roles one by one; anything else came from the request.
        var configured = settings.Levels.Select(level => level.Role.Trim()).ToList();
        var roles = reservation.ApprovalSteps.OrderBy(step => step.Level).Select(step => step.Role).ToList();
        return roles.SequenceEqual(configured, StringComparer.OrdinalIgnoreCase) || roles.Count == 0
            ? null
            : reservation.ApprovalSteps.OrderBy(step => step.Level)
                .Select(step => new MovementApproverRequest(step.Role, step.UserName, step.Name))
                .ToList();
    }

    /// <summary>On submit: the first required level becomes Pending.</summary>
    public static void Start(AssetReservation reservation)
    {
        foreach (var step in reservation.ApprovalSteps.Where(step => step.Status != ReservationApprovalStepStatus.NotRequired))
        {
            step.Status = MovementApprovalStepStatus.Waiting;
            step.ActedBy = null;
            step.ActedAt = null;
            step.Remarks = null;
        }

        if (Next(reservation) is { } first)
        {
            first.Status = MovementApprovalStepStatus.Pending;
        }
    }

    private static MovementApprovalStep? Next(AssetReservation reservation) =>
        reservation.ApprovalSteps.OrderBy(step => step.Level).FirstOrDefault(step => step.Status == MovementApprovalStepStatus.Waiting);

    /// <summary>The level waiting for a decision, if any.</summary>
    public static MovementApprovalStep? Current(AssetReservation reservation) =>
        reservation.Status == ReservationStatus.PendingApproval
            ? reservation.ApprovalSteps.OrderBy(step => step.Level).FirstOrDefault(step => step.Status == MovementApprovalStepStatus.Pending)
            : null;

    /// <summary>
    /// Whether the user may approve or reject now: the current level names this user, or names no user and the user
    /// did not raise the request. Without levels: anyone but the requester.
    /// </summary>
    public static bool CanAct(AssetReservation reservation, string? userName)
    {
        if (reservation.Status != ReservationStatus.PendingApproval || string.IsNullOrWhiteSpace(userName))
        {
            return false;
        }

        var step = Current(reservation);
        if (step is null)
        {
            return !IsRequester(reservation, userName);
        }

        return step.UserName is { } named
            ? string.Equals(named, userName, StringComparison.OrdinalIgnoreCase)
            : !IsRequester(reservation, userName);
    }

    /// <summary>Why the user may not act, or null when they may.</summary>
    public static string? Refusal(AssetReservation reservation, string? userName)
    {
        if (CanAct(reservation, userName))
        {
            return null;
        }

        if (reservation.Status != ReservationStatus.PendingApproval)
        {
            return $"The reservation is {reservation.Status}, not waiting for approval";
        }

        var step = Current(reservation);
        if (step?.UserName is not null)
        {
            return $"Waiting for {step.Name ?? step.UserName} ({step.Role}) to decide";
        }

        return string.IsNullOrWhiteSpace(userName)
            ? "Sign in to approve or reject"
            : "You cannot approve or reject your own request";
    }

    /// <summary>Records an approval. Returns true when it was the last required level.</summary>
    public static bool Approve(AssetReservation reservation, string actor, DateTime now, string? remarks)
    {
        var step = Current(reservation);
        if (step is null)
        {
            return true;
        }

        step.Status = MovementApprovalStepStatus.Approved;
        step.ActedBy = actor;
        step.ActedAt = now;
        step.Remarks = remarks;

        if (Next(reservation) is not { } next)
        {
            return true;
        }

        next.Status = MovementApprovalStepStatus.Pending;
        return false;
    }

    public static void Reject(AssetReservation reservation, string actor, DateTime now, string reason)
    {
        if (Current(reservation) is { } step)
        {
            step.Status = MovementApprovalStepStatus.Rejected;
            step.ActedBy = actor;
            step.ActedAt = now;
            step.Remarks = reason;
        }

        SkipRemaining(reservation);
    }

    /// <summary>Levels that will never be reached (after a rejection, a cancellation or the end of the period).</summary>
    public static void SkipRemaining(AssetReservation reservation)
    {
        foreach (var step in reservation.ApprovalSteps.Where(step =>
                     step.Status is MovementApprovalStepStatus.Waiting or MovementApprovalStepStatus.Pending))
        {
            step.Status = MovementApprovalStepStatus.Skipped;
        }
    }

    /// <summary>"Naveen R. (Department Head)" for the board.</summary>
    public static string? CurrentApproverLabel(AssetReservation reservation)
    {
        var step = Current(reservation);
        return step is null ? null : step.Name is { } name ? $"{name} ({step.Role})" : step.Role;
    }

    /// <summary>The Approval Workflow panel: Request Submitted, each level, Booking Confirmed, Completed.</summary>
    public static IReadOnlyList<MovementWorkflowStage> Panel(AssetReservation reservation)
    {
        var stages = new List<MovementWorkflowStage>();
        var submitted = reservation.SubmittedAt is not null;

        stages.Add(new MovementWorkflowStage(
            "submitted", "Request Submitted", submitted ? "done" : "current", null,
            reservation.Requestor?.CustodianName ?? reservation.RequestedBy, reservation.RequestedBy, reservation.SubmittedAt, null));

        foreach (var step in reservation.ApprovalSteps.OrderBy(step => step.Level))
        {
            var (state, label) = step.Status switch
            {
                MovementApprovalStepStatus.Approved => ("done", "Approved"),
                MovementApprovalStepStatus.Pending => ("current", "Pending"),
                MovementApprovalStepStatus.Rejected => ("rejected", "Rejected"),
                MovementApprovalStepStatus.Skipped => ("skipped", "Skipped"),
                ReservationApprovalStepStatus.NotRequired => ("skipped", "Not Required"),
                _ => ("upcoming", "Waiting")
            };

            stages.Add(new MovementWorkflowStage(
                $"approval-{step.Level}", $"Level {step.Level} – {step.Role}", state, step.Role,
                step.Name, step.ActedBy, step.ActedAt, step.Remarks, label));
        }

        var status = reservation.Status;
        var booked = reservation.BookedAt is not null;
        stages.Add(new MovementWorkflowStage(
            "booked", "Booking Confirmed",
            booked ? "done"
                : status == ReservationStatus.Approved ? "current"
                : status is ReservationStatus.Rejected or ReservationStatus.Cancelled or ReservationStatus.Expired ? "skipped"
                : "upcoming",
            null, null, reservation.BookedBy, reservation.BookedAt, null));

        var (endLabel, endState) = status switch
        {
            ReservationStatus.Completed => ("Completed", "done"),
            ReservationStatus.InUse => ("In Use", "current"),
            ReservationStatus.Cancelled => ("Cancelled", "rejected"),
            ReservationStatus.Rejected => ("Rejected", "rejected"),
            ReservationStatus.Expired => ("Expired (not used)", "skipped"),
            _ => ("Completed", "upcoming")
        };
        stages.Add(new MovementWorkflowStage(
            "completed", endLabel, endState, null, null,
            status == ReservationStatus.Cancelled ? reservation.CancelledBy : null,
            status switch
            {
                ReservationStatus.Cancelled => reservation.CancelledAt,
                ReservationStatus.Rejected => reservation.RejectedAt,
                _ => reservation.CompletedAt
            },
            status switch
            {
                ReservationStatus.Cancelled => reservation.CancellationReason,
                ReservationStatus.Rejected => reservation.RejectionReason,
                _ => null
            }));

        return stages;
    }

    public static bool IsRequester(AssetReservation reservation, string? userName) =>
        !string.IsNullOrWhiteSpace(userName)
        && (string.Equals(reservation.RequestedBy, userName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(reservation.CreatedBy, userName, StringComparison.OrdinalIgnoreCase));

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
