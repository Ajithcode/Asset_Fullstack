using System.Reflection;
using Microsoft.AspNetCore.Http;
using MongoDB.Driver;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Endpoints;
using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Tests;

/// <summary>Inventory › Item Master: the list and the Add / Edit Item form, called the way the HTTP routes call them.</summary>
[Collection(MongoCollection.Name)]
public sealed class ItemMasterTests(MongoFixture mongo)
{
    private static int? StatusOf(IResult result) => result is IStatusCodeHttpResult status ? status.StatusCode : null;

    private static T ValueOf<T>(IResult result) =>
        (T)(result.GetType().GetProperty("Value", BindingFlags.Public | BindingFlags.Instance)?.GetValue(result)
            ?? throw new InvalidOperationException($"{result.GetType().Name} has no value: {StatusOf(result)}"));

    /// <summary>The form as the screen sends it.</summary>
    private static SaveItemMasterRequest Form(string? code, string name, double currentStock, double reorderLevel = 10, string category = "Mechanical",
        string uom = "Nos", double? reorderQty = null, double? unitPrice = 250, string? itemGroup = "None", string? status = null) =>
        new(code, name, category, itemGroup, uom, currentStock, reorderLevel, reorderQty, null, unitPrice, "SKF", "6205-2RS", "Deep groove ball bearing",
            [new ItemAttributeDto("Bore", "25 mm"), new ItemAttributeDto("", null)], status);

    private static Task<IResult> CreateAsync(InventoryHarness h, SaveItemMasterRequest form) =>
        ItemMasterEndpoints.CreateAsync(form, h.Catalog, h.Insights, InventoryHarness.Actor, h.Log, default);

    private static Task<IResult> UpdateAsync(InventoryHarness h, string id, SaveItemMasterRequest form) =>
        ItemMasterEndpoints.UpdateAsync(id, form, h.Catalog, h.Insights, InventoryHarness.Actor, h.Log, default);

    private static Task<IResult> DeleteAsync(InventoryHarness h, string id) =>
        ItemMasterEndpoints.DeleteAsync(id, h.Catalog, InventoryHarness.Actor, h.Log, default);

    private static async Task<PagedResult<ItemMasterResponse>> ListAsync(InventoryHarness h, string? search = null, string? category = null, string? status = null,
        int? page = null, int? pageSize = null, string? sortBy = null) =>
        ValueOf<PagedResult<ItemMasterResponse>>(await ItemMasterEndpoints.ListAsync(search, category, null, null, status, null, sortBy, null, page, pageSize,
            h.Items, h.Balances, h.Insights, InventoryHarness.Actor, default));

    [Fact]
    public async Task The_form_suggests_the_next_code_and_a_blank_code_takes_it()
    {
        var h = await InventoryHarness.CreateAsync(mongo);

        var options = ValueOf<ItemMasterFormOptions>(await ItemMasterEndpoints.FormOptionsAsync(h.Warehouses, h.Lists, h.Numbers, InventoryHarness.Actor, default));
        Assert.Equal("ITM-000001", options.NextItemCode);
        Assert.Contains("Mechanical", options.Categories);
        Assert.Contains("Nos", options.Units);
        Assert.Equal("None", options.ItemGroups[0]);
        Assert.Equal(7, options.DefaultLeadTimeDays);

        var created = await CreateAsync(h, Form(null, "Ball Bearing 6205", 0, reorderLevel: 20));
        Assert.Equal(201, StatusOf(created));
        var item = ValueOf<ItemMasterResponse>(created);
        Assert.Equal("ITM-000001", item.ItemCode);
        Assert.Equal(40, item.ReorderQty);       // blank → 2 × reorder level
        Assert.Equal(7, item.LeadTimeDays);      // blank → 7 days
        Assert.Null(item.ItemGroup);             // "None"
        Assert.Equal("INR", item.Currency);
        Assert.Single(item.Attributes);          // the empty row is dropped
        Assert.Equal("settings", item.Icon);
        Assert.Equal(ItemDisplayStatuses.OutOfStock, item.DisplayStatus);

        var next = ValueOf<ItemMasterFormOptions>(await ItemMasterEndpoints.FormOptionsAsync(h.Warehouses, h.Lists, h.Numbers, InventoryHarness.Actor, default));
        Assert.Equal("ITM-000002", next.NextItemCode);
    }

