using System.Text.Json;
using A360.Financial.Api.Ledger;
using A360.Financial.Domain.Entities;
using A360.Financial.Repository.Sources;
using static A360.Financial.Api.Registers.RegisterCatalog;
using static A360.Financial.Tests.Make;

namespace A360.Financial.Tests;

/// <summary>Revaluation, impairment and disposal gain / loss. The asset costs 10,000 over 10 years from 1 July 2021, so half is left on 1 July 2026.</summary>
public sealed class StepValuationTests
{
    private const double Tolerance = 5; // leap days
    private static readonly SourceAsset Asset10 = Asset("A1", 10_000, Day(2021, 7, 1));

    private static FinancialEntry Revalue(DateTime date, int fairValue, string status = "Approved", int? life = null, string key = "RV-1") =>
        Entry(Revaluation, key, "A1", values: [("assetId", "A1"), ("date", date), ("fairValue", fairValue), ("status", status), .. life is null ? Array.Empty<(string, object?)>() : [("remainingLife", life)]]);

    private static FinancialEntry Impair(DateTime date, int recoverable, string key = "IM-1", int sale = 1) =>
        Entry(Impairment, key, "A1", values: [("assetId", "A1"), ("date", date), ("valueInUse", recoverable), ("fairValueLessCosts", sale), ("indicator", "Obsolescence"), ("status", "Approved")]);

    private static void Near(double expected, decimal? actual) => Assert.Equal(expected, (double)actual!, Tolerance);

    [Fact]
    public void A_revaluation_raises_the_book_value_and_spreads_it_over_the_remaining_life()
    {
        var ledger = Ledger([Asset10], entries: [Revalue(Day(2024, 7, 1), 14_000)]); // 7,000 left, 7 years to go
        var row = ledger.Row(Revaluation, "RV-1");
        Near(7000, row.Number("carryingAmount"));
        Near(7000, row.Number("surplus"));
        Assert.Equal((row.Number("surplus"), 0m), (row.Number("reserveEffect"), row.Number("profitLoss")));
        var book = ledger.Row(NetBookValue, "A1");
        Near(10_000, book.Number("nbv")); // 14,000 less two years of 2,000
        Near(7000, book.Number("accumDep"));
        Assert.Equal(book.Number("nbv"), book.Number("capitalizedCost") + book.Number("revaluation") - book.Number("impairment") - book.Number("accumDep"));
        Near(0, ledger.BookAt(ledger.FindAsset("A1")!, Day(2031, 7, 2)).NetBookValue);

        var summary = ledger.Summary(NetBookValue);
        Assert.Equal(book.Number("nbv"), summary.Amount("netBookValue"));
        Assert.Equal(summary.Amount("netBookValue"), summary.GetProperty("years").EnumerateArray().Last().Amount("netBookValue"));
        Assert.Equal(summary.Amount("netBookValue"), summary.GetProperty("categories")[0].Amount("netBookValue"));
        Near(8000, summary.GetProperty("years")[1].Amount("netBookValue") + 500); // end of 2023: untouched by it
    }

    [Theory]
    [InlineData("Draft")]
    [InlineData("In Review")]
    [InlineData("Rejected")]
    public void Only_an_approved_one_reaches_the_books(string status)
    {
        var ledger = Ledger([Asset10], entries: [Revalue(Day(2024, 7, 1), 14_000, status)]);
        Near(7000, ledger.Row(Revaluation, "RV-1").Number("surplus")); // still shown, for the decision
        Near(5000, ledger.Row(NetBookValue, "A1").Number("nbv"));
        Assert.Equal(0m, ledger.Summary(Revaluation).Amount("netChange"));
    }

    [Fact]
    public void An_impairment_takes_the_higher_recoverable_amount_and_lowers_later_depreciation()
    {
        var ledger = Ledger([Asset10], entries: [Impair(Day(2024, 7, 1), 2000, sale: 3500)]);
        var row = ledger.Row(Impairment, "IM-1");
        Assert.Equal(3500m, row.Number("recoverableAmount"));
        Near(3500, row.Number("loss"));
        Assert.Equal(-row.Number("loss"), row.Number("profitLoss"));
        Near(2500, ledger.Row(NetBookValue, "A1").Number("nbv")); // 3,500 less two years of 500

        var none = Ledger([Asset10], entries: [Impair(Day(2024, 7, 1), 9000)]);
        Assert.Equal(0m, none.Row(Impairment, "IM-1").Number("loss"));
        Near(5000, none.Row(NetBookValue, "A1").Number("nbv")); // never raises the value
        Assert.Equal(0m, none.Summary(Impairment).Amount("assetsImpaired"));
    }

