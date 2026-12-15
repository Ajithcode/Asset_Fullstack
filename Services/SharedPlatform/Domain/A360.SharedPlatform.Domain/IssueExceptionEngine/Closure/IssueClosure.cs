using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IssueExceptionEngine.Closure;

/// <summary>
/// How a record was resolved, verified, approved and closed (the Closure screen). Steps:
/// Resolution (summary written) → Verify (method, verifier, date) → Approve (owner / manager) → Close.
/// </summary>
public sealed class IssueClosure
{
    [BsonElement("resolution_summary")]
    public string? ResolutionSummary { get; set; }

    /// <summary>On-site Inspection, Remote Monitoring, Test / Validation …</summary>
    [BsonElement("verification_method")]
    public string? VerificationMethod { get; set; }

    [BsonElement("verified_by")]
    public IssuePerson? VerifiedBy { get; set; }

    [BsonElement("verification_date")]
    public DateTime? VerificationDate { get; set; }

    [BsonElement("closure_remarks")]
    public string? ClosureRemarks { get; set; }

    /// <summary>Under Validation until verified, then Resolved.</summary>
    [BsonElement("resolution_status")]
    public string ResolutionStatus { get; set; } = IssueResolutionStatus.UnderValidation;

    /// <summary>Pending, Approved or Rejected (null until verified).</summary>
    [BsonElement("approval_status")]
    public string? ApprovalStatus { get; set; }

    [BsonElement("approvals")]
    public List<IssueClosureApproval> Approvals { get; set; } = [];

    [BsonElement("attachments")]
    public List<IssueAttachment> Attachments { get; set; } = [];

    [BsonElement("resolved_at")]
    public DateTime? ResolvedAt { get; set; }

    [BsonElement("resolved_by")]
    public string? ResolvedBy { get; set; }
}

public sealed class IssueClosureApproval
{
    [BsonElement("decision")]
    public string Decision { get; set; } = null!;

    [BsonElement("by")]
    public string By { get; set; } = null!;

    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("comment")]
    public string? Comment { get; set; }
}

public static class IssueResolutionStatus
{
    public const string UnderValidation = "Under Validation";
    public const string Resolved = "Resolved";
}

public static class IssueApprovalStatus
{
    public const string Pending = "Pending";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
}

/// <summary>The steps of the Closure Workflow panel.</summary>
public static class IssueClosureSteps
{
    public const string Resolution = "Resolution";
    public const string Verify = "Verify";
    public const string Approve = "Approve";
    public const string Close = "Close";

    public static readonly string[] All = [Resolution, Verify, Approve, Close];
}
