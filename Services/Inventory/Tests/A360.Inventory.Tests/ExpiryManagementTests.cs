using System.Reflection;
using Microsoft.AspNetCore.Http;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Endpoints;
using A360.Inventory.Api.Ledger;
using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Tests;

/// <summary>Inventory › Expiry Management.</summary>
[Collection(MongoCollection.Name)]
public sealed class ExpiryManagementTests(MongoFixture mongo)
{
    private static readonly InventoryActor Actor = InventoryHarness.Actor;

    private static int? StatusOf(IResult result) => result is IStatusCodeHttpResult status ? status.StatusCode : null;

    private static T ValueOf<T>(IResult result) =>
        (T)(result.GetType().GetProperty("Value", BindingFlags.Public | BindingFlags.Instance)?.GetValue(result)
            ?? throw new InvalidOperationException($"{result.GetType().Name} has no value: {StatusOf(result)}"));

    private static DateTime InDays(int days) => DateTime.UtcNow.Date.AddDays(days);

    private static Task<IResult> RecordAsync(InventoryHarness h, SaveExpiryRequest form) =>
        ExpiryManagementEndpoints.CreateAsync(form, h.Expiries, h.ExpirySettings, h.Items, h.Batches, h.Serials, h.Balances, h.Warehouses, h.Bins, Actor, h.Log,
            default);

    private static async Task<List<ExpiryItemResponse>> ListAsync(InventoryHarness h, string? search = null, string? state = null) =>
        ValueOf<PagedResult<ExpiryItemResponse>>(await ExpiryManagementEndpoints.ListAsync(search, null, state, null, null, null, null, null, h.Expiries,
            h.ExpirySettings, h.Items, h.Batches, h.Serials, h.Balances, Actor, default)).Items.ToList();

    private static Task<IResult> ActAsync(InventoryHarness h, string id, ExpiryActionRequest request) =>
        ExpiryManagementEndpoints.ActAsync(id, request, h.Expiries, h.ExpirySettings, h.Items, h.Batches, h.Serials, h.Balances, h.Ledger, Actor, h.Log, default);

    [Fact]
    public async Task Recorded_lots_get_states_tiles_alerts_and_export()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var oil = await h.ItemAsync("CS-000321");
        var wh = await h.WarehouseAsync("WH-01");
        await h.BinAsync(wh, "A-01-01");

        // Bin given by its code.
        var soon = ValueOf<ExpiryItemResponse>(await RecordAsync(h, new SaveExpiryRequest(oil.Id, "lot-2026-013", InDays(5), 40, wh.Id, "a-01-01")));
        Assert.Equal(("LOT-2026-013", "WH-01 / A-01-01", ExpiryStates.Critical, false), (soon.BatchNo, soon.Location, soon.ExpiryState, soon.FromLedger));
        Assert.Equal(409, StatusOf(await RecordAsync(h, new SaveExpiryRequest(oil.Id, "LOT-2026-013", InDays(5), 1, wh.Id, "A-01-01"))));
        Assert.Equal(400, StatusOf(await RecordAsync(h, new SaveExpiryRequest(oil.Id, "LOT-X", InDays(5), 1, wh.Id, "Z-99"))));
        await RecordAsync(h, new SaveExpiryRequest(oil.Id, "LOT-2026-001", InDays(-3), 10, wh.Id, "A-01-01"));
        await RecordAsync(h, new SaveExpiryRequest(oil.Id, "LOT-2026-014", InDays(60), 25, wh.Id, "A-01-01"));
        await RecordAsync(h, new SaveExpiryRequest(oil.Id, "LOT-2026-015", InDays(400), 25, wh.Id, "A-01-01"));

        var summary = ValueOf<ExpirySummary>(await ExpiryManagementEndpoints.SummaryAsync(null, h.Expiries, h.ExpirySettings, h.Items, h.Batches, h.Serials, h.Balances,
            Actor, default));
        Assert.Equal((4, 1, 1, 1, 1), (summary.TotalItems, summary.Expired, summary.ExpiringSoon, summary.Upcoming, summary.Valid));
        Assert.Equal(["LOT-2026-001", "LOT-2026-013", "LOT-2026-014", "LOT-2026-015"], (await ListAsync(h)).Select(r => r.BatchNo));
        Assert.Equal("LOT-2026-001", Assert.Single(await ListAsync(h, state: "expired")).BatchNo);

        // Widen the warning window to 90 days: LOT-2026-014 becomes Expiring Soon.
        Assert.Equal(400, StatusOf(await ExpiryManagementEndpoints.SaveSettingsAsync(new ExpirySettingsRequest(CriticalDays: 50, WarningDays: 30), h.ExpirySettings,
            Actor, h.Log, default)));
        await ExpiryManagementEndpoints.SaveSettingsAsync(new ExpirySettingsRequest(WarningDays: 90, NoticeDays: 180, AlertDays: [90, 7, 0]), h.ExpirySettings, Actor,
            h.Log, default);
        Assert.Equal(ExpiryStates.ExpiringSoon, (await ListAsync(h)).Single(r => r.BatchNo == "LOT-2026-014").ExpiryState);

