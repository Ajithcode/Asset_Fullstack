using A360.Financial.Api.Ledger;
using A360.Financial.Api.Reports;
using A360.Financial.Domain.Entities;
using A360.Financial.Repository.Sources;
using ClosedXML.Excel;
using static A360.Financial.Api.Registers.RegisterCatalog;
using static A360.Financial.Tests.Make;

namespace A360.Financial.Tests;

/// <summary>Step 3: replacement planning, budget / CAPEX, TCO and reports.</summary>
public sealed class Step3PlanningTests
{
    [Fact]
    public void Replacement_year_and_priority()
    {
        var ledger = Ledger(
        [
            Asset("POOR", 1000, Day(2025, 1, 1), condition: "Poor"), Asset("END", 1000, Day(2018, 7, 1)), Asset("LATE", 1000, Day(2010, 1, 1), criticality: "Critical"),
            Asset("FAIR", 1000, Day(2020, 1, 1), condition: "Fair"), Asset("NEW", 1000, Day(2026, 1, 1)), Asset("GONE", 1000, Day(2010, 1, 1), status: "Disposed")
        ], settings: new FinancialSettings { ReplacementUpliftPercent = 10 });
        Assert.Equal(["END", "FAIR", "LATE", "POOR"], ledger.Rows(ReplacementPlanning).Select(r => r.Key).Order());
        (string?, string?) Of(string key) => (ledger.Row(ReplacementPlanning, key).Text("replacementYear"), ledger.Row(ReplacementPlanning, key).Text("priority"));
        Assert.Equal(("FY 2027", "High"), Of("POOR"));
        Assert.Equal(("FY 2028", "Low"), Of("END"));
        Assert.Equal(("FY 2027", "High"), Of("LATE"));
        Assert.Equal(("FY 2028", "Medium"), Of("FAIR"));
        Assert.Equal(1100m, ledger.Row(ReplacementPlanning, "END").Number("estCost"));
        Assert.Equal(4400m, ledger.Summary(ReplacementPlanning).Amount("estimatedCost"));
        Assert.Equal(ledger.Rows(ReplacementPlanning).Count(r => r.Text("replacementYear") == "FY 2027"), ledger.Summary(ReplacementPlanning, 2027).Amount("assets"));
        Assert.Equal(3, ledger.Summary(ReplacementPlanning, 2027).GetProperty("years").GetArrayLength());
    }

    [Fact]
    public void Capex_plan_drafts_replacements_and_projects_opex()
    {
        var ledger = Ledger([Asset("A1", 1000, Day(2025, 1, 1), condition: "Poor")], [Order("WO-1", "A1", Day(2026, 3, 1), parts: 200, extra: 300)],
            settings: new FinancialSettings { OpexGrowthPercent = 10 },
            entries: [Entry(Budget, "New chiller", null, values: [("category", "HVAC"), ("plannedDate", "Q2 2027"), ("budget", 4000), ("status", "Approved")])]);
        Assert.Equal(("Draft", 1000m), (ledger.Row(Budget, "Replace Asset A1 (A1)").Text("status"), ledger.Row(Budget, "Replace Asset A1 (A1)").Number("budget")));
        var plan = ledger.Summary(Budget);
        Assert.Equal((5000m, 550m, 4000m), (plan.Amount("capex"), plan.Amount("opex"), plan.Amount("committed"))); // 500 spent, +10%, parts counted once
        Assert.True(plan.GetProperty("annual")[0].GetProperty("years")[0].GetProperty("opexProjected").GetBoolean());

        var set = Ledger([Asset("A1", 1000)], entries: [Entry(OpexBudgets, "OB-1", null, values: [("category", "HVAC"), ("year", 2026), ("amount", 1200)])]).Summary(Budget, 2026);
        Assert.Equal(1200m, set.Amount("opex"));
        Assert.Equal(100m, set.GetProperty("monthly")[0].Amount("budget"));
        Assert.Null(set.GetProperty("monthly")[11].Amount("actual")); // December hasn't happened
    }

    [Fact]
    public void Tco_counts_every_amount_once()
    {
        var settings = new FinancialSettings { EnergyRates = new() { ["Electricity"] = 10 }, DowntimeCostPerHour = new() { ["Critical"] = 100 } };
        var ledger = Ledger([Asset("A1", 10_000, criticality: "Critical")], [Order("WO-1", "A1", Day(2026, 3, 1), parts: 200, hours: 4, rate: 50, extra: 30), Order("WO-2", null, Day(2026, 3, 1), extra: 11)],
            uses: [new SourceStockUse("u", "TX-1", "AR-A1", "P-9", "Belt", 1, 70, Day(2026, 3, 2))], downtime: [new SourceDowntime("d1", "AR-A1", null, null, Day(2026, 3, 1, 1), Day(2026, 3, 1, 3))],
            meters: [new("1", "AR-A1", "m", "kWh", 0, Day(2026, 2, 1)), new("2", "AR-A1", "m", "kWh", 5, Day(2026, 3, 1))], settings: settings);
        var row = Assert.Single(ledger.Rows(Tco));
        Assert.Equal((10_000m, 30m, 270m, 200m, 50m, 200m, 10_750m),
            (row.Number("capex"), row.Number("maintenance"), row.Number("parts"), row.Number("labor"), row.Number("energy"), row.Number("downtime"), row.Number("tco")));
        var summary = ledger.Summary(Tco);
        Assert.Equal(10_761m, summary.GetProperty("totals").Amount("tco"));
        Assert.Equal(11m, summary.Amount("notOnAnAsset"));
        Assert.Equal(761m, summary.GetProperty("monthly").EnumerateArray().Sum(m => m.Amount("opex")));
    }

    [Fact]
    public void Every_register_and_summary_works_without_any_data()
    {
        var ledger = Ledger([]);
        Assert.All(All, d => Assert.True(ledger.Rows(d.Slug).Count == 0 || d.Shared));
        Assert.All(All.Select(d => d.Slug).Append(Reports), slug => ledger.Summary(slug));
    }

    [Theory]
    [InlineData("Daily", 2026, 3, 1)]
    [InlineData("Weekly", 2026, 3, 7)]
    [InlineData("Monthly", 2026, 3, 31)] // back to the 31st after February
    [InlineData("Quarterly", 2026, 4, 30)]
    public void Next_run_is_counted_from_the_first(string frequency, int year, int month, int day) =>
        Assert.Equal(Day(year, month, day, 6), ReportFrequencies.Next(Day(2026, 1, 31, 6), frequency, Day(2026, 2, 28, 7)));

    [Fact]
    public void Report_files_hold_the_rows_and_no_formulas()
    {
        var asset = Asset("A1", 1234.5m, Day(2026, 1, 1)) with { Name = "=HYPERLINK(1)" };
        var table = ReportFiles.Table(Ledger([asset]), "Acquisition", AcquisitionCost, ["assetId", "assetName", "cost"], "All");
        var csv = System.Text.Encoding.UTF8.GetString(ReportFiles.Build(table, "CSV", "r").Content);
        Assert.Contains("A1,'=HYPERLINK(1),1234.5", csv);
        using var book = new XLWorkbook(new MemoryStream(ReportFiles.Build(table, "XLSX", "r").Content));
        var cell = book.Worksheet(1).CellsUsed(c => c.GetString() == "=HYPERLINK(1)").Single();
        Assert.False(cell.HasFormula);
        Assert.Equal(1234.5, cell.CellRight().GetDouble());
    }
}
