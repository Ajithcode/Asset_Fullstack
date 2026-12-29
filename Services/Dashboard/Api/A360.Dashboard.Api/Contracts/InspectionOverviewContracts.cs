namespace A360.Dashboard.Api.Contracts;

/// <param name="Value">Null when there is no data to work it out from.</param>
/// <param name="Percent">Share of the period's inspections.</param>
/// <param name="Change">Against the previous period; null when that has no data.</param>
/// <param name="ChangeUnit">"%" (relative change) or "pts" (percentage points, for values that are percentages).</param>
/// <param name="HigherIsBetter">False when a rise is bad news, so the arrow can be coloured.</param>
public sealed record InspectionKpi(double? Value, string Unit, double? Percent = null, double? Change = null, string? ChangeUnit = null, bool HigherIsBetter = true);

/// <summary>Total = Completed + InProgress + Scheduled + Overdue.</summary>
public sealed record InspectionCards(
    InspectionKpi TotalInspections,
    InspectionKpi Completed,
    InspectionKpi InProgress,
    InspectionKpi Scheduled,
    InspectionKpi Overdue,
    InspectionKpi ComplianceRate);

public sealed record InspectionSlice(string Key, string Name, int Count, double Percent);

public sealed record InspectionBreakdown(int Total, IReadOnlyList<InspectionSlice> Items);

/// <summary>Covers the period's length up to <paramref name="To"/>, so the last point equals the headline.</summary>
public sealed record InspectionTrendPoint(string Label, DateTime To, double? Compliance);

/// <param name="Compliance">Passed (with or without remarks) ÷ completed × 100.</param>
public sealed record InspectionComplianceTrend(double? Compliance, double? ChangePoints, IReadOnlyList<InspectionTrendPoint> Points);

/// <param name="Adherence">OnSchedule ÷ all inspections of the period × 100.</param>
/// <param name="Missed">Overdue, or completed after the due date.</param>
public sealed record InspectionScheduleStatus(double? Adherence, double? ChangePoints, int OnSchedule, double OnSchedulePercent, int Missed, double MissedPercent);

/// <param name="Key">The view of /inspections that lists the records behind it.</param>
/// <param name="Severity">Critical, Warning or Info.</param>
public sealed record InspectionAlert(string Key, string Severity, int Count, string Message);

/// <param name="Id">The record's id in the Inspection service.</param>
/// <param name="Status">Completed, In Progress, Scheduled or Overdue, as it stood when the period ended (now, for a running one).</param>
/// <param name="Result">Passed, Passed with remarks or Failed; null until completed.</param>
public sealed record InspectionRow(
    string Id, string? InspectionId, string? Title, string? AssetId, string? AssetTag, string? AssetName, string? Location, string? Site, string Type, DateTime? DueDate,
    string? Priority, string Status, string? Result, string? AssignedTo, DateTime? CompletedAt);

public sealed record InspectionOverviewResponse(
    DateTime From,
    DateTime To,
    DateTime GeneratedAt,
    InspectionCards Cards,
    InspectionBreakdown InspectionsByType,
    InspectionComplianceTrend ComplianceTrend,
    InspectionBreakdown Results,
    InspectionBreakdown FindingsBySeverity,
    InspectionBreakdown CorrectiveActions,
    InspectionBreakdown InspectionsByAssetCategory,
    InspectionScheduleStatus Schedule,
    IReadOnlyList<InspectionRow> Upcoming,
    IReadOnlyList<InspectionAlert> Alerts);
