using System.Reflection;
using Microsoft.AspNetCore.Http;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Endpoints;
using A360.Inventory.Api.Ledger;
using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Tests;

/// <summary>Inventory › Unit Cost.</summary>
[Collection(MongoCollection.Name)]
public sealed class UnitCostTests(MongoFixture mongo)
{
    private static readonly InventoryActor Actor = InventoryHarness.Actor;

    private static int? StatusOf(IResult result) => result is IStatusCodeHttpResult status ? status.StatusCode : null;

    private static T ValueOf<T>(IResult result) =>
        (T)(result.GetType().GetProperty("Value", BindingFlags.Public | BindingFlags.Instance)?.GetValue(result)
            ?? throw new InvalidOperationException($"{result.GetType().Name} has no value: {StatusOf(result)}"));

    private static DateTime Day(int daysAgo) => DateTime.UtcNow.Date.AddDays(-daysAgo);

    /// <summary>100 received at 200 (40 days ago), 100 at 250 (20 days ago), 120 issued: 80 on hand.</summary>
    private static async Task<(InventoryHarness H, InventoryItem Item)> StockedAsync(MongoFixture mongo)
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var item = await h.ItemAsync("SP-000184");
        var wh = await h.WarehouseAsync("WH-01");
        foreach (var (qty, cost, daysAgo, grn) in new[] { (100d, 200d, 40, "GRN-1"), (100d, 250d, 20, "GRN-2") })
        {
            var posted = await h.Ledger.PostAsync(new PostStockTransactionRequest("Receipt", item.Id, null, qty, cost, wh.Id, null, null, null, null, null, null, null, null,
                null, null, grn, null, null, null, "Apex", null, null, Day(daysAgo), null), Actor, default);
            Assert.True(posted.Ok, posted.Error);
        }

