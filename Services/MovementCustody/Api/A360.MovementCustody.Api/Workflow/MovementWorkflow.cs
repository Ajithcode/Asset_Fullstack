using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Domain.Entities;

namespace A360.MovementCustody.Api.Workflow;

/// <summary>Default approval levels of a movement request, from configuration (MovementApproval:Levels).</summary>
public sealed class MovementApprovalSettings
{
    public const string SectionName = "MovementApproval";

    public List<MovementApprovalLevelSetting> Levels { get; set; } = [];

    /// <summary>The configured levels; Operations Head then Asset Manager when none are configured.</summary>
    public IReadOnlyList<MovementApproverRequest> DefaultApprovers =>
        Levels.Count > 0
            ? Levels.Where(level => !string.IsNullOrWhiteSpace(level.Role))
                .Select(level => new MovementApproverRequest(level.Role, level.UserName, level.Name))
                .ToList()
            : [new MovementApproverRequest("Operations Head", null, null), new MovementApproverRequest("Asset Manager", null, null)];
}

public sealed class MovementApprovalLevelSetting
{
    public string Role { get; set; } = string.Empty;
    public string? UserName { get; set; }
    public string? Name { get; set; }
}

/// <summary>Approval levels: building them, whose turn it is, and the Workflow &amp; Approvals panel.</summary>
public static class MovementWorkflow
{
    /// <summary>Levels from the request, else the configured ones; all Waiting until the request is submitted.</summary>
    public static List<MovementApprovalStep> BuildSteps(IEnumerable<MovementApproverRequest>? approvers, MovementApprovalSettings settings)
    {
        var chosen = approvers?.Where(approver => !string.IsNullOrWhiteSpace(approver?.Role)).ToList();
        var source = chosen is { Count: > 0 } ? chosen : settings.DefaultApprovers;

        return source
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

    /// <summary>On submit: the first level becomes Pending.</summary>
    public static void Start(AssetMovement movement)
    {
        foreach (var step in movement.ApprovalSteps)
        {
            step.Status = MovementApprovalStepStatus.Waiting;
            step.ActedBy = null;
            step.ActedAt = null;
            step.Remarks = null;
        }

        if (movement.ApprovalSteps.Count > 0)
        {
            movement.ApprovalSteps[0].Status = MovementApprovalStepStatus.Pending;
        }
    }

    /// <summary>The level waiting for a decision, if any.</summary>
    public static MovementApprovalStep? Current(AssetMovement movement) =>
        movement.Status == AssetMovementStatus.Requested
            ? movement.ApprovalSteps.FirstOrDefault(step => step.Status == MovementApprovalStepStatus.Pending)
            : null;

    /// <summary>
    /// Whether the user may approve or reject now: the current level names this user, or names no user and
    /// the user did not raise the request. Requests without levels: anyone but the requester.
    /// </summary>
    public static bool CanAct(AssetMovement movement, string? userName)
    {
        if (movement.Status != AssetMovementStatus.Requested || string.IsNullOrWhiteSpace(userName))
        {
            return false;
        }

        if (movement.ApprovalSteps.Count == 0)
        {
            return !IsRequester(movement, userName);
        }

        var step = Current(movement);
        if (step is null)
        {
            return false;
        }

        return step.UserName is { } named
            ? string.Equals(named, userName, StringComparison.OrdinalIgnoreCase)
            : !IsRequester(movement, userName);
    }

    /// <summary>Why the user may not act, or null when they may.</summary>
    public static string? Refusal(AssetMovement movement, string? userName)
    {
        if (CanAct(movement, userName))
        {
            return null;
        }

        var step = Current(movement);
        if (step?.UserName is not null)
        {
            return $"Waiting for {step.Name ?? step.UserName} ({step.Role}) to decide";
        }

        return string.IsNullOrWhiteSpace(userName)
            ? "Sign in to approve or reject"
            : "You cannot approve or reject your own request";
    }

    /// <summary>Records an approval. Returns true when it was the last level, so the request is now Approved.</summary>
    public static bool Approve(AssetMovement movement, string actor, DateTime now, string? remarks)
    {
        var step = Current(movement);
        if (step is null)
        {
            return true;
        }

        step.Status = MovementApprovalStepStatus.Approved;
        step.ActedBy = actor;
        step.ActedAt = now;
        step.Remarks = remarks;

        var next = movement.ApprovalSteps.FirstOrDefault(other => other.Status == MovementApprovalStepStatus.Waiting);
        if (next is null)
        {
            return true;
        }

        next.Status = MovementApprovalStepStatus.Pending;
        return false;
    }

    public static void Reject(AssetMovement movement, string actor, DateTime now, string reason)
    {
        var step = Current(movement);
        if (step is not null)
        {
            step.Status = MovementApprovalStepStatus.Rejected;
            step.ActedBy = actor;
            step.ActedAt = now;
            step.Remarks = reason;
        }

        SkipRemaining(movement);
    }

    /// <summary>Levels that will never be reached (after a rejection or a cancellation).</summary>
    public static void SkipRemaining(AssetMovement movement)
    {
        foreach (var step in movement.ApprovalSteps.Where(step =>
                     step.Status is MovementApprovalStepStatus.Waiting or MovementApprovalStepStatus.Pending))
        {
            step.Status = MovementApprovalStepStatus.Skipped;
        }
    }

    /// <summary>"Ahmed Khan (Operations Head)" for the board's Approver column.</summary>
    public static string? CurrentApproverLabel(AssetMovement movement)
    {
        var step = Current(movement);
        return step is null ? null : step.Name is { } name ? $"{name} ({step.Role})" : step.Role;
    }

    public static MovementWorkflowResponse Panel(AssetMovement movement)
    {
        var stages = new List<MovementWorkflowStage>();
        var submitted = movement.Status != AssetMovementStatus.Draft;

        stages.Add(new MovementWorkflowStage(
            "submitted", "Submitted", submitted ? "done" : "current", null,
            movement.RequestedByName ?? movement.RequestedBy, movement.RequestedBy,
            submitted ? movement.RequestedAt : null, null));

        foreach (var step in movement.ApprovalSteps.OrderBy(step => step.Level))
        {
            var state = step.Status switch
            {
                MovementApprovalStepStatus.Approved => "done",
                MovementApprovalStepStatus.Pending => "current",
                MovementApprovalStepStatus.Rejected => "rejected",
                MovementApprovalStepStatus.Skipped => "skipped",
                _ => "upcoming"
            };
            var label = step.Status switch
            {
                MovementApprovalStepStatus.Pending => "Pending Approval",
                MovementApprovalStepStatus.Approved => "Approved",
                MovementApprovalStepStatus.Rejected => "Rejected",
                _ => "Approval"
            };

            stages.Add(new MovementWorkflowStage(
                $"approval-{step.Level}", label, state, step.Role, step.Name, step.ActedBy, step.ActedAt, step.Remarks));
        }

        // Requests without levels show one approval stage from the movement's own fields.
        if (movement.ApprovalSteps.Count == 0 && submitted)
        {
            var (label, state) = movement.Status switch
            {
                AssetMovementStatus.Requested => ("Pending Approval", "current"),
                AssetMovementStatus.Rejected => ("Rejected", "rejected"),
                AssetMovementStatus.Cancelled when movement.ApprovedAt is null => ("Approval", "skipped"),
                _ => ("Approved", "done")
            };
            stages.Add(new MovementWorkflowStage(
                "approval-1", label, state, null, null, movement.ApprovedBy, movement.ApprovedAt,
                movement.Status == AssetMovementStatus.Rejected ? movement.RejectionReason : null));
        }

        var completedState = movement.Status switch
        {
            AssetMovementStatus.Received => "done",
            AssetMovementStatus.InTransit or AssetMovementStatus.Approved => "current",
            AssetMovementStatus.Rejected or AssetMovementStatus.Cancelled => "skipped",
            _ => "upcoming"
        };
        stages.Add(new MovementWorkflowStage(
            "completed", movement.Status == AssetMovementStatus.InTransit ? "In Transit" : "Completed", completedState,
            null, null, movement.ReceivedBy, movement.ReceivedAt, null));

        return new MovementWorkflowResponse(
            string.IsNullOrEmpty(movement.Id) ? null : movement.Id,
            string.IsNullOrEmpty(movement.MovementNumber) ? null : movement.MovementNumber,
            movement.Status,
            stages);
    }

    public static bool IsRequester(AssetMovement movement, string? userName) =>
        !string.IsNullOrWhiteSpace(userName)
        && (string.Equals(movement.RequestedBy, userName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(movement.CreatedBy, userName, StringComparison.OrdinalIgnoreCase));

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
