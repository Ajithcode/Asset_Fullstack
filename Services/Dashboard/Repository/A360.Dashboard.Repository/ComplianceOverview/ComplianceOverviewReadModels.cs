namespace A360.Dashboard.Repository.ComplianceOverview;

/// <summary>
/// One thing that has to be complied with: an assessment (done, with an outcome) or an obligation still to be met by a date.
/// </summary>
/// <param name="Source">Inspection, Compliance Inspection, Calibration or Asset Audit.</param>
/// <param name="Kind">What the category is worked out from: the inspection type and its category.</param>
/// <param name="RaisedAt">When a follow-up obligation came into being; null when it always counts.</param>
/// <param name="DoneAt">When it was assessed or met.</param>
/// <param name="IsAssessment">False for a follow-up date (next inspection, next calibration, an audit's end): once met, only its assessment counts.</param>
/// <param name="FailedSeverity">Critical, Major or Minor when it failed; null when it passed or is not assessed.</param>
/// <param name="MarkedOverdue">Stored as Overdue, whatever its date.</param>
public sealed record ComplianceItem(
    string Source,
    string Id,
    string? Reference,
    string? Requirement,
    string? Standard,
    string Kind,
    string? AssetKey,
    string? AssetName,
    string? SiteName,
    string? Location,
    DateTime? RaisedAt,
    DateTime? DueAt,
    DateTime? DoneAt,
    bool IsAssessment,
    string? FailedSeverity,
    IReadOnlyList<ComplianceIssue> Issues,
    bool MarkedOverdue = false);

/// <summary>A finding of an inspection.</summary>
public sealed record ComplianceIssue(string? Reference, string? Title, string? Severity, string? Status, DateTime? RaisedAt, DateTime? ClosedAt);

/// <param name="Source">Employee, Technician, Asset Document or Work Permit.</param>
/// <param name="Holder">The person, asset or job it is for.</param>
/// <param name="ExpiresAt">Null when it does not expire.</param>
public sealed record ComplianceCertificate(
    string Source, string Id, string? Number, string? Name, string? Holder, string? AssetKey, string? SiteId, string? SiteName, DateTime? ExpiresAt);
