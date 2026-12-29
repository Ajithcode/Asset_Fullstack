using A360.Dashboard.Api.Contracts;
using ClosedXML.Excel;

namespace A360.Dashboard.Api.AssetOverview;

/// <summary>The Export Report button: the dashboard's figures and its assets as an Excel file.</summary>
public static class AssetOverviewWorkbook
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public static byte[] Create(AssetOverviewResponse overview, IReadOnlyList<AssetOverviewRow> rows, AssetOverviewQuery query)
    {
        using var workbook = new XLWorkbook();
        var cards = overview.Cards;

        AddSheet(workbook, "Summary", ["Item", "Value", "% of Assets", "Change vs 30 days before", "Unit"],
        [
            ["As of (UTC)", overview.AsOf, null, null, null],
            ["Site", AssetOverviewQuery.Clean(query.SiteId) is null ? "All" : overview.Sites.FirstOrDefault()?.Name ?? query.SiteId, null, null, null],
            ["Category", AssetOverviewQuery.Clean(query.Category) ?? "All", null, null, null],
            ["Asset Type", AssetOverviewQuery.Clean(query.AssetType) ?? "All", null, null, null],
            ["Asset Status", AssetOverviewQuery.Clean(query.Status) ?? "All", null, null, null],
            Kpi("Total Assets", cards.TotalAssets),
            Kpi("Active Assets", cards.ActiveAssets),
            Kpi("Assets Under Maintenance", cards.UnderMaintenance),
            Kpi("Critical Assets", cards.CriticalAssets),
            Kpi("Average Health Score", cards.AverageHealthScore),
            .. cards.LifecycleValueByCurrency.Select(v => (object?[])[$"Lifecycle Value ({v.Currency ?? "no currency"})", v.Value, null, v.Change, "%"]),
            [$"Due for Maintenance ({overview.Insights.DueDays} days)", overview.Insights.DueForMaintenance, null, null, null],
            ["Without Custodian", overview.Insights.WithoutCustodian, null, null, null],
            ["Without Documents", overview.Insights.WithoutDocuments, null, null, null]
        ]);

        AddSheet(workbook, "Categories", ["Category", "Sub-Category", "Assets", "%"],
            overview.Categories.SelectMany(c => c.SubCategories.Select(s => (object?[])[c.Name, s.Name, s.Count, s.Percent]).Prepend([c.Name, null, c.Count, c.Percent])));
        AddSheet(workbook, "Status", ["Status", "Assets", "%"], overview.Statuses.Select(s => (object?[])[s.Name, s.Count, s.Percent]));
        AddSheet(workbook, "Health", ["Health", "Assets", "%"], overview.Health.Select(s => (object?[])[s.Name, s.Count, s.Percent]));
        AddSheet(workbook, "Aging", ["Band", "Age", "Assets", "%"], overview.Aging.Bands.Select(b => (object?[])[b.Name, b.Label, b.Count, b.Percent]));
        AddSheet(workbook, "Sites", ["Site", "Assets", "Online", "Online %"], overview.Sites.Select(s => (object?[])[s.Name, s.Assets, s.Online, s.OnlinePercent]));
        AddSheet(workbook, "Assets",
            ["Asset Tag", "Registration ID", "Asset Name", "Category", "Sub-Category", "Asset Type", "Site", "Criticality", "Status", "Health", "Health Score", "Custodian", "Documents", "Maintenance Due"],
            rows.Select(r => (object?[])
                [r.AssetTag, r.AssetRegistrationId, r.AssetName, r.Category, r.SubCategory, r.AssetType, r.Site, r.Criticality, r.Status, r.Health, r.HealthScore, r.Custodian, r.Documents, r.MaintenanceDue]));

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static object?[] Kpi(string name, AssetOverviewKpi kpi) => [name, kpi.Value, kpi.Percent, kpi.Change, kpi.ChangeUnit];

    internal static void AddSheet(XLWorkbook workbook, string name, string[] headers, IEnumerable<object?[]> rows)
    {
        var sheet = workbook.AddWorksheet(name);
        var line = 1;
        foreach (var values in rows.Prepend(headers))
        {
            for (var column = 0; column < values.Length; column++)
            {
                sheet.Cell(line, column + 1).Value = XLCellValue.FromObject(values[column]);
            }

            line++;
        }

        sheet.Row(1).Style.Font.Bold = true;
        sheet.SheetView.FreezeRows(1);
        sheet.Columns().AdjustToContents();
    }
}
