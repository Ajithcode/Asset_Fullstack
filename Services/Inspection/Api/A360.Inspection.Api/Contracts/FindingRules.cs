using A360.Inspection.Domain.Entities;
using InspectionFindingEntity = A360.Inspection.Domain.Entities.InspectionFinding;

namespace A360.Inspection.Api.Contracts;

/// <summary>One severity level and its priority rule: the priority and due date a finding of this severity gets when none is chosen.</summary>
public sealed record SeverityLevel(string Level, int Rank, string Description, string DefaultPriority, int DueInDays, string Colour, string[] Aliases);

public sealed record PriorityLevel(string Priority, int Rank, string ResponseTime, string Colour);

/// <summary>
/// The Severity / Priority screen's levels and rules. Findings saved before the screen used Low / Medium / High; those read as
/// Trivial / Minor / Major (and Critical stays Critical).
/// </summary>
public static class FindingRules
{
    public static readonly SeverityLevel[] Severities =
    [
        new("Critical", 4, "Safety or operational risk needing immediate action; equipment may need to be stopped.", "High", 1, "#DC2626", []),
        new("Major", 3, "Significant defect affecting performance or compliance; fix within a week.", "High", 7, "#EA580C", ["High"]),
        new("Minor", 2, "Limited impact defect; fix at the next planned opportunity.", "Medium", 14, "#CA8A04", ["Medium", "Moderate"]),
        new("Trivial", 1, "Cosmetic or low-risk observation; monitor and fix when convenient.", "Low", 30, "#16A34A", ["Low", "Cosmetic"])
    ];

    public static readonly PriorityLevel[] Priorities =
    [
        new("Critical", 4, "Within 4 hours", "#DC2626"),
        new("High", 3, "Within 24 hours", "#EA580C"),
        new("Medium", 2, "Within 3 days", "#CA8A04"),
        new("Low", 1, "Within 7 days", "#16A34A")
    ];

    public static readonly string[] ActionTypes =
        ["Repair / Replace", "Adjust / Calibrate", "Clean / Lubricate", "Inspect / Test", "Training", "Procedure Update", "Other"];

    public static readonly string[] CaptureDevices = ["Mobile App", "Web", "Camera", "Tablet", "Drone"];

    public static readonly string[] PhotoExtensions = [".jpg", ".jpeg", ".png", ".webp"];

    public static readonly string[] VideoExtensions = [".mp4", ".mov"];

    public const long MaxEvidenceBytes = 100L * 1024 * 1024;

