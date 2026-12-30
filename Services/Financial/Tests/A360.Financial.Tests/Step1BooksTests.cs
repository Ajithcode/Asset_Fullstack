using A360.Financial.Api.Ledger;
using A360.Financial.Domain.Entities;
using A360.Financial.Repository.Sources;
using static A360.Financial.Api.Registers.RegisterCatalog;
using static A360.Financial.Tests.Make;

namespace A360.Financial.Tests;

/// <summary>Step 1: depreciation methods, acquisition, installation, capitalization, accumulated depreciation and net book value.</summary>
public sealed class Step1BooksTests
{
    private const double Tolerance = 0.01;

    [Theory]
    // 10,000 with 10% left after 5 years.
    [InlineData("Straight Line", null, "1800,1800,1800,1800,1800")]
    [InlineData("Double Declining Balance (DDB)", null, "4000,2400,1440,864,296")]
    [InlineData("Sum of Years' Digits (SYD)", null, "3000,2400,1800,1200,600")]
    [InlineData("Declining Balance (DB)", 20d, "2000,1600,1280,1024,819.2")]
    [InlineData("Written Down Value (WDV)", null, "3690.43,2328.50,1469.18,927.00,584.89")]
    public void Each_method_gives_its_textbook_schedule(string method, double? rate, string expected)
    {
        var years = DepreciationCalculator.Schedule(DepreciationCalculator.Rule(method, null, 5, 10, rate, null), 10_000m, 2026);
        Assert.Equal(expected.Split(',').Select(decimal.Parse), years.Select(y => y.Depreciation));
        Assert.Equal(2026, years[0].Year);
        Assert.All(years, y => Assert.Equal(10_000m, y.Accumulated + y.Closing));
    }

    [Fact]
    public void Depreciation_never_goes_below_the_residual_value()
    {
        foreach (var method in new[] { "Straight Line", "(DDB)", "(SYD)", "(WDV)", "Declining Balance" })
        {
            var rule = DepreciationCalculator.Rule(method, null, 4, 20, method == "Declining Balance" ? 50 : null, null);
            Assert.Equal(8_000m, DepreciationCalculator.Accumulated(rule, 10_000m, Day(2000, 1, 1), Day(2026, 1, 1)));
            Assert.Equal(0m, DepreciationCalculator.Accumulated(rule, 10_000m, Day(2026, 1, 1), Day(2025, 1, 1)));
        }
    }

    [Theory]
    [InlineData("Units of Production (UOP)", 10d)]
    [InlineData("Straight Line", null)]
    [InlineData("Written Down Value (WDV)", 10d)] // neither a rate nor a residual value
    public void What_cannot_be_calculated_stays_at_cost_and_says_why(string method, double? life)
    {
        var row = Ledger([Asset("A1", 1000, Day(2020, 1, 1), life, method: method)]).Row(NetBookValue, "A1");
        Assert.Equal((0m, 1000m), (row.Number("accumDep"), row.Number("nbv")));
        Assert.StartsWith("At cost: ", row.Text("basis"));
    }

    [Fact]
    public void Proration_by_month_and_by_whole_year()
    {
        decimal At(string? proration) => DepreciationCalculator.Accumulated(DepreciationCalculator.Rule("Straight Line", null, 10, 0, null, proration), 12_000m, Day(2024, 1, 15), Day(2026, 7, 14));
        Assert.Equal(2900m, At("Yes (by months)")); // 29 whole months
        Assert.Equal(2400m, At("No"));
        Assert.InRange((double)At("Yes (by days)"), 2980, 3000);
    }

    [Fact]
    public void Books_add_up_per_asset_category_and_year()
    {
        var ledger = Ledger([Asset("A1", 10_000, Day(2021, 7, 1)), Asset("A2", 5_000, Day(2026, 7, 1), category: "Pumps"), Asset("A3", null, Day(2020, 1, 1))]);
        var row = ledger.Row(AccumulatedDepreciation, "A1");
        Assert.Equal(5000, (double)row.Number("accumDep")!, 5.0);
        Assert.Equal(row.Number("capitalizedCost") - row.Number("accumDep"), row.Number("nbv"));
        Assert.DoesNotContain(ledger.Rows(AccumulatedDepreciation), r => r.Key == "A3"); // no cost, no figure

        var summary = ledger.Summary(NetBookValue);
        Assert.Equal(15_000m, summary.Amount("cost"));
        Assert.Equal(1m, summary.Amount("assetsWithoutCost"));
        Assert.Equal(summary.Amount("netBookValue"), summary.GetProperty("categories").EnumerateArray().Sum(c => c.Amount("netBookValue")));
        var years = summary.GetProperty("years").EnumerateArray().ToList();
        Assert.Equal(summary.Amount("netBookValue"), years[^1].Amount("netBookValue"));
        Assert.Equal(10_000m, years[^2].Amount("cost")); // A2 was bought later
        Assert.InRange((double)summary.Amount("depreciationThisYear")!, 490, 500);
    }

