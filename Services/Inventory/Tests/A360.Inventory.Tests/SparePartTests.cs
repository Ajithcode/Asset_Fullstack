using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using MongoDB.Driver;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Endpoints;
using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Tests;

/// <summary>Inventory › Spare Parts &amp; Consumables, called the way the HTTP routes call them.</summary>
[Collection(MongoCollection.Name)]
public sealed class SparePartTests(MongoFixture mongo)
{
    private static readonly Api.Ledger.InventoryActor Actor = InventoryHarness.Actor;

    private static int? StatusOf(IResult result) => result is IStatusCodeHttpResult status ? status.StatusCode : null;

    private static T ValueOf<T>(IResult result) =>
        (T)(result.GetType().GetProperty("Value", BindingFlags.Public | BindingFlags.Instance)?.GetValue(result)
            ?? throw new InvalidOperationException($"{result.GetType().Name} has no value: {StatusOf(result)}"));

    /// <summary>The form as the screen sends it.</summary>
    private static SaveSparePartRequest Form(string? type, string? code, string name, double stock, double reorder, string category = "Mechanical",
        string? uom = null, string? partNumber = "6205-2RS", string? supplier = "Apex Industrial Supplies", double? unitCost = 185) =>
        new(type, code, partNumber, name, category, uom, stock, reorder, null, null, supplier, unitCost, "Deep groove ball bearing");

    private static Task<IResult> CreateAsync(InventoryHarness h, SaveSparePartRequest form) =>
        SparePartEndpoints.CreateAsync(form, h.Catalog, h.Numbers, h.Insights, Actor, h.Log, default);

    private static Task<IResult> UpdateAsync(InventoryHarness h, string id, SaveSparePartRequest form) =>
        SparePartEndpoints.UpdateAsync(id, form, h.Catalog, h.Insights, Actor, h.Log, default);

    private static async Task<PagedResult<SparePartResponse>> ListAsync(InventoryHarness h, string? type = null, string? search = null, string? status = null,
        string? sortBy = "itemCode") =>
        ValueOf<PagedResult<SparePartResponse>>(await SparePartEndpoints.ListAsync(type, search, null, status, null, sortBy, null, null, null, h.Items, h.Balances,
            h.Insights, Actor, default));

    [Fact]
    public async Task Codes_follow_the_type_and_the_form_suggests_both()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        await h.Lists.EnsureDefaultsAsync(Actor.ClientId, default);

        var options = ValueOf<SparePartFormOptions>(await SparePartEndpoints.FormOptionsAsync(h.Items, h.Transactions, h.Warehouses, h.Lists, h.Numbers, Actor, default));
        Assert.Equal(("SP-000001", "CS-000001"), (options.NextSparePartCode, options.NextConsumableCode));
        Assert.Equal(["Spare Part", "Consumable"], options.Types);

        var part = ValueOf<SparePartResponse>(await CreateAsync(h, Form(null, null, "Ball Bearing 6205", 324, 100)));
        var oil = ValueOf<SparePartResponse>(await CreateAsync(h, Form("Consumable", "", "Engine Oil 5L", 64, 20, category: "Consumables", uom: "Ltr", partNumber: null)));

        Assert.Equal(("SP-000001", SparePartTypes.SparePart, "Nos"), (part.ItemCode, part.Type, part.Uom));
        Assert.Equal(("CS-000001", SparePartTypes.Consumable, "Ltr"), (oil.ItemCode, oil.Type, oil.Uom));
        Assert.Equal(200, part.ReorderQty);   // 2 × reorder level
        Assert.Equal("6205-2RS", part.PartNumber);
        Assert.Equal("Apex Industrial Supplies", part.PreferredSupplier);
        Assert.Equal(324, part.CurrentStock);

        var next = ValueOf<SparePartFormOptions>(await SparePartEndpoints.FormOptionsAsync(h.Items, h.Transactions, h.Warehouses, h.Lists, h.Numbers, Actor, default));
        Assert.Equal(("SP-000002", "CS-000002"), (next.NextSparePartCode, next.NextConsumableCode));
        Assert.Contains("Apex Industrial Supplies", next.Suppliers);