        var alerts = ValueOf<List<ExpiryAlert>>(await ExpiryManagementEndpoints.AlertsAsync(null, h.Expiries, h.ExpirySettings, h.Items, h.Batches, h.Serials,
            h.Balances, Actor, default));
        Assert.Equal([("LOT-2026-001", 0), ("LOT-2026-013", 7), ("LOT-2026-014", 90)], alerts.Select(a => (a.BatchNo, a.AlertDay)));

        var export = await ExpiryManagementEndpoints.ExportAsync(null, null, "Expired", null, null, null, h.Expiries, h.ExpirySettings, h.Items, h.Batches, h.Serials,
            h.Balances, Actor, default);
        var file = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.FileContentHttpResult>(export);
        var csv = System.Text.Encoding.UTF8.GetString(file.FileContents.ToArray());
        Assert.Equal(2, csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Contains("LOT-2026-001", csv);
    }

    [Fact]
    public async Task Ledger_lots_are_synced_and_disposed_through_the_ledger()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var bearing = await h.ItemAsync("SP-000184");
        bearing.BatchTracked = true;
        await h.Items.UpdateAsync(bearing.Id, bearing);
        var wh = await h.WarehouseAsync("WH-01");
        var bin = await h.BinAsync(wh, "A-01-01");

        // Recording creates the batch; stock then arrives in the ledger for it.
        var lot = ValueOf<ExpiryItemResponse>(await RecordAsync(h, new SaveExpiryRequest(bearing.Id, "LOT-2026-010", InDays(12), 30, wh.Id, bin.Id)));
        Assert.NotNull(lot.BatchId);
        await h.PostAsync("Receipt", bearing, wh, 50, unitCost: 240, bin: bin, batch: "LOT-2026-010");
        await h.PostAsync("Receipt", bearing, wh, 20, unitCost: 240, bin: bin, batch: "LOT-2026-011");
        var batch11 = await h.Batches.CreateAsync(new ItemBatch { ItemId = bearing.Id, ItemCode = bearing.ItemCode, BatchNo = "LOT-2026-011", ExpiryDate = InDays(40),
            ClientId = bearing.ClientId });

        var sync = ValueOf<ExpirySyncResult>(await ExpiryManagementEndpoints.SyncAsync(h.Expiries, h.Items, h.Batches, h.Balances, Actor, h.Log, default));
        Assert.Equal((1, 0), (sync.Added, sync.Updated));
        var rows = await ListAsync(h);
        Assert.Equal([("LOT-2026-010", 50d, true), ("LOT-2026-011", 20d, true)], rows.Select(r => (r.BatchNo, r.AvailableQty, r.FromLedger)));
        Assert.Equal(12000, rows[0].Value);

        // Dispose part through the ledger (Scrap), then the record is kept.
        Assert.Equal(409, StatusOf(await ActAsync(h, lot.Id, new ExpiryActionRequest("Dispose", 60))));
        var disposed = ValueOf<ExpiryItemResponse>(await ActAsync(h, lot.Id, new ExpiryActionRequest("Dispose", 15, Remarks: "Rusted")));
        Assert.Equal((ExpiryDispositions.Disposed, 35d), (disposed.Disposition, disposed.AvailableQty));
        Assert.Equal(35, (await h.BalanceAsync(bearing, wh, bin, "LOT-2026-010"))!.QuantityOnHand);
        Assert.Equal(409, StatusOf(await ExpiryManagementEndpoints.DeleteAsync(lot.Id, h.Expiries, Actor, h.Log, default)));

        // Extend needs a later date and a reason, and moves the batch's expiry too.
        var other = rows[1];
        Assert.Equal(400, StatusOf(await ActAsync(h, other.Id, new ExpiryActionRequest("Extend", NewExpiryDate: InDays(100)))));
        var extended = ValueOf<ExpiryItemResponse>(await ActAsync(h, other.Id, new ExpiryActionRequest("Extend", NewExpiryDate: InDays(100), Remarks: "Re-tested OK")));
        Assert.Equal((ExpiryDispositions.Extended, InDays(100)), (extended.Disposition, extended.ExpiryDate));
        Assert.Equal(InDays(100), (await h.Batches.GetByIdAsync(batch11.Id))!.ExpiryDate);

        ValueOf<ExpiryItemResponse>(await ActAsync(h, other.Id, new ExpiryActionRequest("Quarantine")));
        Assert.Equal(BatchStatuses.Quarantine, (await h.Batches.GetByIdAsync(batch11.Id))!.Status);
        Assert.Equal(204, StatusOf(await ExpiryManagementEndpoints.DeleteAsync(other.Id, h.Expiries, Actor, h.Log, default)));
    }
}
