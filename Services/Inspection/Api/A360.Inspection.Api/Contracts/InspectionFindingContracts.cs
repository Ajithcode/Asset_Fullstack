using A360.Inspection.Domain.Entities;
using InspectionFindingEntity = A360.Inspection.Domain.Entities.InspectionFinding;

namespace A360.Inspection.Api.Contracts;

/// <summary>Editable fields shared by the create and update requests for InspectionFinding.</summary>
public abstract record InspectionFindingFields
{
    // Pages may save only the fields they change: a date left out is kept, a date sent as null is cleared.
    private readonly string? _dueDate;
    private readonly bool _dueDateSent;
    private readonly string? _inspectorSignedAt;
    private readonly bool _inspectorSignedAtSent;
    private readonly string? _verifierSignedAt;
    private readonly bool _verifierSignedAtSent;
    private readonly string? _stampedAt;
    private readonly bool _stampedAtSent;

    public string? Title { get; init; }

    public string? InspectionCode { get; init; }

    public string? AssetCode { get; init; }

    public string? AssetName { get; init; }

    public string? SourceTask { get; init; }

    public string? Severity { get; init; }

    public string? Owner { get; init; }

    public string? DueDate { get => _dueDate; init { _dueDate = value; _dueDateSent = true; } }

    public string? RecordedValue { get; init; }

    public string? Acceptance { get; init; }

    public string? Observation { get; init; }

    public List<string>? Evidence { get; init; }

    public string? CorrectiveAction { get; init; }

    public string? AssignedTo { get; init; }

    public string? WorkOrder { get; init; }

    public string? WorkOrderStatus { get; init; }

    public string? WorkflowStep { get; init; }

    public List<FindingActivity>? Activity { get; init; }

    /// <summary>Low, Medium, High or Critical; left out: the severity's priority rule.</summary>
    public string? Priority { get; init; }

    public string? Location { get; init; }

    /// <summary>Action Type of the corrective action (Repair / Replace, Inspect / Test, …).</summary>
    public string? ActionType { get; init; }

    public string? ActionPriority { get; init; }

    /// <summary>Target date of the corrective action (yyyy-MM-dd).</summary>
    public string? ActionTargetDate { get; init; }

    public string? InspectorName { get; init; }

    public string? InspectorRole { get; init; }

    public string? InspectorSignedAt { get => _inspectorSignedAt; init { _inspectorSignedAt = value; _inspectorSignedAtSent = true; } }

    public string? VerifierName { get; init; }

    public string? VerifierRole { get; init; }

    public string? VerifierSignedAt { get => _verifierSignedAt; init { _verifierSignedAt = value; _verifierSignedAtSent = true; } }

    public string? StampName { get; init; }

    public string? StampedAt { get => _stampedAt; init { _stampedAt = value; _stampedAtSent = true; } }

    public string? SignRemarks { get; init; }

    public string? Status { get; init; }

