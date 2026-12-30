using A360.Financial.Domain.Entities;
using A360.Financial.Repository.Sources;
using A360.Financial.Api.Ledger;
using static A360.Financial.Api.Registers.RegisterCatalog;
using static A360.Financial.Tests.Make;

namespace A360.Financial.Tests;

/// <summary>Step 2: maintenance, labour, spare parts, energy, downtime and disposal.</summary>
public sealed class Step2CostsTests
{
    private static readonly FinancialSettings Rates = new()
    {
        EnergyRates = new() { ["Electricity"] = 8, ["Diesel"] = 90 }, EmissionFactors = new() { ["Electricity"] = 0.7m, ["Diesel"] = 2.7m }, DowntimeCostPerHour = new() { ["Critical"] = 1000 }
    };

    [Fact]
    public void A_work_order_costs_its_parts_labour_and_extras()
    {
        var ledger = Ledger([Asset("A1", 10_000)], [Order("WO-1", "A1", Day(2026, 3, 1), parts: 200, hours: 4, rate: 50, extra: 30, type: "Breakdown"), Order("WO-0", "A1", Day(2025, 3, 1), extra: 999)]);
        var row = ledger.Row(MaintenanceCost, "WO-1");
        Assert.Equal((430m, "Corrective", "Completed", "HVAC"), (row.Number("cost"), row.Text("maintenanceType"), row.Text("status"), row.Text("category")));
        var summary = ledger.Summary(MaintenanceCost);
        Assert.Equal(430m, summary.Amount("totalCost")); // 2025 is outside the period
        Assert.Equal(430m, summary.Amount("corrective"));
        Assert.Equal(4.3m, summary.Amount("percentOfAssetValue"));
        Assert.Equal(12, summary.GetProperty("monthly").GetArrayLength());
    }

    [Fact]
    public void Changing_labour_changes_the_work_order_and_counts_once_in_opex()
    {
        var ledger = Ledger([Asset("A1", 10_000)], [Order("WO-1", "A1", Day(2026, 3, 1), parts: 200, hours: 4, rate: 50, extra: 30)],
            entries: [Entry(LaborCost, "WO-1", "A1", FinancialEntryKinds.Adjustment, ("hours", 10))]);
        Assert.Equal(500m, ledger.Row(LaborCost, "WO-1").Number("laborCost"));
        Assert.Equal(730m, ledger.Row(MaintenanceCost, "WO-1").Number("cost"));
        var totals = LedgerSummaries.Totals(ledger);
        Assert.Equal((30m, 200m, 500m, 730m), (totals.Maintenance, totals.Parts, totals.Labor, totals.Opex));
    }

    [Fact]
    public void Adjusted_removed_and_manual_rows()
    {
        var adjusted = Entry(MaintenanceCost, "WO-1", "A1", FinancialEntryKinds.Adjustment, ("cost", 99));
        adjusted.SourceValues["cost"] = BsonValues.ToBson(10m); // the source says 30 by now
        var removed = Entry(MaintenanceCost, "WO-2", "A1", FinancialEntryKinds.Adjustment);
        removed.Removed = true;
        var ledger = Ledger([Asset("A1", 10_000)], [Order("WO-1", "A1", Day(2026, 3, 1), extra: 30), Order("WO-2", "A1", Day(2026, 3, 2), extra: 40)], entries:
        [
            adjusted, removed, Entry(MaintenanceCost, "WO-GONE", "A1", FinancialEntryKinds.Adjustment, ("cost", 5)),
            Entry(MaintenanceCost, "MC-1", "A1", values: [("assetName", "x"), ("cost", 7), ("date", Day(2026, 4, 1))])
        ]);
        Assert.Equal(["MC-1", "WO-1"], ledger.Rows(MaintenanceCost).Select(r => r.Key).Order());
        var row = ledger.Row(MaintenanceCost, "WO-1");
        Assert.Equal((99m, 30m, true, RowOrigins.Adjusted), (row.Number("cost"), row.SourceValues!["cost"], row.SourceChanged, row.Origin));
    }

    [Fact]
    public void Spare_parts_join_consumption_and_stock()
    {
        var ledger = Ledger([Asset("A1", 1000)], [Order("WO-1", "A1", Day(2026, 3, 1), parts: 200)],
            uses: [new SourceStockUse("u1", "TX-1", "AR-A1", "IT-1", "Filter", 3, 330, Day(2026, 4, 1)), new SourceStockUse("u2", "TX-2", "AR-A1", "IT-1", "Filter", -1, -110, Day(2026, 4, 2))],
            stock: [new SourceStockItem("P-1", "IT-1", "Filter", "Filters", 105, "INR", 4, 5, "Acme", 7, [])]);
        var part = Assert.Single(ledger.Rows(SparePartsCosts)); // item code and part number are the same part
        Assert.Equal((4m, 420m, 105m, "Low Stock", 420m), (part.Number("qtyConsumed"), part.Number("totalCost"), part.Number("unitCost"), part.Text("status"), part.Number("stockValue")));
        var summary = ledger.Summary(SparePartsCosts);
        Assert.Equal((420m, 420m, 200m, 1m), (summary.Amount("consumed"), summary.Amount("inStock"), summary.Amount("averagePerWorkOrder"), summary.Amount("atOrBelowReorderLevel")));
    }

    [Fact]
    public void Labour_splits_internal_and_external()
    {
        var order = Order("WO-1", "A1", Day(2026, 3, 1), hours: 2, rate: 100) with { Labour = [new("Sam", null, 2, 100), new("Kim", "Contractor", 1, 300)] };
        var ledger = Ledger([Asset("A1", 1000)], [order]);
        Assert.Equal("External", ledger.Row(LaborCost, "WO-1/2").Text("laborType"));
        var summary = ledger.Summary(LaborCost);
        Assert.Equal((500m, 200m, 300m, 3m, 100m), (summary.Amount("totalCost"), summary.Amount("internal"), summary.Amount("external"), summary.Amount("hours"), summary.Amount("percentOfOpex")));
    }

