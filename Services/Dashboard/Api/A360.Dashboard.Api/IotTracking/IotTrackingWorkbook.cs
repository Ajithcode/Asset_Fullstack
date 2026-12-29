using A360.Dashboard.Api.AssetOverview;
using A360.Dashboard.Api.Contracts;
using ClosedXML.Excel;

namespace A360.Dashboard.Api.IotTracking;

/// <summary>The Export Report button: the dashboard's figures, its alerts and its sensors as an Excel file.</summary>
public static class IotTrackingWorkbook
{
    public static byte[] Create(IotTrackingResponse overview, IReadOnlyList<IotAlertRow> alerts, IReadOnlyList<IotSensorRow> sensors, IotTrackingQuery query)
    {
        using var workbook = new XLWorkbook();
        var cards = overview.Cards;
        var firmware = overview.TrackingHealth.Firmware;

        AssetOverviewWorkbook.AddSheet(workbook, "Summary", ["Item", "Value", "Change vs previous period", "Unit"],
        [
            ["From (UTC)", overview.From, null, null],
            ["To (UTC)", overview.To.AddDays(-1), null, null],
            ["Site", AssetOverviewQuery.Clean(query.SiteId) ?? "All", null, null],
            ["Asset Type", AssetOverviewQuery.Clean(query.AssetType) ?? "All", null, null],
            ["Status", AssetOverviewQuery.Clean(query.Status) ?? "All", null, null],
            ["Connected Assets", cards.ConnectedAssets.Value, cards.ConnectedAssets.Change, "%"],
            ["Online Now", cards.OnlineNow.Value, null, null],
            ["Online Now (% of connected)", cards.OnlineNow.PercentOfConnected, null, null],
            ["Alerts", cards.Alerts.Value, cards.Alerts.Change, "%"],
            ["Critical Alerts", cards.Alerts.Critical, null, null],
            ["Coverage (%)", cards.Coverage.Value, cards.Coverage.Change, "pts"],
            [$"Data Freshness (%, {cards.FreshnessSlaHours} h)", cards.DataFreshness.Value, cards.DataFreshness.Change, "pts"],
            ["Devices on Latest Firmware", firmware.UpToDate, null, null],
            ["Devices Checked for Firmware", firmware.Checked, null, null],
            ["Sensors Requiring Attention", overview.SensorsRequiringAttention, null, null]
        ]);

        AssetOverviewWorkbook.AddSheet(workbook, "Sites", ["Site", "Connected Assets", "Online", "Idle", "Offline", "Unknown", "Online %"],
            overview.Sites.Select(s => (object?[])[s.Name, s.Assets, s.Online, s.Idle, s.Offline, s.Unknown, s.OnlinePercent]));
        AssetOverviewWorkbook.AddSheet(workbook, "Device Connectivity", ["State", "Devices", "%"],
            overview.TrackingHealth.Connectivity.Select(s => (object?[])[s.Name, s.Count, s.Percent]));
        AssetOverviewWorkbook.AddSheet(workbook, "Asset Health", ["Health", "Assets", "%"], overview.AssetHealth.Health.Select(s => (object?[])[s.Name, s.Count, s.Percent]));
        AssetOverviewWorkbook.AddSheet(workbook, "Utilization", ["Asset Type", "Assets", "Running Hours", "Idle Hours", "Running %", "Idle %"],
            overview.Utilization.Select(u => (object?[])[u.AssetType, u.Assets, u.RunningHours, u.IdleHours, u.RunningPercent, u.IdlePercent]));
        AssetOverviewWorkbook.AddSheet(workbook, "Events", ["Day", "Telemetry Data", "Location Updates", "Geofence Events", "Alerts"],
            overview.Timeline.Points.Select(p => (object?[])[p.Day, p.TelemetryData, p.LocationUpdates, p.GeofenceEvents, p.Alerts]));
        AssetOverviewWorkbook.AddSheet(workbook, "Alerts",
            ["Time (UTC)", "Alert ID", "Asset", "Asset Name", "Site", "Device", "Event Type", "Severity", "Status", "Message"],
            alerts.Select(a => (object?[])[a.RaisedAt, a.AlertId, a.AssetTag ?? a.AssetRegistrationId, a.AssetName, a.Site, a.DeviceId, a.EventType, a.Severity, a.Status, a.Message]));
        AssetOverviewWorkbook.AddSheet(workbook, "Sensors to Check",
            ["Sensor", "Name", "Parameter", "Reading", "Unit", "Low Alarm", "High Alarm", "Reason", "Asset", "Asset Name", "Site"],
            sensors.Select(s => (object?[])[s.SensorId, s.Name, s.Parameter, s.LiveReading, s.Unit, s.LowAlarm, s.HighAlarm, s.Reason, s.AssetTag ?? s.AssetRegistrationId, s.AssetName, s.Site]));

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }
}