        await h.PostAsync("Issue", item, wh, 120);
        return (h, item);
    }

    private static Task<IResult> UpdateAsync(InventoryHarness h, string itemId, UpdateUnitCostRequest request) =>
        UnitCostEndpoints.UpdateAsync(itemId, request, h.UnitCosts, Actor, default);

    private static async Task<UnitCostDetail> DetailAsync(InventoryHarness h, string itemId) =>
        ValueOf<UnitCostDetail>(await UnitCostEndpoints.GetAsync(itemId, h.UnitCosts, Actor, default));

    [Fact]
    public async Task Each_method_values_the_stock_on_hand()
    {
        var (h, item) = await StockedAsync(mongo);
        var detail = await DetailAsync(h, item.Id);
        Assert.Equal((80d, 225d, ValuationMethods.WeightedAverage, 18000d), (detail.Item.CurrentStock, detail.Item.UnitCost, detail.Item.CostSource,
            detail.Item.InventoryValue));
        Assert.Equal([(ValuationMethods.WeightedAverage, 225d), (ValuationMethods.Fifo, 250d), (ValuationMethods.Lifo, 200d)],
            detail.Methods.Select(m => (m.Method, m.UnitCost!.Value)));
        Assert.Equal(["Purchase (GRN)", "Purchase (GRN)"], detail.RecentHistory.Select(r => r.Source));

        // Switching to FIFO only: a Method Change at the FIFO cost.
        var fifo = ValueOf<UnitCostDetail>(await UpdateAsync(h, item.Id, new UpdateUnitCostRequest("fifo", null, DateTime.UtcNow)));
        Assert.Equal(("FIFO", 250d, 20000d), (fifo.Item.ValuationBadge, fifo.Item.UnitCost, fifo.Item.InventoryValue));
        Assert.Equal(UnitCostSources.MethodChange, fifo.RecentHistory[0].Source);
        Assert.Equal(400, StatusOf(await UpdateAsync(h, item.Id, new UpdateUnitCostRequest("FIFO", 250, DateTime.UtcNow))));
    }

    [Fact]
    public async Task Manual_costs_apply_from_their_day_and_can_be_undone()
    {
        var (h, item) = await StockedAsync(mongo);
        Assert.Equal(400, StatusOf(await UpdateAsync(h, item.Id, new UpdateUnitCostRequest(null, 240, DateTime.UtcNow))));

        var manual = ValueOf<UnitCostDetail>(await UpdateAsync(h, item.Id, new UpdateUnitCostRequest("Weighted Average", 240, DateTime.UtcNow,
            "Price revised as per latest supplier quotation.")));
        Assert.Equal((240d, UnitCostSources.Manual, 19200d, 225d), (manual.Item.UnitCost, manual.Item.CostSource, manual.Item.InventoryValue, manual.PreviousUnitCost));
        Assert.Equal(240, (await h.Items.GetByIdAsync(item.Id))!.UnitCost);
        Assert.Equal(("Current", 225d), (manual.RecentHistory[0].Status, manual.RecentHistory[0].PreviousUnitCost!.Value));

        // A cost dated before the last receipt does not win over it.
        var early = await h.UnitCosts.UpdateAsync(item.Id, new UpdateUnitCostRequest("Weighted Average", 199, Day(30)), Actor, default);
        Assert.Equal(240, ValueOf<UnitCostDetail>(early).Item.UnitCost);

        // Scheduled: shown, not applied; removable.
        var scheduled = ValueOf<UnitCostDetail>(await UpdateAsync(h, item.Id, new UpdateUnitCostRequest("Weighted Average", 260, DateTime.UtcNow.AddDays(10))));
        Assert.Equal((240d, 260d), (scheduled.Item.UnitCost, scheduled.Scheduled!.UnitCost));
        var history = ValueOf<List<UnitCostHistoryRow>>(await UnitCostEndpoints.HistoryAsync(item.Id, h.UnitCosts, Actor, default));
        Assert.Equal(["Scheduled", "Current", "Superseded", "Superseded", "Superseded"], history.Select(r => r.Status));
        Assert.Equal(409, StatusOf(await h.UnitCosts.DeleteEntryAsync(item.Id, history.Single(r => r.UnitCost == 199).Id!, Actor, default)));
        Assert.Equal(204, StatusOf(await h.UnitCosts.DeleteEntryAsync(item.Id, history[0].Id!, Actor, default)));

        // Undo the 240: back to the ledger's cost, and the Item Master cost to what it replaced.
        Assert.Equal(204, StatusOf(await h.UnitCosts.DeleteEntryAsync(item.Id, history[1].Id!, Actor, default)));
        var after = await DetailAsync(h, item.Id);
        Assert.Equal((225d, ValuationMethods.WeightedAverage), (after.Item.UnitCost, after.Item.CostSource));
        Assert.Equal(225, (await h.Items.GetByIdAsync(item.Id))!.UnitCost);
    }

    [Fact]
    public async Task List_and_valuation_share_by_method()
    {
        var (h, bearing) = await StockedAsync(mongo);
        var oil = await h.ItemAsync("CS-000321");
        var wh2 = await h.WarehouseAsync("WH-02");
        await h.PostAsync("Receipt", oil, wh2, 10, unitCost: 1850);
        await UpdateAsync(h, oil.Id, new UpdateUnitCostRequest("LIFO", null, DateTime.UtcNow));

        var rows = ValueOf<PagedResult<UnitCostRow>>(await UnitCostEndpoints.ListAsync(null, null, wh2.Id, null, null, null, h.UnitCosts, Actor, default));
        Assert.Equal(("CS-000321", "LIFO", 18500d), (rows.Items.Single().ItemCode, rows.Items.Single().ValuationBadge, rows.Items.Single().InventoryValue));

        var summary = ValueOf<UnitCostSummary>(await UnitCostEndpoints.SummaryAsync(null, null, null, h.UnitCosts, Actor, default));
        Assert.Equal(36500, summary.TotalValue);
        Assert.Equal([49.3, 0, 50.7], summary.ByMethod.Select(m => m.Percent));
    }
}