    [Fact]
    public void Energy_is_metered_consumption_at_the_set_rate()
    {
        SourceMeterReading Read(string id, string unit, decimal value, DateTime at) => new(id, "AR-A1", unit, unit, value, at);
        SourceMeterReading[] meters =
        [
            Read("0", "kWh", 100, Day(2025, 1, 5)), Read("1", "kWh", 200, Day(2025, 2, 5)), Read("2", "kWh", 1000, Day(2026, 1, 1).AddTicks(-1)), Read("3", "kWh", 1150, Day(2026, 2, 5)),
            Read("4", "kWh", 10, Day(2026, 3, 5)), // replaced meter
            Read("5", "kWh", 60, Day(2026, 4, 5)), Read("6", "L", 5, Day(2026, 1, 5)), Read("7", "L", 15, Day(2026, 2, 5))
        ];
        var ledger = Ledger([Asset("A1", 1000)], meters: meters, settings: Rates);
        var electric = ledger.Row(EnergyCost, "A1");
        Assert.Equal((200m, 8m, 1600m, -77.8m), (electric.Number("consumption"), electric.Number("unitCost"), electric.Number("energyCost"), electric.Number("vsLastYear")));
        Assert.Equal(900m, ledger.Row(EnergyCost, "A1/Diesel").Number("energyCost"));
        var summary = ledger.Summary(EnergyCost);
        Assert.Equal((2500m, 200m, 10m, 0.17m), (summary.Amount("totalCost"), summary.Amount("consumption"), summary.Amount("fuelLitres"), summary.Amount("emissionsTonnes")));

        var unrated = Ledger([Asset("A1", 1000)], meters: meters).Summary(EnergyCost);
        Assert.Null(unrated.Amount("totalCost"));
        Assert.Null(unrated.Amount("emissionsTonnes"));
        Assert.Equal(200m, unrated.Amount("consumption"));
    }

    [Fact]
    public void Downtime_costs_hours_at_the_rate_of_the_criticality()
    {
        var ledger = Ledger([Asset("A1", 1000, criticality: "Critical"), Asset("A2", 1000)], settings: Rates, downtime:
        [
            new SourceDowntime("aaaaaaaa1111", "AR-A1", "x", "Power Issue", Day(2026, 6, 1, 8), Day(2026, 6, 1, 10)),
            new SourceDowntime("aaaaaaaa2222", "AR-A2", "x", null, Now.AddHours(-3), null)
        ]);
        Assert.Equal((2m, 2000m, "Closed"), (ledger.Row(DowntimeCost, "DT-AAAA1111").Number("downtime"), ledger.Row(DowntimeCost, "DT-AAAA1111").Number("downtimeCost"), ledger.Row(DowntimeCost, "DT-AAAA1111").Text("status")));
        var open = ledger.Row(DowntimeCost, "DT-AAAA2222");
        Assert.Equal((3m, null, "Open"), (open.Number("downtime"), open.Number("downtimeCost"), open.Text("status")));
        var summary = ledger.Summary(DowntimeCost);
        Assert.Equal((2000m, 5m, 1000m, 1m), (summary.Amount("totalCost"), summary.Amount("hours"), summary.Amount("averageCostPerHour"), summary.Amount("eventsWithoutCost")));
        Assert.Equal(99.9m, summary.Amount("availabilityPercent")); // 5 of 8,688 hours
    }

    [Fact]
    public void Disposal_shares_the_proceeds_by_estimated_value()
    {
        var done = new SourceDisposal("d1", "DR-1", true, "Auction", Day(2026, 5, 1), "INR", 1000, 800, 40, [new("AR-A1", null, 300), new("AR-A2", null, 100)]);
        var planned = new SourceDisposal("d2", "DR-2", false, "Donation", Day(2026, 9, 1), "INR", null, 70, null, [new("AR-A3", null, 50)]);
        var ledger = Ledger([Asset("A1", 1000), Asset("A2", 1000), Asset("A3", 1000)], disposals: [done, planned]);
        var row = ledger.Row(DisposalValue, "A1");
        Assert.Equal(("Sale", 750m, 600m, 150m, 30m), (row.Text("disposalType"), row.Number("disposalValue"), row.Number("bookValue"), row.Number("gainLoss"), row.Number("disposalCost")));
        Assert.Equal(("Scrap", "In Progress"), (ledger.Row(DisposalValue, "A3").Text("disposalType"), ledger.Row(DisposalValue, "A3").Text("status")));
        var summary = ledger.Summary(DisposalValue);
        Assert.Equal((1000m, 200m, 0m, 2m), (summary.Amount("totalValue"), summary.Amount("gain"), summary.Amount("loss"), summary.Amount("assetsDisposed")));
    }

    [Fact]
    public void Records_of_an_asset_outside_the_scope_never_show()
    {
        var order = Order("WO-1", "A2", Day(2026, 3, 1), extra: 30) with { Site = "Dubai" }; // names a site the caller has, for an asset they don't
        var ledger = Ledger([Asset("A1", 100), Asset("A2", 100, site: "Sharjah")], [order, order with { Number = "WO-2", AssetId = null }], scope: new LedgerScope("c1", AllowedSites: ["Dubai"]));
        Assert.Equal("WO-2", Assert.Single(ledger.Rows(MaintenanceCost)).Key);
    }
}