    [Fact]
    public void Installation_and_other_cost_are_capitalized_and_depreciated()
    {
        var ledger = Ledger([Asset("A1", 10_000, Day(2025, 7, 1))], entries:
        [
            Entry(InstallationCost, "INS-1", "A1", values: [("asset", "A1"), ("cost", 1500), ("startDate", Day(2025, 7, 1)), ("endDate", Day(2025, 7, 3))]),
            Entry(Capitalization, "A1", "A1", FinancialEntryKinds.Adjustment, ("other", 500), ("status", "Capitalized"), ("capDate", Day(2026, 1, 1)))
        ]);
        Assert.Equal(3m, ledger.Row(InstallationCost, "INS-1").Number("durationDays"));
        var capital = ledger.Row(Capitalization, "A1");
        Assert.Equal((10_000m, 1500m, 500m, 12_000m), (capital.Number("acquisition"), capital.Number("installation"), capital.Number("other"), capital.Number("capitalized")));
        Assert.Equal("Capitalized", ledger.Row(AcquisitionCost, "A1").Text("status"));
        var book = ledger.Row(AccumulatedDepreciation, "A1");
        Assert.Equal(12_000m, book.Number("capitalizedCost"));
        Assert.Equal(12_000d / 10 * 181 / 365.25, (double)book.Number("accumDep")!, Tolerance); // from the capitalization date
    }

    [Theory]
    [InlineData(5000, "Capitalized", 1200)]
    [InlineData(20_000, "Pending", 1000)] // below the threshold: the books keep the purchase cost
    public void The_asset_type_decides_what_is_capitalized(int threshold, string status, int cost)
    {
        var ledger = Ledger([Asset("A1", 10_00 * 10, Day(2026, 1, 1), capitalize: true, threshold: threshold)],
            entries: [Entry(InstallationCost, "INS-1", "A1", values: [("asset", "A1"), ("cost", 2000), ("startDate", Day(2026, 1, 1))])]);
        Assert.Equal(status, ledger.Row(Capitalization, "A1").Text("status"));
        Assert.Equal(cost * 10m, ledger.Row(NetBookValue, "A1").Number("capitalizedCost"));
    }

    [Fact]
    public void An_opening_balance_goes_on_depreciating()
    {
        var ledger = Ledger([Asset("A1", 10_000, Day(2020, 7, 1))],
            entries: [Entry(AccumulatedDepreciation, "A1", "A1", FinancialEntryKinds.Adjustment, ("accumDep", 2000), ("asOf", Day(2025, 7, 1)))]);
        Assert.Equal(3000, (double)ledger.Row(NetBookValue, "A1").Number("accumDep")!, 1.0);
        Assert.Equal("Adjusted", ledger.Row(NetBookValue, "A1").Origin);
    }

    [Fact]
    public void Depreciation_stops_at_disposal_and_the_asset_leaves_the_totals()
    {
        var disposal = new SourceDisposal("d1", "DR-1", true, "Sale", Day(2025, 7, 1), "INR", 6000, null, null, [new SourceDisposalAsset("AR-A1", null, 1)]);
        var ledger = Ledger([Asset("A1", 10_000, Day(2020, 7, 1), status: "Disposed"), Asset("A2", 1000, Day(2026, 7, 1))], disposals: [disposal]);
        Assert.Equal(5000, (double)ledger.Row(NetBookValue, "A1").Number("accumDep")!, 5.0);
        Assert.Equal(1000m, ledger.Summary(NetBookValue).Amount("cost"));
        Assert.Equal(1000, (double)ledger.Row(DisposalValue, "A1").Number("gainLoss")!, 5.0); // 6000 − about 5000
    }

    [Fact]
    public void Other_currencies_are_converted_or_left_out_and_named()
    {
        SourceAsset[] assets = [Asset("A1", 100, Day(2026, 7, 1), currency: "USD"), Asset("A2", 100, Day(2026, 7, 1), currency: "AED")];
        var ledger = Ledger(assets, settings: new FinancialSettings { ExchangeRates = new() { ["USD"] = 85.5m } });
        Assert.Equal(8550m, ledger.Row(AcquisitionCost, "A1").Number("cost"));
        Assert.Null(ledger.Row(AcquisitionCost, "A2").Number("cost"));
        Assert.Equal(8550m, ledger.Summary(NetBookValue).Amount("cost"));
        Assert.Equal("AED", Assert.Single(ledger.Rates.Unconverted).Currency);
    }

    [Fact]
    public void Tags_that_are_shared_do_not_mix_assets_up()
    {
        var ledger = Ledger([Asset("A1", 100, id: "x"), Asset("A1", 200, id: "y") with { RegistrationId = "AR-other" }]);
        Assert.Equal(["AR-A1", "AR-other"], ledger.Rows(AcquisitionCost).Select(r => r.Key).Order());
        Assert.Null(ledger.FindAsset("A1"));
    }

    [Fact]
    public void Scope_limits_rows_and_totals()
    {
        var ledger = Ledger([Asset("A1", 100), Asset("A2", 200, site: "Sharjah")], scope: new LedgerScope("c1", AllowedSites: ["Dubai"]));
        Assert.Equal("A1", Assert.Single(ledger.Rows(AcquisitionCost)).Key);
        Assert.Equal(100m, ledger.Summary(NetBookValue).Amount("cost"));
        Assert.Equal(6, ledger.Rows(DepreciationMethod).Count);
        Assert.Equal(1m, ledger.Row(DepreciationMethod, "Straight Line (SL)").Number("assets"));
    }
}