    [Fact]
    public async Task Typed_codes_are_kept_and_must_be_unique_and_required_fields_are_checked()
    {
        var h = await InventoryHarness.CreateAsync(mongo);

        Assert.Equal("SP-000184", ValueOf<ItemMasterResponse>(await CreateAsync(h, Form("sp-000184", "Ball Bearing 6205", 0))).ItemCode);
        Assert.Equal(409, StatusOf(await CreateAsync(h, Form("SP-000184", "Another", 0))));

        var missing = new SaveItemMasterRequest(null, " ", null, null, null, 0, null, null, null, null, null, null, null, null, null);
        var problem = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>(await CreateAsync(h, missing));
        var details = Assert.IsType<HttpValidationProblemDetails>(problem.ProblemDetails);
        Assert.Equal(["Category", "ItemName", "ReorderLevel", "Uom"], details.Errors.Keys.Order());
    }

    [Fact]
    public async Task Current_stock_goes_through_the_ledger_and_drives_the_status_badge()
    {
        var h = await InventoryHarness.CreateAsync(mongo);

        // No warehouse yet: a MAIN store is made for the opening stock.
        var created = ValueOf<ItemMasterResponse>(await CreateAsync(h, Form("SP-000187", "V-Belt A42", 5, reorderLevel: 10, unitPrice: 300)));
        Assert.Equal(5, created.CurrentStock);
        Assert.Equal(1500, created.StockValue);
        Assert.Equal(ItemDisplayStatuses.LowStock, created.DisplayStatus);
        var main = Assert.Single(await h.Warehouses.FindAsync(Builders<Warehouse>.Filter.Empty));
        Assert.Equal("MAIN", main.Code);

        var opening = Assert.Single(await h.Transactions.FindAsync(Builders<StockTransaction>.Filter.Empty));
        Assert.Equal(StockTransactionTypes.AdjustmentIn, opening.TransactionType);
        Assert.Equal("Opening Stock", opening.Reason);
        Assert.Equal("SP-000187", opening.ReferenceNumber);

        // Edit the stock up, then down: each change is one adjustment.
        var raised = ValueOf<ItemMasterResponse>(await UpdateAsync(h, created.Id, Form("SP-000187", "V-Belt A42", 64, reorderLevel: 10, unitPrice: 300)));
        Assert.Equal(64, raised.CurrentStock);
        Assert.Equal(ItemDisplayStatuses.Active, raised.DisplayStatus);
        var lowered = ValueOf<ItemMasterResponse>(await UpdateAsync(h, created.Id, Form("SP-000187", "V-Belt A42", 60, reorderLevel: 10, unitPrice: 300)));
        Assert.Equal(60, lowered.CurrentStock);
        Assert.Equal(3, await h.Transactions.CountAsync(Builders<StockTransaction>.Filter.Empty));

        // Same stock again: nothing posted. Code / unit are pinned by the history.
        await UpdateAsync(h, created.Id, Form("SP-000187", "V-Belt A42 (renamed)", 60, reorderLevel: 10));
        Assert.Equal(3, await h.Transactions.CountAsync(Builders<StockTransaction>.Filter.Empty));
        Assert.Equal(409, StatusOf(await UpdateAsync(h, created.Id, Form("SP-999", "V-Belt A42", 60))));
        Assert.Equal(409, StatusOf(await UpdateAsync(h, created.Id, Form("SP-000187", "V-Belt A42", 60, uom: "Box"))));

        // Reserved stock cannot be adjusted away.
        await h.Ledger.ReserveAsync(new CreateReservationRequest(created.Id, null, main.Id, null, null, null, null, 58, "Work Order", null, "WO-9", null, null, null, null,
            null, null), InventoryHarness.Actor, default);
        Assert.Equal(409, StatusOf(await UpdateAsync(h, created.Id, Form("SP-000187", "V-Belt A42", 0))));
        Assert.Equal(60, (await h.BalanceAsync((await h.Items.GetByIdAsync(created.Id))!, main))!.QuantityOnHand);
    }

