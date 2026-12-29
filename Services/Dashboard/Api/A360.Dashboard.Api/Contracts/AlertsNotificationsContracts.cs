namespace A360.Dashboard.Api.Contracts;

/// <param name="Percent">Share of the period's alerts.</param>
/// <param name="Change">Against the previous period, in percent; null when that has no data.</param>
public sealed record AlertsKpi(int Value, double? Percent = null, double? Change = null);

/// <summary>TotalAlerts = Critical + High + Medium + Low.</summary>
/// <param name="NotificationsSent">Delivered, pending and failed ones; those never sent (channel off) are not counted.</param>
public sealed record AlertsCards(AlertsKpi TotalAlerts, AlertsKpi Critical, AlertsKpi High, AlertsKpi Medium, AlertsKpi Low, AlertsKpi NotificationsSent);

public sealed record AlertsSlice(string Key, string Name, int Count, double Percent);

public sealed record AlertsBreakdown(int Total, IReadOnlyList<AlertsSlice> Items);

public sealed record AlertsTrendPoint(string Label, DateTime From, DateTime To, int Critical, int High, int Medium, int Low);

/// <param name="Id">Null for alerts without a site.</param>
public sealed record AlertsSiteRow(string? Id, string Name, int Critical, int High, int Medium, int Low, int Total);

/// <param name="DeliveryRate">Delivered ÷ (delivered + pending + failed) × 100; null when nothing was sent.</param>
/// <param name="Skipped">Never sent because the channel is off, not set up or at its daily limit; in no other figure.</param>
public sealed record AlertsDelivery(int Total, double? DeliveryRate, IReadOnlyList<AlertsSlice> Items, int Skipped);

/// <param name="Id">The record's id in the service of its <paramref name="Source"/>.</param>
/// <param name="Source">IoTAlert, WorkOrder, Inspection, ComplianceItem, Certificate, Assessment or SparePart.</param>
/// <param name="Reference">The number people know it by: the alert, work order or inspection number.</param>
/// <param name="Severity">Critical, High, Medium or Low.</param>
/// <param name="Status">Open, In Progress, Acknowledged or Closed, as it is now.</param>
/// <param name="AgeMinutes">Since it was raised; null once closed.</param>
public sealed record AlertsRow(
    string Id, string Source, string? Reference, string Description, string Module, string Severity, string Status, DateTime RaisedAt, int? AgeMinutes,
    string? AssetId, string? AssetTag, string? AssetName, string? Site);

/// <summary>
/// Cards, ByModule, Trend, Status and BySite count the alerts raised in the period. TopActive and Aging are every alert not
/// closed now, whenever it was raised, so old ones are not hidden.
/// </summary>
public sealed record AlertsNotificationsResponse(
    DateTime From,
    DateTime To,
    DateTime GeneratedAt,
    AlertsCards Cards,
    AlertsBreakdown ByModule,
    IReadOnlyList<AlertsTrendPoint> Trend,
    AlertsBreakdown Status,
    IReadOnlyList<AlertsRow> TopActive,
    IReadOnlyList<AlertsSiteRow> BySite,
    AlertsDelivery Delivery,
    AlertsBreakdown Aging,
    AlertsBreakdown Channels);
