using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Inspection.Domain.Entities;

[BsonIgnoreExtraElements]
public sealed class FindingActivity
{
    [BsonElement("at")]
    public string At { get; set; } = string.Empty;

    [BsonElement("by")]
    public string By { get; set; } = string.Empty;

    [BsonElement("text")]
    public string Text { get; set; } = string.Empty;
}

[BsonIgnoreExtraElements]
public sealed class InspectionFinding : BaseEntity
{
    [BsonElement("finding_code")]
    public string FindingCode { get; set; } = string.Empty;

    [BsonElement("title")]
    public string Title { get; set; } = string.Empty;

    [BsonElement("inspection_code")]
    public string InspectionCode { get; set; } = string.Empty;

    [BsonElement("asset_code")]
    public string AssetCode { get; set; } = string.Empty;

    [BsonElement("asset_name")]
    public string AssetName { get; set; } = string.Empty;

    [BsonElement("source_task")]
    public string SourceTask { get; set; } = string.Empty;

    [BsonElement("severity")]
    public string Severity { get; set; } = string.Empty;

    [BsonElement("owner")]
    public string Owner { get; set; } = string.Empty;

    [BsonElement("due_date")]
    public string? DueDate { get; set; }

    [BsonElement("recorded_value")]
    public string RecordedValue { get; set; } = string.Empty;

    [BsonElement("acceptance")]
    public string Acceptance { get; set; } = string.Empty;

    [BsonElement("observation")]
    public string Observation { get; set; } = string.Empty;

    [BsonElement("evidence")]
    public List<string> Evidence { get; set; } = [];

    [BsonElement("corrective_action")]
    public string CorrectiveAction { get; set; } = string.Empty;

    [BsonElement("assigned_to")]
    public string AssignedTo { get; set; } = string.Empty;

    [BsonElement("work_order")]
    public string WorkOrder { get; set; } = string.Empty;

    [BsonElement("work_order_status")]
    public string WorkOrderStatus { get; set; } = string.Empty;

    [BsonElement("workflow_step")]
    public string WorkflowStep { get; set; } = string.Empty;

    [BsonElement("activity")]
    public List<FindingActivity> Activity { get; set; } = [];

    // ------------------------------------------------ linked inspection (filled from InspectionCode)

    [BsonElement("inspection_title")]
    public string InspectionTitle { get; set; } = string.Empty;

    [BsonElement("inspection_type_name")]
    public string InspectionTypeName { get; set; } = string.Empty;

    [BsonElement("plan_code")]
    public string PlanCode { get; set; } = string.Empty;

    [BsonElement("plan_name")]
    public string PlanName { get; set; } = string.Empty;

    [BsonElement("site_name")]
    public string SiteName { get; set; } = string.Empty;

    [BsonElement("location")]
    public string Location { get; set; } = string.Empty;

    // ------------------------------------------------ classification

    /// <summary>Low, Medium, High or Critical; from the severity's priority rule when not chosen.</summary>
    [BsonElement("priority")]
    public string Priority { get; set; } = string.Empty;

    // ------------------------------------------------ evidence

    /// <summary>Uploaded photos / videos with their capture details (<see cref="Evidence"/> keeps the older file names).</summary>
    [BsonElement("evidence_items")]
    public List<FindingEvidence> EvidenceItems { get; set; } = [];

    // ------------------------------------------------ corrective action (CorrectiveAction holds the description, AssignedTo the assignee)

    /// <summary>Repair / Replace, Adjust / Calibrate, Clean / Lubricate, Inspect / Test, Training, Procedure Update, Other.</summary>
    [BsonElement("action_type")]
    public string ActionType { get; set; } = string.Empty;

    [BsonElement("action_priority")]
    public string ActionPriority { get; set; } = string.Empty;

    [BsonElement("action_target_date")]
    public string? ActionTargetDate { get; set; }

    /// <summary>Empty (no action yet), Initiated, In Progress, Completed or Verified; see <see cref="FindingActionStatuses"/>.</summary>
    [BsonElement("action_status")]
    public string ActionStatus { get; set; } = string.Empty;

    [BsonElement("action_created_at")]
    public DateTime? ActionCreatedAt { get; set; }

    [BsonElement("action_started_at")]
    public DateTime? ActionStartedAt { get; set; }

    [BsonElement("action_completed_at")]
    public DateTime? ActionCompletedAt { get; set; }

    [BsonElement("action_remarks")]
    public List<FindingActivity> ActionRemarks { get; set; } = [];

    // ------------------------------------------------ verification and closure

    [BsonElement("verifications")]
    public List<FindingVerification> Verifications { get; set; } = [];

    [BsonElement("closed_at")]
    public DateTime? ClosedAt { get; set; }