    [Fact]
    public async Task The_list_searches_filters_pages_and_shows_status_like_the_screen()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        await CreateAsync(h, Form("SP-000184", "Ball Bearing 6205", 324, reorderLevel: 50));
        await CreateAsync(h, Form("CS-000321", "Engine Oil 5L", 64, category: "Consumables", uom: "Ltr", reorderLevel: 20));
        await CreateAsync(h, Form("SP-000187", "V-Belt A42", 5, reorderLevel: 10));
        await CreateAsync(h, Form("CS-000322", "Nitrile Gloves (Box)", 104, category: "Safety (PPE)", uom: "Box", reorderLevel: 20, status: "Inactive"));

        var all = await ListAsync(h, sortBy: "itemCode");
        Assert.Equal(4, all.Total);
        Assert.Equal(["CS-000321", "CS-000322", "SP-000184", "SP-000187"], all.Items.Select(i => i.ItemCode));
        Assert.Equal(324, all.Items[2].CurrentStock);
        Assert.Equal("Ltr", all.Items[0].Uom);

        Assert.Equal("SP-000187", Assert.Single((await ListAsync(h, status: "Low Stock")).Items).ItemCode);
        Assert.Equal("CS-000322", Assert.Single((await ListAsync(h, status: "inactive")).Items).ItemCode);
        Assert.Equal("CS-000321", Assert.Single((await ListAsync(h, category: "consumables")).Items).ItemCode);
        Assert.Equal("SP-000184", Assert.Single((await ListAsync(h, search: "bearing")).Items).ItemCode);

        var page2 = await ListAsync(h, page: 2, pageSize: 3, sortBy: "itemCode");
        Assert.Equal(4, page2.Total);
        Assert.Equal(2, page2.TotalPages);
        Assert.Equal("SP-000187", Assert.Single(page2.Items).ItemCode);

        var summary = ValueOf<ItemMasterSummary>(await ItemMasterEndpoints.SummaryAsync(h.Items, h.Balances, h.Insights, InventoryHarness.Actor, default));
        Assert.Equal((4, 2, 1, 0, 1), (summary.TotalItems, summary.Active, summary.LowStock, summary.OutOfStock, summary.Inactive));
    }

    [Fact]
    public async Task Delete_refuses_items_in_stock_archives_used_ones_and_removes_unused_ones()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var unused = ValueOf<ItemMasterResponse>(await CreateAsync(h, Form("FL-000144", "Fuel Filter FF-120", 0)));
        var stocked = ValueOf<ItemMasterResponse>(await CreateAsync(h, Form("CH-000077", "Coolant 20L", 13, uom: "Ltr")));

        Assert.Equal(204, StatusOf(await DeleteAsync(h, unused.Id)));
        Assert.Null(await h.Items.GetByIdAsync(unused.Id));

        Assert.Equal(409, StatusOf(await DeleteAsync(h, stocked.Id)));

        await UpdateAsync(h, stocked.Id, Form("CH-000077", "Coolant 20L", 0, uom: "Ltr"));
        Assert.Equal(204, StatusOf(await DeleteAsync(h, stocked.Id)));
        var archived = await h.Items.GetByIdAsync(stocked.Id);
        Assert.True(archived!.IsDeleted);
        Assert.Equal(0, (await ListAsync(h)).Total);
        Assert.Equal(404, StatusOf(await ItemMasterEndpoints.GetAsync(stocked.Id, h.Items, h.Balances, h.Transactions, h.Insights, InventoryHarness.Actor, h.Log, default)));

        // The ledger keeps the history, and the archived item takes no new stock.
        Assert.Equal(2, await h.Transactions.CountAsync(Builders<StockTransaction>.Filter.Eq(x => x.ItemId, stocked.Id)));
        var main = Assert.Single(await h.Warehouses.FindAsync(Builders<Warehouse>.Filter.Empty));
        Assert.Equal(404, (await h.PostAsync("Receipt", archived, main, 1, unitCost: 1)).StatusCode);
    }
}
