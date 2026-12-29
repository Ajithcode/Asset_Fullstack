namespace A360.Dashboard.Api.Contracts;

/// <param name="Value">The headline number; null when there is no data to work it out from.</param>
/// <param name="Percent">The card's share of all assets, e.g. Assets in Service 46 (76.7%).</param>
/// <param name="Change">Against the previous period; null when that has no data.</param>
/// <param name="ChangeUnit">"%" (relative change) or "pts" (percentage points, for values that are percentages).</param>
/// <param name="HigherIsBetter">False when a rise is bad news, so the arrow can be coloured.</param>
public sealed record ExecutiveKpi(double? Value, string Unit, double? Percent = null, double? Change = null, string? ChangeUnit = null, bool HigherIsBetter = true);

public sealed record ExecutiveCards(
    ExecutiveKpi TotalAssets,
    ExecutiveKpi AssetsInService,
    ExecutiveKpi AssetsWithIssues,
    ExecutiveKpi OpenWorkOrders,
    ExecutiveKpi PmCompliance,
    ExecutiveKpi AssetUtilization);

public sealed record ExecutiveSlice(string Key, string Name, int Count, double Percent);

public sealed record ExecutiveStatusWidget(int Total, IReadOnlyList<ExecutiveSlice> Items);

public sealed record ExecutiveWorkOrderWidget(int Open, double? Change, IReadOnlyList<ExecutiveSlice> ByType);

/// <param name="Compliance">Completed ÷ scheduled × 100; null when nothing was scheduled.</param>
/// <param name="Overdue">Scheduled, not completed, and past the due date.</param>
public sealed record ExecutiveMaintenanceWidget(double? Compliance, double? Change, int Completed, int Scheduled, int Overdue);

/// <param name="Utilization">Null when no running or idle time was recorded in the interval.</param>
public sealed record ExecutiveTrendPoint(string Label, DateTime From, DateTime To, double? Utilization);

public sealed record ExecutiveUtilizationWidget(double? Utilization, double? Change, IReadOnlyList<ExecutiveTrendPoint> Points);

/// <param name="Id">The site id; null for the assets without a site.</param>
/// <param name="Latitude">The average position of the site's assets that have coordinates; null when none has.</param>
public sealed record ExecutiveSiteRow(
    string? Id, string Name, int TotalAssets, int InService, int WithIssues, int OpenWorkOrders, double? Utilization, double? Latitude, double? Longitude);

/// <param name="Priority">High, Medium or Low.</param>
public sealed record ExecutiveAlertCount(string Priority, int Count);

public sealed record ExecutiveAlertsWidget(int Total, IReadOnlyList<ExecutiveAlertCount> Items);

/// <param name="Source">IoT, WorkOrder, Inspection, SparePart or Maintenance.</param>
public sealed record ExecutiveAlert(string Id, string Source, string Priority, string Title, string? Detail, string? AssetId, string? AssetName, DateTime OccurredAt);

public sealed record ExecutiveAlertsPage(IReadOnlyList<ExecutiveAlert> Items, int Page, int PageSize, int Total);

/// <param name="Key">utilization, pm-compliance, work-orders or attention.</param>
/// <param name="Tone">positive, negative or neutral.</param>
public sealed record ExecutiveInsight(string Key, string Tone, string Message);

public sealed record ExecutiveDashboardResponse(
    DateTime From,
    DateTime To,
    DateTime GeneratedAt,
    ExecutiveCards Cards,
    ExecutiveStatusWidget AssetStatus,
    ExecutiveWorkOrderWidget WorkOrders,
    ExecutiveMaintenanceWidget Maintenance,
    ExecutiveUtilizationWidget UtilizationTrend,
    IReadOnlyList<ExecutiveSlice> AssetsByCategory,
    IReadOnlyList<ExecutiveSiteRow> Sites,
    ExecutiveAlertsWidget Alerts,
    IReadOnlyList<ExecutiveInsight> Insights);
