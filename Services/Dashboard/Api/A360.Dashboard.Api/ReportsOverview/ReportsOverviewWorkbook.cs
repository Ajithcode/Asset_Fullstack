using A360.Dashboard.Api.AssetOverview;
using A360.Dashboard.Api.Contracts;
using ClosedXML.Excel;

namespace A360.Dashboard.Api.ReportsOverview;

/// <summary>The Export button: the dashboard's figures, the report library and the schedules as an Excel file.</summary>
public static class ReportsOverviewWorkbook
{
    public static byte[] Create(ReportsOverviewResponse overview, IReadOnlyList<ReportsRow> library, IReadOnlyList<ReportsScheduleRow> schedules)
    {
        using var workbook = new XLWorkbook();
        var cards = overview.Cards;

        AssetOverviewWorkbook.AddSheet(workbook, "Summary", ["Item", "Value", "Change vs previous period (%)"],
        [
            ["From (UTC)", overview.From, null],
            ["To (UTC)", overview.To.AddDays(-1), null],
            ["Total Reports", cards.TotalReports.Value, cards.TotalReports.Change],
            ["Scheduled Reports", cards.ScheduledReports.Value, null],
            ["Reports Generated", cards.ReportsGenerated.Value, cards.ReportsGenerated.Change],
            ["Most Viewed Report", cards.MostViewed?.Name, null],
            [$"Data Freshness (%, target {cards.DataFreshness.Target})", cards.DataFreshness.Value, null],
            ["Pending Approvals", cards.PendingApprovals, null],
            ["Delivery Success Rate (%)", overview.Delivery.SuccessRate, null]
        ]);
        AssetOverviewWorkbook.AddSheet(workbook, "Library", ["Report ID", "Report Name", "Module", "Last Updated (UTC)", "Owner", "Type", "Status", "Views"],
            library.Select(r => (object?[])[r.Code, r.Name, r.Module, r.LastUpdated, r.Owner, r.Type, r.Status, r.Views]));
        AssetOverviewWorkbook.AddSheet(workbook, "Schedules", ["Report ID", "Name", "Schedule", "Recipients", "Next Run (UTC)", "Status", "Last Run (UTC)", "Last Result"],
            schedules.Select(s => (object?[])[s.ReportCode, s.Name, s.Schedule, s.Recipients, s.NextRunAt, s.IsActive ? "Active" : "Paused", s.LastRunAt, s.LastStatus]));
        AssetOverviewWorkbook.AddSheet(workbook, "Activity", ["Day", "Generated", "Viewed", "Exported", "Scheduled"],
            overview.Activity.Select(a => (object?[])[a.Label, a.Generated, a.Viewed, a.Exported, a.Scheduled]));

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }
}
