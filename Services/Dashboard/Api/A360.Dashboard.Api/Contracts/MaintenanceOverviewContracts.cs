namespace A360.Dashboard.Api.Contracts;

/// <param name="Value">Null when there is no data to work it out from.</param>
/// <param name="Percent">Share of the period's work orders.</param>
/// <param name="Change">Against the previous period, in percent; null when that has no data.</param>
/// <param name="HigherIsBetter">False when a fall is good news, so the arrow can be coloured.</param>
public sealed record MaintenanceKpi(double? Value, string Unit, double? Percent = null, double? Change = null, bool HigherIsBetter = true);

public sealed record MaintenanceCards(
    MaintenanceKpi TotalWorkOrders,
    MaintenanceKpi Completed,
    MaintenanceKpi InProgress,
    MaintenanceKpi OnHold,
    MaintenanceKpi Overdue,
    MaintenanceKpi Mttr);

public sealed record MaintenanceSlice(string Key, string Name, int Count, double Percent);

public sealed record MaintenanceDonut(int Total, IReadOnlyList<MaintenanceSlice> Items);

/// <summary>Preventive work orders scheduled in the period: Scheduled = Completed + Pending + Overdue.</summary>
/// <param name="Compliance">Completed ÷ scheduled × 100; null when nothing was scheduled.</param>
/// <param name="ChangePoints">Against the previous period, in percentage points.</param>
public sealed record MaintenanceCompliance(double? Compliance, double? ChangePoints, int Scheduled, int Completed, int Pending, int Overdue);

/// <summary>Both figures cover the period's length up to <paramref name="To"/>, so the last point equals the headline.</summary>
public sealed record MaintenanceTrendPoint(string Label, DateTime To, double? Mttr, double? Mtbf);

public sealed record MaintenanceReliability(double? Mttr, double? MttrChange, double? Mtbf, double? MtbfChange, IReadOnlyList<MaintenanceTrendPoint> Points);

public sealed record MaintenanceAmount(string Key, string Name, double Amount, double Percent);

/// <param name="Currency">The configured Dashboard:Currency; null when not set (work orders do not store one).</param>
public sealed record MaintenanceCost(string? Currency, double Total, double? Change, IReadOnlyList<MaintenanceAmount> ByType);

public sealed record MaintenanceDowntimeWidget(double TotalHours, double? Change, double UnplannedHours, double UnplannedPercent, double PlannedHours, double PlannedPercent);

public sealed record MaintenanceAssetCost(string? AssetId, string? AssetTag, string AssetName, double Amount);

/// <param name="Key">overdue, pm-overdue and pm-pending open /work-orders?view=…; in-repair and high-criticality open /assets?view=….</param>
/// <param name="Severity">Critical, Warning or Info.</param>
public sealed record MaintenanceAlert(string Key, string Severity, int Count, string Message);

/// <param name="Status">Completed, In Progress, On Hold or Open; Cancelled orders are never listed.</param>
/// <param name="DueDate">The due date, else the scheduled date.</param>
public sealed record MaintenanceWorkOrderRow(
    string Id, string? WorkOrderId, string? Title, string? AssetId, string? AssetTag, string? AssetName, string Type, string? Priority, string Status, bool IsOverdue,
    string? Site, string? Technician, DateTime? ScheduledDate, DateTime? DueDate, double Cost);

public sealed record MaintenanceAssetRow(string Id, string? AssetRegistrationId, string? AssetTag, string? AssetName, string? Category, string? Criticality, string? Status, string? Site);

public sealed record MaintenanceOverviewResponse(
    DateTime From,
    DateTime To,
    DateTime GeneratedAt,
    MaintenanceCards Cards,
    MaintenanceDonut WorkOrdersByType,
    MaintenanceCompliance Compliance,
    MaintenanceReliability Reliability,
    MaintenanceDonut WorkOrderStatus,
    MaintenanceCost Cost,
    MaintenanceDowntimeWidget Downtime,
    IReadOnlyList<MaintenanceWorkOrderRow> Upcoming,
    IReadOnlyList<MaintenanceAssetCost> TopAssetsByCost,
    IReadOnlyList<MaintenanceAlert> Alerts);
