using Microsoft.AspNetCore.Mvc;

namespace A360.Dashboard.Api.Contracts;

/// <summary>
/// The filter bar of the IoT &amp; Tracking Overview dashboard. Empty or "all" means no filter. The period is the last <c>days</c>
/// whole UTC days ending today (default 30), or <c>from</c> … <c>to</c> (both included). Status is the asset's status.
/// </summary>
public sealed class IotTrackingQuery
{
    [FromQuery(Name = "days")]
    public int? Days { get; init; }

    [FromQuery(Name = "from")]
    public DateTime? From { get; init; }

    [FromQuery(Name = "to")]
    public DateTime? To { get; init; }

    /// <summary>A site by id, code or name; "unassigned" for assets without a site.</summary>
    [FromQuery(Name = "siteId")]
    public string? SiteId { get; init; }

    [FromQuery(Name = "assetType")]
    public string? AssetType { get; init; }

    [FromQuery(Name = "status")]
    public string? Status { get; init; }

    public DashboardFilterQuery Dates => new() { Days = Days, From = From, To = To };

    public AssetOverviewQuery Assets => new() { SiteId = SiteId, AssetType = AssetType, Status = Status };
}

public sealed record IotTrackingFiltersResponse(
    IReadOnlyList<AssetOverviewSiteOption> Sites,
    IReadOnlyList<AssetOverviewTypeOption> AssetTypes,
    IReadOnlyList<AssetOverviewOption> Statuses,
    IReadOnlyList<int> Days,
    int DefaultDays);

/// <param name="Change">Against the period before; null when there is nothing to compare with.</param>
/// <param name="ChangeUnit">"%" (relative change) or "pts" (points).</param>
public sealed record IotKpi(double? Value, double? Change = null, string? ChangeUnit = null);

/// <param name="PercentOfConnected">Null when no asset is connected.</param>
public sealed record IotOnlineCard(int Value, double? PercentOfConnected);

public sealed record IotAlertsCard(int Value, int Critical, int Unresolved, double? Change);

/// <param name="ConnectedAssets">Assets with an IoT device or a transmitting tag (BLE, Active RFID); the change is against those already linked when the period started.</param>
/// <param name="Coverage">Percent of the connected assets heard at least once in the period.</param>
/// <param name="DataFreshness">Percent of the connected assets heard in the last <paramref name="FreshnessSlaHours"/> hours of the period.</param>
public sealed record IotTrackingCards(
    IotKpi ConnectedAssets, IotOnlineCard OnlineNow, IotAlertsCard Alerts, IotKpi Coverage, IotKpi DataFreshness, int FreshnessSlaHours);

public sealed record IotStateCount(string Name, int Count, double Percent);

/// <param name="State">Online (heard within 2 minutes), Idle (within 10), Offline (longer ago) or Unknown (never heard).</param>
/// <param name="HasAlert">An unresolved alert was raised in the period.</param>
public sealed record IotAssetLocation(
    string Id, string? AssetRegistrationId, string? AssetTag, string? AssetName, string? AssetType, string? Site, double Latitude, double Longitude,
    string State, DateTime? LastSeenAt, bool HasAlert);

/// <param name="States">Every connected asset by state, also those without a position.</param>
/// <param name="WithAlert">Connected assets with an unresolved alert raised in the period.</param>
/// <param name="WithoutPosition">Connected assets that cannot be drawn: no coordinates.</param>
public sealed record IotLocationWidget(IReadOnlyList<IotStateCount> States, int WithAlert, int WithoutPosition, IReadOnlyList<IotAssetLocation> Assets);

/// <param name="Id">Null for assets without a site.</param>
/// <param name="Assets">Connected assets.</param>
/// <param name="Latitude">Average position of its connected assets that have coordinates.</param>
public sealed record IotSiteRow(
    string? Id, string Name, int Assets, int Online, int Idle, int Offline, int Unknown, double OnlinePercent, double? Latitude, double? Longitude);

/// <param name="Percent">Null when no device could be checked.</param>
/// <param name="Checked">Devices with a firmware version whose model has a latest version recorded; the others cannot be judged.</param>
public sealed record IotFirmwareWidget(double? Percent, int UpToDate, int Checked, int TotalDevices);

/// <summary>The registered IoT devices, gateways included.</summary>
public sealed record IotTrackingHealthWidget(int Devices, IReadOnlyList<IotStateCount> Connectivity, IotFirmwareWidget Firmware);

/// <summary>Every asset of the filter, by the health rule of the Asset Overview dashboard.</summary>
public sealed record IotAssetHealthWidget(int Assets, double? HealthyPercent, IReadOnlyList<IotStateCount> Health);

/// <param name="RunningPercent">Share of the recorded (running + idle) time.</param>
public sealed record IotUtilizationRow(string AssetType, int Assets, double RunningHours, double IdleHours, double RunningPercent, double IdlePercent);

public sealed record IotTimelinePoint(DateTime Day, int TelemetryData, int LocationUpdates, int GeofenceEvents, int Alerts);

public sealed record IotTimelineTotals(int TelemetryData, int LocationUpdates, int GeofenceEvents, int Alerts);

/// <param name="To">Exclusive.</param>
public sealed record IotTimeline(DateTime From, DateTime To, IotTimelineTotals Totals, IReadOnlyList<IotTimelinePoint> Points);

public sealed record IotAlertRow(
    string Id, string? AlertId, DateTime RaisedAt, string? AssetRegistrationId, string? AssetTag, string? AssetName, string? Site, string? DeviceId,
    string? EventType, string? Severity, string? Status, string? Message);

/// <param name="Reason">Above high alarm, Below low alarm or Marked for attention; null when the sensor is fine.</param>
public sealed record IotSensorRow(
    string Id, string? SensorId, string? Name, string? SensorType, string? Parameter, double? LiveReading, string? Unit, double? LowAlarm, double? HighAlarm,
    string? Status, string? Reason, string? DeviceId, string? AssetRegistrationId, string? AssetTag, string? AssetName, string? Site);

/// <param name="To">Exclusive.</param>
/// <param name="Sites">Most online assets first; Top Active Sites shows the first few, View All the rest.</param>
/// <param name="RecentAlerts">The newest alerts of the period; View All is /alerts.</param>
public sealed record IotTrackingResponse(
    DateTime From,
    DateTime To,
    DateTime GeneratedAt,
    IotTrackingCards Cards,
    IotLocationWidget Locations,
    IReadOnlyList<IotSiteRow> Sites,
    IotTrackingHealthWidget TrackingHealth,
    IotAssetHealthWidget AssetHealth,
    IReadOnlyList<IotUtilizationRow> Utilization,
    IotTimeline Timeline,
    int SensorsRequiringAttention,
    IReadOnlyList<IotAlertRow> RecentAlerts);

// ---- Asset Quick View, IoT / Telemetry tab ----

/// <param name="Kind">Device or Tag.</param>
/// <param name="Battery">Percent, as last stored on the device or tag.</param>
public sealed record IotQuickLink(
    string Kind, string Id, string? Name, string? Type, string State, DateTime? LastSeenAt, double? Battery, double? SignalDbm, string? Firmware);

public sealed record IotQuickTelemetry(string State, DateTime? LastSeenAt, IReadOnlyList<IotQuickLink> Links, IReadOnlyList<IotSensorRow> Sensors);

/// <summary>One asset and its place in the filtered list ("1 / 60"); index 0 and nothing else when the list is empty.</summary>
public sealed record IotQuickViewResponse(int Index, int Total, AssetQuickDetail? Asset, IotQuickTelemetry? Telemetry);