    // ------------------------------------------------ sign-off and official stamp (Finding Sign-off page; empty until signed)

    [BsonElement("inspector_name")]
    public string InspectorName { get; set; } = string.Empty;

    [BsonElement("inspector_role")]
    public string InspectorRole { get; set; } = string.Empty;

    [BsonElement("inspector_signed_at")]
    public string? InspectorSignedAt { get; set; }

    [BsonElement("verifier_name")]
    public string VerifierName { get; set; } = string.Empty;

    [BsonElement("verifier_role")]
    public string VerifierRole { get; set; } = string.Empty;

    [BsonElement("verifier_signed_at")]
    public string? VerifierSignedAt { get; set; }

    [BsonElement("stamp_name")]
    public string StampName { get; set; } = string.Empty;

    [BsonElement("stamped_at")]
    public string? StampedAt { get; set; }

    [BsonElement("sign_remarks")]
    public string SignRemarks { get; set; } = string.Empty;
}

[BsonIgnoreExtraElements]
public sealed class FindingEvidence
{
    [BsonElement("evidence_id")]
    public string EvidenceId { get; set; } = string.Empty;

    [BsonElement("file_name")]
    public string FileName { get; set; } = string.Empty;

    [BsonElement("url")]
    public string Url { get; set; } = string.Empty;

    /// <summary>Photo or Video.</summary>
    [BsonElement("media_type")]
    public string MediaType { get; set; } = FindingEvidenceTypes.Photo;

    [BsonElement("content_type")]
    public string ContentType { get; set; } = string.Empty;

    [BsonElement("size_bytes")]
    public long SizeBytes { get; set; }

    /// <summary>Finding (when raised) or Verification (after the action).</summary>
    [BsonElement("stage")]
    public string Stage { get; set; } = FindingEvidenceTypes.FindingStage;

    [BsonElement("captured_at")]
    public DateTime? CapturedAt { get; set; }

    [BsonElement("captured_by")]
    public string CapturedBy { get; set; } = string.Empty;

    /// <summary>Mobile App, Web, Camera, Drone …</summary>
    [BsonElement("capture_device")]
    public string CaptureDevice { get; set; } = string.Empty;

    [BsonElement("location")]
    public string Location { get; set; } = string.Empty;

    [BsonElement("caption")]
    public string Caption { get; set; } = string.Empty;

    [BsonElement("uploaded_at")]
    public DateTime UploadedAt { get; set; }

    [BsonElement("uploaded_by")]
    public string UploadedBy { get; set; } = string.Empty;
}

[BsonIgnoreExtraElements]
public sealed class FindingVerification
{
    /// <summary>Verified (close the finding), NotVerified (reopen) or Partial (more action); see <see cref="FindingVerificationResults"/>.</summary>
    [BsonElement("result")]
    public string Result { get; set; } = string.Empty;

    [BsonElement("verified_by")]
    public string VerifiedBy { get; set; } = string.Empty;

    [BsonElement("verified_at")]
    public DateTime VerifiedAt { get; set; }

    [BsonElement("remarks")]
    public string Remarks { get; set; } = string.Empty;

    /// <summary>Ids of the after-action evidence attached with this verification.</summary>
    [BsonElement("evidence_ids")]
    public List<string> EvidenceIds { get; set; } = [];

    [BsonElement("recorded_at")]
    public DateTime RecordedAt { get; set; }

    [BsonElement("recorded_by")]
    public string RecordedBy { get; set; } = string.Empty;
}

public static class FindingStatuses
{
    public const string Open = "Open";
    public const string InProgress = "In Progress";
    public const string PendingVerification = "Pending Verification";
    public const string Closed = "Closed";
    public const string Cancelled = "Cancelled";

    public static readonly string[] All = [Open, InProgress, PendingVerification, Closed, Cancelled];

    /// <summary>Closed, plus the older words that meant closed.</summary>
    public static bool IsClosed(string? status) => InspectionResults.ClosedFindingStatuses.Contains(status ?? string.Empty, StringComparer.OrdinalIgnoreCase);
}

public static class FindingActionStatuses
{
    public const string Initiated = "Initiated";
    public const string InProgress = "In Progress";
    public const string Completed = "Completed";
    public const string Verified = "Verified";

    public static readonly string[] All = [Initiated, InProgress, Completed, Verified];
}

public static class FindingVerificationResults
{
    public const string Verified = "Verified";
    public const string NotVerified = "NotVerified";
    public const string Partial = "Partial";
}

public static class FindingEvidenceTypes
{
    public const string Photo = "Photo";
    public const string Video = "Video";
    public const string FindingStage = "Finding";
    public const string VerificationStage = "Verification";
}
