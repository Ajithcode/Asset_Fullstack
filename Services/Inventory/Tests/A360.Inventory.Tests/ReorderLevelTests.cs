using System.Reflection;
using Microsoft.AspNetCore.Http;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Endpoints;
using A360.Inventory.Api.Ledger;
using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Tests;

/// <summary>Inventory › Minimum / Reorder Level.</summary>
[Collection(MongoCollection.Name)]
public sealed class ReorderLevelTests(MongoFixture mongo)
{
    private static readonly InventoryActor Actor = InventoryHarness.Actor;

    private static int? StatusOf(IResult result) => result is IStatusCodeHttpResult status ? status.StatusCode : null;

    private static T ValueOf<T>(IResult result) =>
        (T)(result.GetType().GetProperty("Value", BindingFlags.Public | BindingFlags.Instance)?.GetValue(result)
            ?? throw new InvalidOperationException($"{result.GetType().Name} has no value: {StatusOf(result)}"));

    private static Task<IResult> SetAsync(InventoryHarness h, SaveReorderLevelRequest form) => ReorderLevelEndpoints.CreateAsync(form, h.Reorder, Actor, default);

    private static async Task<List<ReorderLevelResponse>> ListAsync(InventoryHarness h, string? status = null) =>
        ValueOf<PagedResult<ReorderLevelResponse>>(await ReorderLevelEndpoints.ListAsync(null, null, status, null, null, null, 100, h.Reorder, Actor, default))
            .Items.ToList();

    [Fact]
    public async Task Levels_are_one_row_per_item_and_warehouse_with_status_and_suggestions()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var bearing = await h.ItemAsync("SP-000184");
        var oil = await h.ItemAsync("CS-000321");
        var wh1 = await h.WarehouseAsync("WH-01");
        var wh2 = await h.WarehouseAsync("WH-02");
        await h.BinAsync(wh1, "A-01-01");
        await h.BinAsync(wh2, "A-01-02");

        Assert.Equal(400, StatusOf(await SetAsync(h, new SaveReorderLevelRequest(bearing.Id, wh1.Id, "A-01-01", 162, 70, 60, 200, 200))));
        var first = await SetAsync(h, new SaveReorderLevelRequest(bearing.Id, wh1.Id, "a-01-01", 162, 33, 67, 200, 200));
        Assert.Equal(201, StatusOf(first));
        var row = ValueOf<ReorderLevelResponse>(first);
        Assert.Equal(("WH-01 / A-01-01", ReorderStatuses.Adequate, 7, ReorderMethods.ByQuantity), (row.Location, row.Status, row.LeadTimeDays, row.ReorderMethod));

        // Same item and warehouse again: the row is updated, not added.
        var again = await SetAsync(h, new SaveReorderLevelRequest(bearing.Id, wh1.Id, "A-01-01", 49, 33, 67, 200, 200));
        Assert.Equal(200, StatusOf(again));
        Assert.Equal((row.Id, ReorderStatuses.AtReorderLevel, 200d), (ValueOf<ReorderLevelResponse>(again).Id, ValueOf<ReorderLevelResponse>(again).Status,
            ValueOf<ReorderLevelResponse>(again).SuggestedQty));

        await SetAsync(h, new SaveReorderLevelRequest(bearing.Id, wh2.Id, "A-01-02", 9, 20, 40, 100, 30, 10, "Up to Maximum"));
        await SetAsync(h, new SaveReorderLevelRequest(oil.Id, wh1.Id, "A-01-01", 32, 7, 13, 40, 20));
        Assert.Equal(3, (await ListAsync(h)).Count);
        var summary = ValueOf<ReorderSummary>(await ReorderLevelEndpoints.SummaryAsync(null, h.Reorder, Actor, default));
        Assert.Equal((1, 1, 1, 2), (summary.BelowMinimum, summary.AtReorderLevel, summary.Adequate, summary.Suggestions));

        // Below Minimum first; Up to Maximum orders back to 100.
        var suggestions = ValueOf<List<ReorderSuggestionRow>>(await ReorderLevelEndpoints.SuggestionsAsync(null, null, h.Reorder, Actor, default));
        Assert.Equal([("WH-02 / A-01-02", 91d, "High"), ("WH-01 / A-01-01", 200d, "Medium")], suggestions.Select(s => (s.Location, s.ReorderQty, s.Severity)));