    [Fact]
    public void Losses_use_the_reserve_first_and_gains_make_up_for_expensed_losses_first()
    {
        // 7,000 → 10,000 (+3,000 reserve) → 5,000 the same day (−3,000 reserve, −2,000 loss) → 8,000 (+2,000 profit, +1,000 reserve)
        var day = Day(2024, 7, 1);
        FinancialEntry[] entries = [Revalue(day, 10_000), Impair(day, 5000, "RV-2"), Revalue(day, 8000, key: "RV-3")];
        for (var i = 0; i < 3; i++) entries[i].CreatedAt = day.AddMinutes(i);
        var ledger = Ledger([Asset10], entries: entries);
        var loss = ledger.Row(Impairment, "RV-2");
        Near(-3000, loss.Number("reserveEffect"));
        Near(-2000, loss.Number("profitLoss"));
        var gain = ledger.Row(Revaluation, "RV-3");
        Near(2000, gain.Number("profitLoss"));
        Near(1000, gain.Number("reserveEffect"));
        Near(1000, ledger.Summary(NetBookValue).Amount("revaluationReserve"));
    }

    [Fact]
    public void A_new_remaining_life_restarts_depreciation_even_when_nothing_was_left()
    {
        var old = Asset("A1", 10_000, Day(2010, 7, 1));
        Near(3000, Ledger([old], entries: [Revalue(Day(2025, 7, 1), 4000, life: 4)]).Row(NetBookValue, "A1").Number("nbv"));
        Near(4000, Ledger([old], entries: [Revalue(Day(2025, 7, 1), 4000)]).Row(NetBookValue, "A1").Number("nbv"));
        Near(7500, Ledger([Asset("A1", 9000, Day(2020, 1, 1), life: null)], entries: [Revalue(Day(2025, 7, 1), 10_000, life: 4)]).Row(NetBookValue, "A1").Number("nbv"));
    }

    [Theory]
    [InlineData("Sum of Years' Digits (SYD)", null, 0d)]
    [InlineData("Double Declining Balance (DDB)", null, 10d)]
    [InlineData("Declining Balance (DB)", 20d, 10d)]
    public void Revaluing_to_the_present_value_changes_nothing(string method, double? rate, double salvage)
    {
        var asset = Asset("A1", 10_000, Day(2021, 7, 1), method: method, rate: rate, salvage: salvage);
        var date = Day(2024, 1, 1);
        var plain = Ledger([asset]);
        var carrying = plain.BookAt(plain.FindAsset("A1")!, date).NetBookValue!.Value;
        var entry = Entry(Revaluation, "RV-1", "A1", values: [("date", date), ("fairValue", carrying), ("status", "Approved")]);
        Assert.Equal(plain.Row(NetBookValue, "A1").Number("nbv"), Ledger([asset], entries: [entry]).Row(NetBookValue, "A1").Number("nbv"));
    }

    [Fact]
    public void An_opening_balance_and_a_revaluation_work_together()
    {
        var opening = Entry(AccumulatedDepreciation, "A1", "A1", FinancialEntryKinds.Adjustment, ("accumDep", 2000), ("asOf", Day(2023, 7, 1)));
        var ledger = Ledger([Asset10], entries: [opening, Revalue(Day(2024, 7, 1), 14_000)]);
        Near(7000, ledger.Row(Revaluation, "RV-1").Number("carryingAmount"));
        Near(10_000, ledger.Row(NetBookValue, "A1").Number("nbv"));
        var later = Ledger([Asset10], entries: [Revalue(Day(2023, 7, 1), 16_000), Entry(AccumulatedDepreciation, "A1", "A1", FinancialEntryKinds.Adjustment, ("accumDep", 5000), ("asOf", Day(2025, 7, 1)))]);
        Near(11_000, later.Row(NetBookValue, "A1").Number("nbv")); // 10,000 + 8,000 − 5,000 − 2,000 for the last year
    }

    [Fact]
    public void Gain_or_loss_starts_from_the_revalued_book_value()
    {
        var sold = new SourceDisposal("d1", "DR-1", true, "Sale", Day(2026, 7, 1), "INR", 9000, null, 500, [new SourceDisposalAsset("AR-A1", null, 1)]);
        var ledger = Ledger([Asset10], disposals: [sold], entries: [Revalue(Day(2024, 7, 1), 14_000)]);
        var row = ledger.Row(DisposalGainLoss, "A1");
        Near(10_000, row.Number("bookValue"));
        Near(-1000, row.Number("gainLoss"));
        Near(-1500, row.Number("netGainLoss"));
        Near(7000, row.Number("reserve"));
        Assert.Equal(("Loss", ledger.Row(DisposalValue, "A1").Number("gainLoss")), (row.Text("result"), row.Number("gainLoss")));
        Assert.Equal(row.Number("bookValue"), row.Number("originalCost") + row.Number("revaluation") - row.Number("impairment") - row.Number("accumDep"));
        var summary = ledger.Summary(DisposalGainLoss);
        Assert.Equal((-row.Number("netGainLoss"), 0m, 1m), (summary.Amount("loss"), summary.Amount("gain"), summary.Amount("assetsWithLoss")));
    }
}

/// <summary>The three screens over HTTP. AC-001 costs 100,000 over 10 years and is two years old.</summary>
public sealed class ValuationEndpointTests(FinancialHost host) : IClassFixture<FinancialHost>
{
    private readonly HttpClient _full = host.As("sara|c1|full");
    private readonly HttpClient _planner = host.As("omar|c1|view-edit");
    private static readonly string Today = $"{DateTime.UtcNow:yyyy-MM-dd}";

