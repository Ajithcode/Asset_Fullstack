namespace A360.MovementCustody.Api.Contracts;

/// <summary>A compliance rule with its result: assets checked at the last check, and violations still open.</summary>
public sealed record ComplianceRuleResponse(
    string Id,
    string Code,
    string Name,
    string Description,
    string Scope,
    IReadOnlyList<string> Sources,
    string Severity,
    bool Enabled,
    int? HoursLimit,
    int? DaysLimit,
    decimal? ValueThreshold,
    IReadOnlyList<string> ExceptionTypes,
    int AssetsChecked,
    int Violations,
    double Compliance,
    bool AtTarget,
    DateTime? UpdatedAt,
    string? UpdatedBy);

/// <summary>Change a rule: only the fields given change.</summary>
public sealed record UpdateComplianceRuleRequest(
    string? Severity = null,
    bool? Enabled = null,
    int? HoursLimit = null,
    int? DaysLimit = null,
    decimal? ValueThreshold = null,
    List<string>? ExceptionTypes = null,
    string? Name = null,
    string? Description = null);

public sealed record ComplianceViolationResponse(
    string Id,
    string ViolationNumber,
    string RuleCode,
    string RuleName,
    string Severity,
    string Status,
    string AssetId,
    string? AssetCode,
    string? AssetName,
    string? CustodianId,
    string? CustodianName,
    string? CustodianType,
    string? Department,
    string? SiteId,
    string? SiteName,
    string SubjectType,
    string SubjectId,
    string? SubjectNumber,
    string Details,
    DateTime DetectedAt,
    DateTime LastSeenAt,
    double AgeHours,
    string Age,
    string? AcknowledgedBy,
    DateTime? AcknowledgedAt,
    string? ResolvedBy,
    DateTime? ResolvedAt,
    string? Resolution,
    bool AutoResolved);

public sealed record ResolveViolationRequest(string? Resolution);

public sealed record AcknowledgeViolationRequest(string? Remarks);

/// <summary>The header and KPI cards of the Custody Compliance screen.</summary>
public sealed record ComplianceDashboardResponse(
    DateTime? LastCheckedAt,
    int RulesEnabled,
    int RulesTotal,
    double Score,
    double Target,
    int RulesAtTarget,
    string ScoreFormula,
    double CustodyCompliance,
    int ActiveCustodyRecords,
    int UnacknowledgedHandovers,
    int InvalidCustodians,
    int OverdueReturns,
    int OpenDiscrepancies,
    int MissingEvidence,
    int MissingDualCustody,
    int ConfirmationsDue,
    int LocationMismatches,
    int OpenViolations,
    IReadOnlyDictionary<string, int> OpenBySeverity);

public sealed record ComplianceRunResponse(
    string Id,
    string Trigger,
    DateTime StartedAt,
    DateTime FinishedAt,
    double Score,
    double Target,
    int Opened,
    int Resolved,
    int OpenTotal,
    IReadOnlyList<ComplianceRuleRunResponse> Rules);

public sealed record ComplianceRuleRunResponse(string Code, bool Enabled, int AssetsChecked, int Violations, double Compliance);

public sealed record DepartmentComplianceResponse(string Department, int Assets, int Open, double Compliance);

public sealed record CustodianComplianceResponse(
    int Rank,
    string? CustodianId,
    string CustodianName,
    string? CustodianType,
    string? Department,
    string? SiteName,
    bool Inactive,
    int Assets,
    int Open,
    double Compliance);

public sealed record ComplianceTrendPoint(string Month, string Label, double? Score, bool MonthToDate);

public sealed record ComplianceTrendResponse(double Target, IReadOnlyList<ComplianceTrendPoint> Points);

public sealed record ComplianceOptionItem(string Id, string Name);

public sealed record ComplianceOptionsResponse(
    IReadOnlyList<ComplianceOptionItem> Sites,
    IReadOnlyList<string> Departments,
    IReadOnlyList<ComplianceOptionItem> Rules,
    IReadOnlyList<string> Severities,
    IReadOnlyList<string> Statuses,
    IReadOnlyDictionary<string, string> Sources,
    IReadOnlyList<string> ExportTypes,
    double Target);

/// <summary>Signatures and condition photos captured at the handover (Media service URLs). Photos are added to those already kept.</summary>
public sealed record HandoverEvidenceRequest(
    string? SenderSignatureUrl = null,
    string? ReceiverSignatureUrl = null,
    List<string>? PhotoUrls = null,
    string? Source = null);

/// <summary>The second custodian of a high-value asset: a user (User Management) by user id, username or email.</summary>
public sealed record SecondaryCustodianRequest(string? UserId, string? Remarks = null);

/// <summary>The custodian re-confirms possession and condition.</summary>
public sealed record CustodyConfirmationRequest(string? Condition, string? Remarks = null, List<string>? PhotoUrls = null);