        // Stock in the ledger replaces the typed current stock.
        await h.PostAsync("Receipt", oil, wh1, 5, unitCost: 900);
        Assert.Equal((5d, true, ReorderStatuses.BelowMinimum), (await ListAsync(h)).Single(r => r.ItemId == oil.Id) is var o ? (o.CurrentStock, o.FromLedger, o.Status)
            : default);

        Assert.Equal(204, StatusOf(await h.Reorder.DeleteAsync(row.Id, Actor, default)));
    }

    [Fact]
    public async Task Purchase_requests_take_rows_off_suggestions_until_closed()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var bearing = await h.ItemAsync("SP-000186");
        var wh = await h.WarehouseAsync("WH-01");
        await h.BinAsync(wh, "A-01-01");
        var row = ValueOf<ReorderLevelResponse>(await SetAsync(h, new SaveReorderLevelRequest(bearing.Id, wh.Id, "A-01-01", 9, 20, 40, null, 60)));

        var created = await h.Reorder.CreateRequestAsync(new CreatePurchaseRequest(null), Actor, default);
        var pr = ValueOf<PurchaseRequestResponse>(created);
        Assert.Equal(("PR-000001", 1, 60d), (pr.RequestNumber, pr.LineCount, pr.TotalQuantity));
        Assert.Empty(ValueOf<List<ReorderSuggestionRow>>(await ReorderLevelEndpoints.SuggestionsAsync(null, null, h.Reorder, Actor, default)));
        Assert.Equal(409, StatusOf(await h.Reorder.CreateRequestAsync(new CreatePurchaseRequest([row.Id]), Actor, default)));
        Assert.Equal(409, StatusOf(await h.Reorder.DeleteAsync(row.Id, Actor, default)));

        Assert.Equal(PurchaseRequestStatuses.Ordered, ValueOf<PurchaseRequestResponse>(await h.Reorder.SetRequestStatusAsync(pr.Id,
            new PurchaseRequestStatusRequest("ordered"), Actor, default)).Status);
        Assert.Equal(409, StatusOf(await h.Reorder.DeleteRequestAsync(pr.Id, Actor, default)));
        await h.Reorder.SetRequestStatusAsync(pr.Id, new PurchaseRequestStatusRequest("Cancelled"), Actor, default);
        Assert.Single(ValueOf<List<ReorderSuggestionRow>>(await ReorderLevelEndpoints.SuggestionsAsync(null, null, h.Reorder, Actor, default)));
    }

    [Fact]
    public async Task Import_upserts_rows_from_csv_and_settings_drive_defaults()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var oil = await h.ItemAsync("CS-000321");
        var wh = await h.WarehouseAsync("WH-01");
        await h.BinAsync(wh, "B-02-02");

        Assert.Equal(400, StatusOf(await h.Reorder.SaveSettingsAsync(new ReorderSettingsRequest(RowsPerPage: 7), Actor, default)));
        await h.Reorder.SaveSettingsAsync(new ReorderSettingsRequest(DefaultLeadTimeDays: 14, DefaultReorderMethod: "max", RowsPerPage: 10), Actor, default);

        var csv = "Item Code,Warehouse,Current Stock,Minimum Level,Reorder Level,Maximum Level,Reorder Quantity\r\n" +
                  "CS-000321,WH-01 / B-02-02,32,7,13,40,20\r\n" +
                  "NOPE-1,WH-01 / B-02-02,1,1,2,3,4\r\n" +
                  "CS-000321,WH-01 / B-02-02,22,7,13,40,20\r\n";
        var result = ValueOf<ImportReorderResult>(await ReorderLevelEndpoints.ImportAsync(new ImportReorderLevelsRequest(null, csv), h.Reorder, Actor, default));
        Assert.Equal((1, 1), (result.Added, result.Updated));
        Assert.Equal(2, Assert.Single(result.Failed).Row);

        var row = Assert.Single(await ListAsync(h));
        Assert.Equal((22d, 14, ReorderMethods.UpToMaximum, "WH-01 / B-02-02"), (row.CurrentStock, row.LeadTimeDays, row.ReorderMethod, row.Location));
        Assert.Equal(10, ValueOf<PagedResult<ReorderLevelResponse>>(await ReorderLevelEndpoints.ListAsync(null, null, null, null, null, null, null, h.Reorder, Actor,
            default)).PageSize);
    }
}