    [Fact]
    public async Task A_revaluation_goes_from_draft_to_the_books()
    {
        await _planner.Post("revaluation/rows", new { assetId = "AC-001", date = Today, fairValue = 120000, valuer = "CBRE", status = "Approved" }, 403);
        var draft = await _planner.Post("revaluation/rows", new { assetId = "AC-001", date = Today, fairValue = 110000, valuer = "CBRE" });
        var key = draft.GetProperty("key").GetString()!;
        Assert.StartsWith("RV-", key);
        Assert.Equal((80m, "Draft"), (Math.Round(draft.Amount("carryingAmount")!.Value / 1000), draft.GetProperty("status").GetString()));
        await _planner.Put($"revaluation/rows/{key}", new { fairValue = 120000 });
        Assert.Equal(80m, Math.Round((await _full.Json("net-book-value/rows/AC-001")).Amount("nbv")!.Value / 1000));

        var approved = await _full.Put($"revaluation/rows/{key}", new { status = "Approved" });
        Assert.Equal(("sara", 40m), (approved.GetProperty("decidedBy").GetString(), Math.Round(approved.Amount("surplus")!.Value / 1000)));
        Assert.Equal(120m, Math.Round((await _full.Json("net-book-value/rows/AC-001")).Amount("nbv")!.Value / 1000));
        Assert.Equal(approved.Amount("surplus"), (await _full.Json("revaluation")).GetProperty("summary").Amount("netChange"));

        await _planner.Put($"revaluation/rows/{key}", new { fairValue = 1 }, 403); // approved: no longer theirs to change
        await _planner.Delete($"revaluation/rows/{key}", 403);
        await _full.Delete($"revaluation/rows/{key}");
        Assert.Equal(80m, Math.Round((await _full.Json("net-book-value/rows/AC-001")).Amount("nbv")!.Value / 1000));
    }

    [Fact]
    public async Task An_impairment_lowers_the_books_and_wrong_input_is_refused()
    {
        async Task Refused(string slug, object body, string field) => Assert.True((await _full.Post($"{slug}/rows", body, 400)).GetProperty("errors").TryGetProperty(field, out _));
        await Refused("impairment", new { assetId = "AC-002", date = Today, indicator = "Obsolescence" }, "valueInUse");
        await Refused("impairment", new { assetId = "AC-002", date = "2001-01-01", indicator = "Obsolescence", valueInUse = 1 }, "date");
        await Refused("impairment", new { assetId = "AC-002", date = "2150-01-01", indicator = "Obsolescence", valueInUse = 1 }, "date");
        await Refused("impairment", new { assetId = "ZZ-9", date = Today, indicator = "Obsolescence", valueInUse = 1 }, "assetId");
        await Refused("revaluation", new { assetId = "AC-002", date = Today, valuer = "x" }, "fairValue");

        var row = await _full.Post("impairment/rows", new { assetId = "AC-002", date = Today, indicator = "Physical Damage", valueInUse = 10000, status = "Approved" });
        Assert.Equal(6m, Math.Round(row.Amount("loss")!.Value / 1000));
        Assert.InRange((await _full.Json("accumulated-depreciation/rows/AC-002")).Amount("nbv")!.Value, 9_990m, 10_000m); // depreciating since midnight
        // Moved to another asset, it leaves the first one alone.
        var moved = await _full.Put($"impairment/rows/{row.GetProperty("key").GetString()}", new { assetId = "AC-003", valueInUse = 1000 });
        Assert.Equal(("AR3", "Pump"), (moved.GetProperty("assetRegistrationId").GetString(), moved.GetProperty("assetName").GetString()));
        Assert.Equal(16m, Math.Round((await _full.Json("net-book-value/rows/AC-002")).Amount("nbv")!.Value / 1000));
        Assert.Empty((await host.As("eve|c2|full").Json("impairment")).Keys());
        Assert.Empty((await host.As("omar|c1|Sharjah").Json("impairment")).Keys());
    }

    [Fact]
    public async Task Gain_and_loss_is_changed_through_the_disposal()
    {
        Assert.Contains("AC-003", (await _full.Json("disposal-gain-loss")).Keys());
        var row = await _full.Put("disposal-gain-loss/rows/AC-003", new { disposalValue = 9000, bookValue = 4000, disposalCost = 200 });
        Assert.Equal((5000m, 4800m, "Gain"), (row.Amount("gainLoss"), row.Amount("netGainLoss"), row.GetProperty("result").GetString()));
        Assert.Equal(5000m, (await _full.Json("disposal-value/rows/AC-003")).Amount("gainLoss"));
        await _full.Delete("disposal-gain-loss/rows/AC-003", 409);
        await _full.Post("disposal-gain-loss/rows", new { assetId = "AC-002", disposalDate = Today, bookValue = 100, disposalValue = 50, status = "Completed" });
        Assert.Equal(50m, (await _full.Json("disposal-gain-loss")).GetProperty("summary").Amount("loss"));
        foreach (var slug in new[] { "revaluation", "impairment", "disposal-gain-loss" }) Assert.NotEmpty(await _full.GetByteArrayAsync($"{slug}/export?format=PDF"));
    }
}
