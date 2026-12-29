namespace A360.Dashboard.Api.Contracts;

/// <param name="Value">Null when there is no data to work it out from.</param>
/// <param name="Percent">Share of the counted items (compliant + minor + major + overdue).</param>
/// <param name="Change">Against the previous period; null when that has no data.</param>
/// <param name="ChangeUnit">"%" (relative change) or "pts" (percentage points, for values that are percentages).</param>
/// <param name="HigherIsBetter">False when a rise is bad news, so the arrow can be coloured.</param>
public sealed record ComplianceKpi(double? Value, string Unit, double? Percent = null, double? Change = null, string? ChangeUnit = null, bool HigherIsBetter = true);

/// <summary>OverallCompliance = Compliant ÷ (Compliant + Minor + Major + Overdue). Due items are not counted until assessed or overdue.</summary>
public sealed record ComplianceCards(
    ComplianceKpi OverallCompliance,
    ComplianceKpi CompliantItems,
    ComplianceKpi MinorNonCompliance,
    ComplianceKpi MajorNonCompliance,
    ComplianceKpi DueForCompliance,
    ComplianceKpi OverdueCompliance);

/// <param name="Compliance">Null without items.</param>
/// <param name="ChangePoints">Against the previous period, in percentage points.</param>
public sealed record ComplianceShare(string Key, string Name, double? Compliance, double? ChangePoints, int Items, int Compliant);

/// <summary>Covers the period's length up to <paramref name="To"/>, so the last point equals the headline.</summary>
public sealed record ComplianceTrendPoint(string Label, DateTime To, double? Compliance);

public sealed record ComplianceTrend(double? Compliance, double? ChangePoints, IReadOnlyList<ComplianceTrendPoint> Points);

/// <param name="Status">Compliant when at or above the target, else Below Target.</param>
public sealed record ComplianceStandard(string Name, string Status, double Compliance, int Items);

public sealed record ComplianceDueBucket(string Key, string Name, int Count, double Percent);

public sealed record ComplianceSchedule(int Total, IReadOnlyList<ComplianceDueBucket> Items);

/// <summary>Total = Valid + Expiring + Expired.</summary>
public sealed record ComplianceCertificates(int Total, int Valid, int Expiring, int Expired);

/// <param name="Key">What to open: a view of /items, or certificates-expiring / certificates-expired (views expiring and expired of /certificates), or improvement.</param>
/// <param name="Severity">Critical, Warning, Info or Success.</param>
public sealed record ComplianceInsight(string Key, string Severity, int? Count, string Message);

/// <param name="Source">Inspection, Compliance Inspection, Calibration or Asset Audit.</param>
/// <param name="Reference">The worst open finding's number, else the record's own.</param>
/// <param name="State">Compliant, Minor, Major, Overdue or Due.</param>
/// <param name="ActionStatus">Open, In Progress or Pending (verification) for a non-compliance; else null.</param>
public sealed record ComplianceItemRow(
    string Source, string Id, string? Reference, string? AssetId, string? AssetTag, string? AssetName, string? Location, string? Site, string? Requirement, string? Standard,
    string Category, string State, string? ActionStatus, DateTime? DueDate, DateTime? AssessedAt);

/// <param name="Source">Employee, Technician, Asset Document or Work Permit.</param>
/// <param name="Status">Valid, Expiring (within 30 days) or Expired.</param>
public sealed record ComplianceCertificateRow(string Source, string Id, string? Number, string? Name, string? Holder, string? Site, DateTime? ExpiresAt, string Status);

public sealed record ComplianceOverviewResponse(
    DateTime From,
    DateTime To,
    DateTime GeneratedAt,
    double Target,
    ComplianceCards Cards,
    IReadOnlyList<ComplianceShare> ByCategory,
    ComplianceTrend Trend,
    IReadOnlyList<ComplianceShare> BySite,
    IReadOnlyList<ComplianceStandard> Standards,
    ComplianceSchedule Schedule,
    ComplianceCertificates Certificates,
    IReadOnlyList<ComplianceItemRow> NonCompliance,
    IReadOnlyList<ComplianceInsight> Insights);
