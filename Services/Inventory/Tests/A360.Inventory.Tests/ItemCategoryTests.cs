using System.Reflection;
using Microsoft.AspNetCore.Http;
using MongoDB.Driver;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Endpoints;
using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Tests;

/// <summary>Inventory › Item Category, called the way the HTTP routes call them.</summary>
[Collection(MongoCollection.Name)]
public sealed class ItemCategoryTests(MongoFixture mongo)
{
    private static readonly Api.Ledger.InventoryActor Actor = InventoryHarness.Actor;

    private static int? StatusOf(IResult result) => result is IStatusCodeHttpResult status ? status.StatusCode : null;

    private static T ValueOf<T>(IResult result) =>
        (T)(result.GetType().GetProperty("Value", BindingFlags.Public | BindingFlags.Instance)?.GetValue(result)
            ?? throw new InvalidOperationException($"{result.GetType().Name} has no value: {StatusOf(result)}"));

    private static SaveItemCategoryRequest Form(string? code, string name, string? parentId = null, string? uom = null, string? gl = null, string? status = null) =>
        new(code, name, $"{name} items.", null, null, null, status, ParentCategoryId: parentId, DefaultUom: uom, GlAccount: gl);

    private static async Task<ItemCategoryDetailResponse> CreateAsync(InventoryHarness h, SaveItemCategoryRequest form) =>
        ValueOf<ItemCategoryDetailResponse>(await ItemCategoryEndpoints.CreateAsync(form, h.Lists, h.Items, h.Balances, h.Preferences, Actor, h.Log, default));

    private static Task<IResult> UpdateAsync(InventoryHarness h, string id, SaveItemCategoryRequest form) =>
        ItemCategoryEndpoints.UpdateAsync(id, form, h.Lists, h.Items, h.Balances, h.Preferences, Actor, h.Log, default);

    private static async Task<List<ItemCategoryResponse>> ListAsync(InventoryHarness h, string? search = null, string? status = null, string? parentId = null) =>
        ValueOf<PagedResult<ItemCategoryResponse>>(await ItemCategoryEndpoints.ListAsync(search, status, parentId, null, null, h.Lists, h.Items, h.Balances, Actor, default)).Items.ToList();

    [Fact]
    public async Task The_eight_screen_categories_come_first_and_codes_are_made_from_names()
    {
        var h = await InventoryHarness.CreateAsync(mongo);

        var list = await ListAsync(h);
        Assert.Equal(["CAT-MEC", "CAT-ELE", "CAT-HVAC", "CAT-PPE", "CAT-CON", "CAT-CLN", "CAT-UTL", "CAT-CHM"], list.Select(c => c.Code));
        Assert.Equal("Safety (PPE)", list[3].Name);
        Assert.Equal("CAT-PPE", Assert.Single(await ListAsync(h, search: "protective")).Code);

        // "CAT-" as the form shows it means "make one".
        Assert.Equal("CAT-HYD", (await CreateAsync(h, Form("CAT-", "Hydraulics"))).Category.Code);
        Assert.Equal("CAT-HYD-2", (await CreateAsync(h, Form(null, "Hydraulic Hoses"))).Category.Code);
        Assert.Equal("CAT-IOT", (await CreateAsync(h, Form("cat-iot", "Sensors"))).Category.Code);

        Assert.Equal(409, StatusOf(await ItemCategoryEndpoints.CreateAsync(Form(null, "mechanical"), h.Lists, h.Items, h.Balances, h.Preferences, Actor, h.Log, default)));
        Assert.Equal(409, StatusOf(await ItemCategoryEndpoints.CreateAsync(Form("CAT-MEC", "Mech 2"), h.Lists, h.Items, h.Balances, h.Preferences, Actor, h.Log, default)));
        Assert.Equal(400, StatusOf(await ItemCategoryEndpoints.CreateAsync(Form(null, "Bad unit", uom: "Parsecs"), h.Lists, h.Items, h.Balances, h.Preferences, Actor, h.Log, default)));
    }

    [Fact]
    public async Task Parents_build_a_tree_without_loops()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var mechanical = (await ListAsync(h)).Single(c => c.Code == "CAT-MEC");
        var bearings = (await CreateAsync(h, Form(null, "Bearings", parentId: mechanical.Id))).Category;
        var roller = (await CreateAsync(h, Form(null, "Roller Bearings", parentId: bearings.Id))).Category;

        Assert.Equal(("Bearings", "Mechanical › Bearings › Roller Bearings", 2), (roller.ParentCategoryName, roller.Path, roller.Level));
        Assert.Equal(["Bearings"], (await ListAsync(h, parentId: mechanical.Id)).Select(c => c.Name));
        Assert.DoesNotContain(await ListAsync(h, parentId: "none"), c => c.Name == "Bearings");

        // Mechanical cannot move under its own grandchild; the form leaves the category's own branch out of "Parent".
        Assert.Equal(400, StatusOf(await UpdateAsync(h, mechanical.Id, Form("CAT-MEC", "Mechanical", parentId: roller.Id))));
        var options = ValueOf<ItemCategoryFormOptions>(await ItemCategoryEndpoints.FormOptionsAsync(mechanical.Id, h.Lists, h.Preferences, Actor, default));
        Assert.Equal("-- None (Top Level) --", options.ParentCategories[0].Label);
        Assert.DoesNotContain(options.ParentCategories, o => o.Value == roller.Id || o.Value == mechanical.Id);