    /// <summary>Critical, Major, Minor or Trivial for a level or an older alias; null when unknown.</summary>
    public static SeverityLevel? Severity(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? null
            : Severities.FirstOrDefault(s => s.Level.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase)
                                             || s.Aliases.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase));

    /// <summary>The severity in the words the Findings forms offer: Critical, High, Medium or Low (Major reads as High, Minor as Medium, Trivial as Low).</summary>
    public static string ScreenSeverity(string? value) =>
        Severity(value) is { } level ? level.Aliases.FirstOrDefault() ?? level.Level : value ?? string.Empty;

    /// <summary>Keeps the closing date and the corrective action's progress in step after the finding's status changed.</summary>
    public static void StatusChanged(InspectionFindingEntity finding, DateTime now)
    {
        var closed = FindingStatuses.IsClosed(finding.Status);
        finding.ClosedAt = closed ? finding.ClosedAt ?? now : null;
        if (string.IsNullOrWhiteSpace(finding.CorrectiveAction)) return;

        switch (Status(finding.Status))
        {
            case FindingStatuses.Open:
                finding.ActionStatus = FindingActionStatuses.Initiated;
                finding.ActionStartedAt = finding.ActionCompletedAt = null;
                break;
            case FindingStatuses.InProgress:
                finding.ActionStatus = FindingActionStatuses.InProgress;
                finding.ActionStartedAt ??= now;
                finding.ActionCompletedAt = null;
                break;
            case FindingStatuses.PendingVerification:
                finding.ActionStatus = FindingActionStatuses.Completed;
                finding.ActionStartedAt ??= now;
                finding.ActionCompletedAt ??= now;
                break;
            case FindingStatuses.Closed:
                finding.ActionStatus = FindingActionStatuses.Verified;
                finding.ActionStartedAt ??= now;
                finding.ActionCompletedAt ??= now;
                break;
        }
    }

    /// <summary>The stored values that count as this level (the level and its aliases).</summary>
    public static string[] StoredValues(SeverityLevel level) => [level.Level, .. level.Aliases];

    public static string? Priority(string? value) =>
        Priorities.FirstOrDefault(p => p.Priority.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase))?.Priority;

    public static string? ActionType(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null
        : ActionTypes.FirstOrDefault(t => t.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase)
                                          || t.Replace(" ", "").Equals(value.Replace(" ", ""), StringComparison.OrdinalIgnoreCase))
          ?? value.Trim();

    /// <summary>Verified / "Verified – Close Finding" → Verified; "Not Verified – Reopen" → NotVerified; "Partially Verified – More Action" → Partial.</summary>
    public static string? VerificationResult(string? value)
    {
        var text = (value ?? string.Empty).Trim().ToLowerInvariant().Replace(" ", "").Replace("-", "").Replace("_", "");
        if (text.StartsWith("not") || text.StartsWith("reopen") || text.StartsWith("reject")) return FindingVerificationResults.NotVerified;
        if (text.StartsWith("partial") || text.StartsWith("moreaction")) return FindingVerificationResults.Partial;
        if (text.StartsWith("verified") || text.StartsWith("close") || text.StartsWith("pass")) return FindingVerificationResults.Verified;
        return null;
    }

    public static string VerificationLabel(string result) => result switch
    {
        FindingVerificationResults.Verified => "Verified – Close Finding",
        FindingVerificationResults.NotVerified => "Not Verified – Reopen",
        FindingVerificationResults.Partial => "Partially Verified – More Action",
        _ => result
    };

    /// <summary>"Resolved"-style words the older data used for a closed finding.</summary>
    public static string Status(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return FindingStatuses.Open;
        var known = FindingStatuses.All.FirstOrDefault(s => s.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase));
        if (known is not null) return known;
        return value.Trim().ToLowerInvariant() switch
        {
            "resolved" or "verified" or "verified & closed" => FindingStatuses.Closed,
            "inprogress" or "in-progress" => FindingStatuses.InProgress,
            "pendingverification" => FindingStatuses.PendingVerification,
            "overdue" => FindingStatuses.Open,
            _ => value.Trim()
        };
    }

    public static bool IsOpen(InspectionFindingEntity finding) =>
        !FindingStatuses.IsClosed(finding.Status) && !string.Equals(finding.Status, FindingStatuses.Cancelled, StringComparison.OrdinalIgnoreCase);

    /// <summary>Open (not closed / cancelled) and past its due date, or stored as Overdue by older data.</summary>
    public static bool IsOverdue(InspectionFindingEntity finding, DateTime today) =>
        IsOpen(finding) && (string.Equals(finding.Status, "Overdue", StringComparison.OrdinalIgnoreCase)
                            || InspectionResults.ParseDate(finding.DueDate) is { } due && due.Date < today);

    /// <summary>The Severity / Evidence / Verification screens' status: Overdue when open past due, else the stored status.</summary>
    public static string DisplayStatus(InspectionFindingEntity finding, DateTime today) =>
        IsOverdue(finding, today) ? "Overdue" : FindingStatuses.IsClosed(finding.Status) ? FindingStatuses.Closed : Status(finding.Status);

    /// <summary>The Defects screen's status: Open, In Progress (incl. pending verification) or Resolved.</summary>
    public static string DefectStatus(InspectionFindingEntity finding) =>
        FindingStatuses.IsClosed(finding.Status) ? "Resolved"
        : Status(finding.Status) is FindingStatuses.InProgress or FindingStatuses.PendingVerification ? FindingStatuses.InProgress
        : string.Equals(finding.Status, FindingStatuses.Cancelled, StringComparison.OrdinalIgnoreCase) ? FindingStatuses.Cancelled
        : FindingStatuses.Open;

    /// <summary>
    /// The Corrective Action screen's status: Open (initiated), In Progress, Completed (done, incl. verified);
    /// findings saved before actions had a status read from their work order / finding status.
    /// </summary>
    public static string ActionStatus(InspectionFindingEntity finding)
    {
        if (!string.IsNullOrWhiteSpace(finding.ActionStatus)) return finding.ActionStatus;
        if (string.IsNullOrWhiteSpace(finding.CorrectiveAction)) return string.Empty;
        if (FindingStatuses.IsClosed(finding.Status)) return FindingActionStatuses.Verified;
        if (Status(finding.Status) == FindingStatuses.PendingVerification || string.Equals(finding.WorkOrderStatus, "Completed", StringComparison.OrdinalIgnoreCase))
            return FindingActionStatuses.Completed;
        if (Status(finding.Status) == FindingStatuses.InProgress || string.Equals(finding.WorkOrderStatus, "In Progress", StringComparison.OrdinalIgnoreCase))
            return FindingActionStatuses.InProgress;
        return FindingActionStatuses.Initiated;
    }

    public static string ActionStatusLabel(string actionStatus) => actionStatus switch
    {
        FindingActionStatuses.Initiated => "Open",
        FindingActionStatuses.Verified => FindingActionStatuses.Completed,
        _ => actionStatus
    };

    /// <summary>Every evidence item: uploaded ones plus the older file-name-only entries (as photos).</summary>
    public static List<FindingEvidence> AllEvidence(InspectionFindingEntity finding) =>
        finding.EvidenceItems
            .Concat(finding.Evidence
                .Where(name => !string.IsNullOrWhiteSpace(name) && finding.EvidenceItems.All(e => e.FileName != name && e.Url != name))
                .Select(name => new FindingEvidence
                {
                    EvidenceId = name,
                    FileName = name,
                    Url = name,
                    MediaType = MediaType(name, null),
                    Stage = FindingEvidenceTypes.FindingStage,
                    CapturedAt = finding.CreatedAt,
                    CapturedBy = finding.Owner,
                    Location = string.IsNullOrWhiteSpace(finding.Location) ? finding.AssetName : finding.Location,
                    UploadedAt = finding.CreatedAt ?? DateTime.UtcNow
                }))
            .ToList();

    public static string MediaType(string fileName, string? contentType) =>
        (contentType ?? string.Empty).StartsWith("video/", StringComparison.OrdinalIgnoreCase)
        || VideoExtensions.Contains(Path.GetExtension(fileName).ToLowerInvariant())
            ? FindingEvidenceTypes.Video
            : FindingEvidenceTypes.Photo;
}
