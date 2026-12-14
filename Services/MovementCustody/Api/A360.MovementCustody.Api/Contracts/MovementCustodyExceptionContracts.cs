namespace A360.MovementCustody.Api.Contracts;

public sealed record ExceptionLinkResponse(string Type, string? Id, string? Number, string? Note);

public sealed record ExceptionPersonResponse(string? Type, string? Id, string Name, string? Department);

public sealed record ExceptionActivityResponse(DateTime At, string? By, string Action, string? FromStatus, string? ToStatus, string? Remarks);

/// <summary>One row of the Exceptions table, with its SLA state.</summary>
public sealed record MovementCustodyExceptionResponse(
    string Id,
    string ExceptionNumber,
    string ExceptionType,
    string Severity,
    string Status,
    bool Open,
    string AssetId,
    string? AssetCode,
    string? AssetName,
    string Title,
    string? Details,
    DateTime DetectedAt,
    DateTime LastDetectedAt,
    int Occurrences,
    string? DetectedBy,
    IReadOnlyList<string> Sources,
    string SourceModule,
    string? SourceReference,
    string? SiteId,
    string? SiteName,
    string? ExpectedLocation,
    string? ObservedLocation,
    ExceptionLinkResponse? LinkedTransaction,
    ExceptionPersonResponse? CurrentCustodian,
    ExceptionPersonResponse? AssignedTo,
    DateTime? AssignedAt,
    double AgeHours,
    string Age,
    int? SlaHours,
    DateTime? DueAt,
    double? SlaUsedPercent,
    bool SlaBreached,
    string? RootCause,
    string? CorrectiveAction,
    string? AcknowledgedBy,
    DateTime? AcknowledgedAt,
    string? ResolvedBy,
    DateTime? ResolvedAt,
    string? Resolution,
    string? ClosedBy,
    DateTime? ClosedAt,
    bool Manual,
    IReadOnlyList<ExceptionActivityResponse> History);

/// <summary>The Exceptions screen: the rows, plus the count per type chip (other filters applied, type not).</summary>
public sealed record ExceptionListResponse(
    int Total,
    IReadOnlyDictionary<string, int> CountsByType,
    IReadOnlyList<MovementCustodyExceptionResponse> Items);

public sealed record MovementCustodyExceptionSummary(
    int Open,
    int Detected,
    int Investigating,
    int Assigned,
    int CorrectiveAction,
    int Resolved,
    int Closed,
    int Dismissed,
    int SlaBreached,
    int Unassigned,
    IReadOnlyDictionary<string, int> OpenByType,
    IReadOnlyDictionary<string, int> OpenBySeverity,
    IReadOnlyDictionary<string, int> OpenBySite,
    double? MeanHoursToResolve);

/// <summary>One row of the Exception Trigger Reference.</summary>
public sealed record ExceptionTriggerResponse(
    string Type, string Trigger, IReadOnlyList<string> DetectedFrom, string DefaultSeverity, int SlaHours, bool ManualAllowed, int InCurrentView);

public sealed record ExceptionOptionItem(string Id, string Name);

public sealed record ExceptionOptionsResponse(
    IReadOnlyList<string> Types,
    IReadOnlyList<string> Statuses,
    IReadOnlyList<string> OpenStages,
    IReadOnlyList<string> Severities,
    IReadOnlyList<ExceptionOptionItem> Sites,
    IReadOnlyList<string> LinkedTypes,
    IReadOnlyDictionary<string, string> Sources);

/// <summary>Raise an exception by hand (Missing Asset, Receipt Discrepancy, Asset Damage…).</summary>
public sealed record CreateExceptionRequest(
    string? ExceptionType,
    string? AssetId,
    string? Title = null,
    string? Details = null,
    string? Severity = null,
    string? DetectedBy = null,
    string? ExpectedLocation = null,
    string? ObservedLocation = null,
    string? LinkedType = null,
    string? LinkedNumber = null,
    DateTime? DetectedAt = null,
    string? AssignTo = null,
    string? ClientId = null);

/// <summary>Change an open exception; only the fields given change.</summary>
public sealed record UpdateExceptionRequest(
    string? Title = null,
    string? Details = null,
    string? Severity = null,
    string? ExpectedLocation = null,
    string? ObservedLocation = null,
    string? RootCause = null,
    string? CorrectiveAction = null,
    int? SlaHours = null);

/// <summary>A user (user id, username or email) or a team / desk name.</summary>
public sealed record AssignExceptionRequest(string? AssignTo, string? Remarks = null);

public sealed record CorrectiveActionRequest(string? RootCause, string? CorrectiveAction, string? Remarks = null);

public sealed record ExceptionDecisionRequest(string? Remarks, string? RootCause = null, string? CorrectiveAction = null);