        // A category with sub-categories cannot be deleted.
        Assert.Equal(409, StatusOf(await ItemCategoryEndpoints.DeleteAsync(bearings.Id, h.Lists, Actor, h.Log, default)));
        Assert.Equal(204, StatusOf(await ItemCategoryEndpoints.DeleteAsync(roller.Id, h.Lists, Actor, h.Log, default)));
        Assert.Equal(204, StatusOf(await ItemCategoryEndpoints.DeleteAsync(bearings.Id, h.Lists, Actor, h.Log, default)));
    }

    [Fact]
    public async Task Summary_and_linked_information_count_the_categorys_items()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var electrical = (await ListAsync(h)).Single(c => c.Code == "CAT-ELE");
        await ItemMasterListEndpoints.CreateAsync(ItemMasterListKind.Attribute, new SaveItemAttributeRequest(null, "Voltage", "Number", "V", null, ["Electrical"], false,
            null, null, null), h.Lists.Attributes, h.Lists, Actor, h.Log, ItemAttributeResponse.From, default);

        async Task ItemAsync(string code, double stock, double reorder, string? group, string? status = null) =>
            await ItemMasterEndpoints.CreateAsync(new SaveItemMasterRequest(code, code, "Electrical", null, "Nos", stock, reorder, null, null, 10, null, null, null, null,
                status), h.Catalog, h.Insights, Actor, h.Log, default);
        await ItemAsync("EL-1", 50, 10, null);
        await ItemAsync("EL-2", 5, 10, null);      // low
        await ItemAsync("EL-3", 0, 10, null);      // out
        await ItemAsync("EL-4", 0, 0, null, "Inactive");

        var updated = ValueOf<ItemCategoryDetailResponse>(await UpdateAsync(h, electrical.Id, Form("CAT-ELE", "Electrical", uom: "nos", gl: "5200 – Spares & Parts")));
        Assert.Equal((4, 3, 1), (updated.Summary.TotalItems, updated.Summary.ActiveItems, updated.Summary.InactiveItems));
        Assert.Equal((1, 2), (updated.Summary.MinStockAlerts, updated.Summary.ReorderItems));
        Assert.Equal(("Nos", "5200 – Spares & Parts", 1), (updated.Links.DefaultUom, updated.Links.GlAccount, updated.Links.Attributes));
        Assert.Equal(550, updated.Summary.StockValue);

        var assigned = ValueOf<PagedResult<ItemMasterResponse>>(await ItemCategoryEndpoints.AssignedItemsAsync(electrical.Id, null, "Low Stock", null, null, h.Lists,
            h.Items, h.Balances, h.Insights, Actor, default));
        Assert.Equal("EL-2", Assert.Single(assigned.Items).ItemCode);

        // A category with items cannot be deleted.
        Assert.Equal(409, StatusOf(await ItemCategoryEndpoints.DeleteAsync(electrical.Id, h.Lists, Actor, h.Log, default)));
    }

    [Fact]
    public async Task Renaming_carries_over_to_items_and_attributes_and_the_attributes_tab_links_them()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var hvac = (await ListAsync(h)).Single(c => c.Code == "CAT-HVAC");
        var tonnage = ValueOf<ItemAttributeResponse>(await ItemMasterListEndpoints.CreateAsync(ItemMasterListKind.Attribute,
            new SaveItemAttributeRequest(null, "Tonnage", "Number", "TR", null, ["HVAC"], false, null, null, null), h.Lists.Attributes, h.Lists, Actor, h.Log,
            ItemAttributeResponse.From, default));
        var colour = ValueOf<ItemAttributeResponse>(await ItemMasterListEndpoints.CreateAsync(ItemMasterListKind.Attribute,
            new SaveItemAttributeRequest(null, "Colour", "Text", null, null, ["Mechanical"], false, null, null, null), h.Lists.Attributes, h.Lists, Actor, h.Log,
            ItemAttributeResponse.From, default));
        var item = ValueOf<ItemMasterResponse>(await ItemMasterEndpoints.CreateAsync(new SaveItemMasterRequest("AC-1", "Split AC filter", "HVAC", null, "Nos", 0, 1,
            null, null, 10, null, null, null, null, null), h.Catalog, h.Insights, Actor, h.Log, default));

        Assert.Equal(200, StatusOf(await UpdateAsync(h, hvac.Id, Form("CAT-HVAC", "Air Conditioning"))));
        Assert.Equal("Air Conditioning", (await h.Items.GetByIdAsync(item.Id))!.Category);
        Assert.Equal(["Air Conditioning"], (await h.Lists.Attributes.GetByIdAsync(tonnage.Id))!.Categories);

        var linked = ValueOf<List<CategoryAttributeResponse>>(await ItemCategoryEndpoints.SetAttributesAsync(hvac.Id,
            new SetCategoryAttributesRequest([colour.Id]), h.Lists, Actor, h.Log, default));
        Assert.Equal(["Colour"], linked.Where(a => a.Status == RecordStatuses.Active).Select(a => a.Name));
        Assert.Equal(["Mechanical", "Air Conditioning"], (await h.Lists.Attributes.GetByIdAsync(colour.Id))!.Categories);
        Assert.Equal(RecordStatuses.Inactive, (await h.Lists.Attributes.GetByIdAsync(tonnage.Id))!.Status);   // its only category was taken off
    }
}