    protected void ApplyFields(InspectionFindingEntity finding)
    {
        var previousLevel = FindingRules.Severity(finding.Severity);
        var previousPriority = finding.Priority;
        finding.Title = Title ?? finding.Title;
        finding.InspectionCode = InspectionCode ?? finding.InspectionCode;
        finding.AssetCode = AssetCode ?? finding.AssetCode;
        finding.AssetName = AssetName ?? finding.AssetName;
        finding.SourceTask = SourceTask ?? finding.SourceTask;
        finding.Severity = Severity ?? finding.Severity;
        finding.Owner = Owner ?? finding.Owner;
        if (_dueDateSent) finding.DueDate = DueDate;
        finding.RecordedValue = RecordedValue ?? finding.RecordedValue;
        finding.Acceptance = Acceptance ?? finding.Acceptance;
        finding.Observation = Observation ?? finding.Observation;
        finding.Evidence = Evidence ?? finding.Evidence;
        finding.CorrectiveAction = CorrectiveAction ?? finding.CorrectiveAction;
        finding.AssignedTo = AssignedTo ?? finding.AssignedTo;
        finding.WorkOrder = WorkOrder ?? finding.WorkOrder;
        finding.WorkOrderStatus = WorkOrderStatus ?? finding.WorkOrderStatus;
        finding.WorkflowStep = WorkflowStep ?? finding.WorkflowStep;
        finding.Activity = Activity ?? finding.Activity;
        finding.Severity = FindingRules.Severity(finding.Severity)?.Level ?? finding.Severity;
        finding.Priority = FindingRules.Priority(Priority) ?? Priority ?? finding.Priority;
        // A new severity brings its own priority, unless another priority was chosen with it.
        if (previousLevel is not null && FindingRules.Severity(finding.Severity) is { } newLevel && newLevel != previousLevel && finding.Priority == previousPriority)
        {
            finding.Priority = newLevel.DefaultPriority;
        }

        finding.Location = Location ?? finding.Location;
        finding.ActionType = FindingRules.ActionType(ActionType) ?? finding.ActionType;
        finding.ActionPriority = FindingRules.Priority(ActionPriority) ?? ActionPriority ?? finding.ActionPriority;
        finding.ActionTargetDate = ActionTargetDate ?? finding.ActionTargetDate;
        finding.InspectorName = InspectorName ?? finding.InspectorName;
        finding.InspectorRole = InspectorRole ?? finding.InspectorRole;
        if (_inspectorSignedAtSent) finding.InspectorSignedAt = InspectorSignedAt;
        finding.VerifierName = VerifierName ?? finding.VerifierName;
        finding.VerifierRole = VerifierRole ?? finding.VerifierRole;
        if (_verifierSignedAtSent) finding.VerifierSignedAt = VerifierSignedAt;
        finding.StampName = StampName ?? finding.StampName;
        if (_stampedAtSent) finding.StampedAt = StampedAt;
        finding.SignRemarks = SignRemarks ?? finding.SignRemarks;
        if (string.IsNullOrWhiteSpace(finding.CorrectiveAction))
        {
            finding.ActionStatus = string.Empty;
        }
        else if (string.IsNullOrWhiteSpace(finding.ActionStatus))
        {
            finding.ActionStatus = FindingRules.ActionStatus(finding) is { Length: > 0 } derived ? derived : FindingActionStatuses.Initiated;
            finding.ActionCreatedAt ??= DateTime.UtcNow;
        }
    }
}

public sealed record CreateInspectionFindingRequest : InspectionFindingFields
{
    public string? CreatedBy { get; init; }

    public string? ClientId { get; init; }

    public string? TenantId { get; init; }

    public InspectionFindingEntity ToEntity(string findingCode)
    {
        var finding = new InspectionFindingEntity
        {
            FindingCode = findingCode,
            Status = Status,
            CreatedBy = CreatedBy,
            CreatedAt = DateTime.UtcNow,
            ClientId = ClientId,
            TenantId = TenantId,
            IsDeleted = false
        };

        ApplyFields(finding);
        finding.Status = FindingRules.Status(finding.Status);
        // Priority and due date follow the severity's priority rule when they are left out.
        if (FindingRules.Severity(finding.Severity) is { } level)
        {
            if (string.IsNullOrWhiteSpace(finding.Priority)) finding.Priority = level.DefaultPriority;
            finding.DueDate ??= (finding.CreatedAt ?? DateTime.UtcNow).Date.AddDays(level.DueInDays).ToString("yyyy-MM-dd");
        }

        if (string.IsNullOrWhiteSpace(finding.ActionPriority) && !string.IsNullOrWhiteSpace(finding.CorrectiveAction)) finding.ActionPriority = finding.Priority;
        if (finding.Activity.Count == 0)
        {
            finding.Activity.Add(new FindingActivity
            {
                At = (finding.CreatedAt ?? DateTime.UtcNow).ToString("yyyy-MM-ddTHH:mm:ss"),
                By = CreatedBy ?? string.Empty,
                Text = string.IsNullOrWhiteSpace(finding.SourceTask) ? "Finding created." : $"Finding created from task '{finding.SourceTask}'."
            });
        }

        return finding;
    }
}