        var bad = await CreateAsync(h, Form("Tool", null, "Torque wrench", 0, 1));
        Assert.Equal(["Type"], ((HttpValidationProblemDetails)Assert.IsType<ProblemHttpResult>(bad).ProblemDetails).Errors.Keys);
    }

    [Fact]
    public async Task Tabs_filters_and_search_match_the_screen()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        await CreateAsync(h, Form("Spare Part", "SP-000184", "Ball Bearing 6205", 324, 100));
        await CreateAsync(h, Form("Consumable", "CS-000321", "Engine Oil 5L", 64, 20, category: "Consumables", uom: "Ltr", partNumber: "EO-5W30"));
        await CreateAsync(h, Form("Spare Part", "SP-000187", "V-Belt A42", 5, 15));

        // An Item Master item without a type is placed by its category; a tool stays off this screen.
        await ItemMasterEndpoints.CreateAsync(new SaveItemMasterRequest("CS-000322", "Nitrile Gloves (Box)", "Safety (PPE)", null, "Box", 104, 40, null, null, 50, null, null,
            null, null, null), h.Catalog, h.Insights, Actor, h.Log, default);
        await ItemMasterEndpoints.CreateAsync(new SaveItemMasterRequest("TL-1", "Torque wrench", "Mechanical", null, "Nos", 1, 0, null, null, 5000, null, null, null, null,
            null, ItemType: "Tool"), h.Catalog, h.Insights, Actor, h.Log, default);

        Assert.Equal(["CS-000321", "CS-000322", "SP-000184", "SP-000187"], (await ListAsync(h)).Items.Select(i => i.ItemCode));
        Assert.Equal(["SP-000184", "SP-000187"], (await ListAsync(h, type: "spare-part")).Items.Select(i => i.ItemCode));
        Assert.Equal(["CS-000321", "CS-000322"], (await ListAsync(h, type: "Consumables")).Items.Select(i => i.ItemCode));
        Assert.Equal("CS-000321", Assert.Single((await ListAsync(h, search: "eo-5w")).Items).ItemCode);   // part number
        Assert.Equal("SP-000187", Assert.Single((await ListAsync(h, status: "Low Stock")).Items).ItemCode);
        Assert.Equal(400, StatusOf(await SparePartEndpoints.ListAsync("Tool", null, null, null, null, null, null, null, null, h.Items, h.Balances, h.Insights, Actor, default)));

        var summary = ValueOf<SparePartSummary>(await SparePartEndpoints.SummaryAsync(h.Items, h.Balances, Actor, default));
        Assert.Equal((4, 2, 2, 1), (summary.AllItems, summary.SpareParts, summary.Consumables, summary.LowStock));
    }

    [Fact]
    public async Task Editing_keeps_item_master_fields_and_moves_stock_through_the_ledger()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        await ItemMasterListEndpoints.CreateAsync(ItemMasterListKind.ItemGroup, new SaveItemGroupRequest(null, "Bearings", null, null, null), h.Lists.Groups, h.Lists,
            Actor, h.Log, ItemGroupResponse.From, default);
        var master = ValueOf<ItemMasterResponse>(await ItemMasterEndpoints.CreateAsync(new SaveItemMasterRequest("SP-000184", "Ball Bearing 6205", "Mechanical",
            "Bearings", "Nos", 300, 100, null, 10, 185, "SKF", "6205-2RS", null, [new ItemAttributeDto("Bore", "25 mm")], null), h.Catalog, h.Insights, Actor, h.Log, default));

        var edited = ValueOf<SparePartResponse>(await UpdateAsync(h, master.Id, Form("Spare Part", "SP-000184", "Ball Bearing 6205 (2RS)", 324, 100, partNumber: "BB-6205")));
        Assert.Equal((324d, "BB-6205"), (edited.CurrentStock, edited.PartNumber));

        var item = (await h.Items.GetByIdAsync(master.Id))!;
        Assert.Equal(("Bearings", "SKF", "6205-2RS", 10), (item.ItemGroup, item.Brand, item.Model, item.LeadTimeDays ?? 0));
        Assert.Equal("Bore", Assert.Single(item.Attributes).Name);
        Assert.Equal(2, await h.Transactions.CountAsync(Builders<StockTransaction>.Filter.Eq(x => x.ItemId, master.Id)));

        // A tool is not editable here.
        var tool = ValueOf<ItemMasterResponse>(await ItemMasterEndpoints.CreateAsync(new SaveItemMasterRequest("TL-1", "Torque wrench", "Mechanical", null, "Nos", 0, 0,
            null, null, 5000, null, null, null, null, null, ItemType: "Tool"), h.Catalog, h.Insights, Actor, h.Log, default));
        Assert.Equal(404, StatusOf(await UpdateAsync(h, tool.Id, Form("Spare Part", "TL-1", "Torque wrench", 0, 0, category: "Mechanical"))));
        Assert.Equal(404, StatusOf(await SparePartEndpoints.DeleteAsync(tool.Id, h.Catalog, Actor, h.Log, default)));
    }

    [Fact]
    public async Task Details_show_six_months_of_consumption_and_replenishment()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var belt = ValueOf<SparePartResponse>(await CreateAsync(h, Form("Spare Part", "SP-000187", "V-Belt A42", 60, 15)));
        var item = (await h.Items.GetByIdAsync(belt.Id))!;
        var main = Assert.Single(await h.Warehouses.FindAsync(Builders<Warehouse>.Filter.Empty));

        await h.PostAsync("Issue", item, main, 20);
        await h.PostAsync("Consumption", item, main, 10);
        var mistake = await h.PostAsync("Issue", item, main, 25);
        await h.Ledger.ReverseAsync(mistake.Value!.Id, "wrong item", Actor, default);

        var detail = ValueOf<SparePartDetailResponse>(await SparePartEndpoints.GetAsync(belt.Id, h.Catalog, h.Balances, h.Transactions, h.Insights, Actor, h.Log, default));
        Assert.Equal(6, detail.Consumption.Count);
        Assert.Equal(DateTime.UtcNow.ToString("yyyy-MM"), detail.Consumption[^1].Month);
        Assert.Equal(30, detail.Consumption[^1].Quantity);   // the reversed issue does not count
        Assert.Equal(5, detail.AverageMonthlyConsumption);
        Assert.Equal(180, detail.DaysOfCover);                // 30 left ÷ 5 a month
        Assert.Null(detail.Replenishment);                    // 30 is above the reorder level of 15

        await h.PostAsync("Issue", item, main, 20);
        detail = ValueOf<SparePartDetailResponse>(await SparePartEndpoints.GetAsync(belt.Id, h.Catalog, h.Balances, h.Transactions, h.Insights, Actor, h.Log, default));
        Assert.Equal(StockLevels.LowStock, detail.Replenishment!.StockLevel);
        Assert.Equal(ItemDisplayStatuses.LowStock, detail.Item.DisplayStatus);
    }

    [Fact]
    public async Task Delete_follows_the_same_rules_as_the_item_master()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var fresh = ValueOf<SparePartResponse>(await CreateAsync(h, Form("Spare Part", null, "Fuse 10A", 0, 10, category: "Electrical")));
        var stocked = ValueOf<SparePartResponse>(await CreateAsync(h, Form("Consumable", null, "Coolant 20L", 13, 10, category: "Consumables", uom: "Ltr")));

        Assert.Equal(204, StatusOf(await SparePartEndpoints.DeleteAsync(fresh.Id, h.Catalog, Actor, h.Log, default)));
        Assert.Null(await h.Items.GetByIdAsync(fresh.Id));
        Assert.Equal(409, StatusOf(await SparePartEndpoints.DeleteAsync(stocked.Id, h.Catalog, Actor, h.Log, default)));
    }
}