public sealed record UpdateInspectionFindingRequest : InspectionFindingFields
{
    public string? UpdatedBy { get; init; }

    public void ApplyTo(InspectionFindingEntity finding)
    {
        ApplyFields(finding);
        if (Status is not null && FindingRules.Status(Status) is var status && !string.Equals(status, finding.Status, StringComparison.OrdinalIgnoreCase))
        {
            finding.Status = status;
            FindingRules.StatusChanged(finding, DateTime.UtcNow);
        }

        finding.UpdatedBy = UpdatedBy;
        finding.UpdatedAt = DateTime.UtcNow;
    }
}

public sealed record InspectionFindingResponse : AuditResponse
{
    private InspectionFindingResponse(InspectionFindingEntity finding)
        : base(finding)
    {
    }

    public string FindingCode { get; init; } = string.Empty;

    public string Title { get; init; } = default!;

    public string InspectionCode { get; init; } = default!;

    public string AssetCode { get; init; } = default!;

    public string AssetName { get; init; } = default!;

    public string SourceTask { get; init; } = default!;

    /// <summary>In the screens' words: Critical, High, Medium or Low (see SeverityLevel for the level).</summary>
    public string Severity { get; init; } = default!;

    public string Owner { get; init; } = default!;

    public string? DueDate { get; init; }

    public string RecordedValue { get; init; } = default!;

    public string Acceptance { get; init; } = default!;

    public string Observation { get; init; } = default!;

    public List<string> Evidence { get; init; } = default!;

    public string CorrectiveAction { get; init; } = default!;

    public string AssignedTo { get; init; } = default!;

    public string WorkOrder { get; init; } = default!;

    public string WorkOrderStatus { get; init; } = default!;

    public string WorkflowStep { get; init; } = default!;

    public List<FindingActivity> Activity { get; init; } = default!;

    public string InspectionTitle { get; init; } = default!;

    public string InspectionTypeName { get; init; } = default!;

    public string PlanCode { get; init; } = default!;

    public string PlanName { get; init; } = default!;

    public string SiteName { get; init; } = default!;

    public string Location { get; init; } = default!;

    /// <summary>Critical, Major, Minor or Trivial (older Low / Medium / High read as Trivial / Minor / Major).</summary>
    public string SeverityLevel { get; init; } = default!;

    public string Priority { get; init; } = default!;

    /// <summary>Open, In Progress, Pending Verification, Closed, or Overdue when open past its due date.</summary>
    public string DisplayStatus { get; init; } = default!;

    /// <summary>As the Defects screen shows it: Open, In Progress or Resolved.</summary>
    public string DefectStatus { get; init; } = default!;

    public bool IsOverdue { get; init; }

    public List<FindingEvidence> EvidenceItems { get; init; } = default!;

    public int EvidenceCount { get; init; }

    public int PhotoCount { get; init; }

    public int VideoCount { get; init; }

    public long EvidenceBytes { get; init; }

    public bool HasCorrectiveAction { get; init; }

    public string ActionType { get; init; } = default!;

    public string ActionPriority { get; init; } = default!;

    public string? ActionTargetDate { get; init; }

    /// <summary>Initiated, In Progress, Completed or Verified (empty: no action yet).</summary>
    public string ActionStatus { get; init; } = default!;

    /// <summary>As the Corrective Action list shows it: Open, In Progress or Completed.</summary>
    public string ActionStatusLabel { get; init; } = default!;

    public DateTime? ActionCreatedAt { get; init; }

    public DateTime? ActionStartedAt { get; init; }

    public DateTime? ActionCompletedAt { get; init; }

    public List<FindingActivity> ActionRemarks { get; init; } = default!;

    public List<FindingVerification> Verifications { get; init; } = default!;

    public DateTime? ClosedAt { get; init; }

    public string InspectorName { get; init; } = default!;

    public string InspectorRole { get; init; } = default!;

    public string? InspectorSignedAt { get; init; }

    public string VerifierName { get; init; } = default!;

    public string VerifierRole { get; init; } = default!;

    public string? VerifierSignedAt { get; init; }

    public string StampName { get; init; } = default!;

    public string? StampedAt { get; init; }

    public string SignRemarks { get; init; } = default!;

    public static InspectionFindingResponse FromEntity(InspectionFindingEntity finding)
    {
        var evidence = FindingRules.AllEvidence(finding);
        var actionStatus = FindingRules.ActionStatus(finding);
        return new InspectionFindingResponse(finding)
        {
            FindingCode = finding.FindingCode,
            Title = finding.Title,
            InspectionCode = finding.InspectionCode,
            AssetCode = finding.AssetCode,
            AssetName = finding.AssetName,
            SourceTask = finding.SourceTask,
            Severity = FindingRules.ScreenSeverity(finding.Severity),
            Owner = finding.Owner,
            DueDate = finding.DueDate,
            RecordedValue = finding.RecordedValue,
            Acceptance = finding.Acceptance,
            Observation = finding.Observation,
            Evidence = finding.Evidence,
            CorrectiveAction = finding.CorrectiveAction,
            AssignedTo = finding.AssignedTo,
            WorkOrder = finding.WorkOrder,
            WorkOrderStatus = finding.WorkOrderStatus,
            WorkflowStep = finding.WorkflowStep,
            Activity = finding.Activity,
            InspectionTitle = finding.InspectionTitle,
            InspectionTypeName = finding.InspectionTypeName,
            PlanCode = finding.PlanCode,
            PlanName = finding.PlanName,
            SiteName = finding.SiteName,
            Location = finding.Location,
            SeverityLevel = FindingRules.Severity(finding.Severity)?.Level ?? finding.Severity,
            Priority = string.IsNullOrWhiteSpace(finding.Priority) ? FindingRules.Severity(finding.Severity)?.DefaultPriority ?? string.Empty : finding.Priority,
            DisplayStatus = FindingRules.DisplayStatus(finding, DateTime.UtcNow.Date),
            DefectStatus = FindingRules.DefectStatus(finding),
            IsOverdue = FindingRules.IsOverdue(finding, DateTime.UtcNow.Date),
            EvidenceItems = evidence,
            EvidenceCount = evidence.Count,
            PhotoCount = evidence.Count(e => e.MediaType == FindingEvidenceTypes.Photo),
            VideoCount = evidence.Count(e => e.MediaType == FindingEvidenceTypes.Video),
            EvidenceBytes = evidence.Sum(e => e.SizeBytes),
            HasCorrectiveAction = !string.IsNullOrWhiteSpace(finding.CorrectiveAction),
            ActionType = finding.ActionType,
            ActionPriority = finding.ActionPriority,
            ActionTargetDate = finding.ActionTargetDate,
            ActionStatus = actionStatus,
            ActionStatusLabel = FindingRules.ActionStatusLabel(actionStatus),
            ActionCreatedAt = finding.ActionCreatedAt,
            ActionStartedAt = finding.ActionStartedAt,
            ActionCompletedAt = finding.ActionCompletedAt,
            ActionRemarks = finding.ActionRemarks,
            Verifications = finding.Verifications,
            ClosedAt = finding.ClosedAt,
            InspectorName = finding.InspectorName,
            InspectorRole = finding.InspectorRole,
            InspectorSignedAt = finding.InspectorSignedAt,
            VerifierName = finding.VerifierName,
            VerifierRole = finding.VerifierRole,
            VerifierSignedAt = finding.VerifierSignedAt,
            StampName = finding.StampName,
            StampedAt = finding.StampedAt,
            SignRemarks = finding.SignRemarks
        };
    }
}
