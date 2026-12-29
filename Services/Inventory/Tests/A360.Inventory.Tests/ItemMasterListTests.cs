using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Endpoints;
using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Tests;

/// <summary>Item Master tabs: Categories, Units of Measure, Attributes, Item Groups, and how the Items tab uses them.</summary>
[Collection(MongoCollection.Name)]
public sealed class ItemMasterListTests(MongoFixture mongo)
{
    private static readonly Api.Ledger.InventoryActor Actor = InventoryHarness.Actor;

    private static int? StatusOf(IResult result) => result is IStatusCodeHttpResult status ? status.StatusCode : null;

    private static T ValueOf<T>(IResult result) =>
        (T)(result.GetType().GetProperty("Value", BindingFlags.Public | BindingFlags.Instance)?.GetValue(result)
            ?? throw new InvalidOperationException($"{result.GetType().Name} has no value: {StatusOf(result)}"));

    private static string[] ErrorKeys(IResult result) =>
        [.. ((HttpValidationProblemDetails)Assert.IsType<ProblemHttpResult>(result).ProblemDetails).Errors.Keys.Order()];

    private static SaveItemMasterRequest Item(string code, string category = "Mechanical", string uom = "Nos", string? group = null,
        List<ItemAttributeDto>? attributes = null) =>
        new(code, $"{code} name", category, group, uom, 0, 5, null, null, 100, null, null, null, attributes, null);

    private static Task<IResult> CreateItemAsync(InventoryHarness h, SaveItemMasterRequest form) =>
        ItemMasterEndpoints.CreateAsync(form, h.Catalog, h.Insights, Actor, h.Log, default);

    private static Task<IResult> CreateCategoryAsync(InventoryHarness h, SaveItemCategoryRequest request) =>
        ItemMasterListEndpoints.CreateAsync(ItemMasterListKind.Category, request, h.Lists.Categories, h.Lists, Actor, h.Log, ItemCategoryResponse.From, default);

    private static Task<IResult> UpdateCategoryAsync(InventoryHarness h, string id, SaveItemCategoryRequest request) =>
        ItemMasterListEndpoints.UpdateAsync(ItemMasterListKind.Category, id, request, h.Lists.Categories, h.Lists, Actor, h.Log, ItemCategoryResponse.From, default);

    private static async Task<PagedResult<ItemCategoryResponse>> CategoriesAsync(InventoryHarness h, string? search = null, string? status = null) =>
        ValueOf<PagedResult<ItemCategoryResponse>>(await ItemMasterListEndpoints.ListAsync(ItemMasterListKind.Category, search, status, null, null, h.Lists.Categories,
            h.Lists, Actor, ItemCategoryResponse.From, default));

    [Fact]
    public async Task Categories_and_units_start_with_the_usual_entries_and_count_their_items()
    {
        var h = await InventoryHarness.CreateAsync(mongo);

        var categories = await CategoriesAsync(h);
        Assert.Equal("Mechanical", categories.Items[0].Name);
        Assert.Contains(categories.Items, c => c is { Name: "Safety (PPE)", Code: "CAT-PPE", Icon: "hard-hat" });

        var units = ValueOf<PagedResult<UnitOfMeasureResponse>>(await ItemMasterListEndpoints.ListAsync(ItemMasterListKind.Uom, null, null, null, null, h.Lists.Units,
            h.Lists, Actor, UnitOfMeasureResponse.From, default));
        Assert.Contains(units.Items, u => u is { Code: "Nos", Name: "Numbers", DecimalPlaces: 0 });
        Assert.Contains(units.Items, u => u is { Code: "Ltr", UomType: "Volume" });

        await CreateItemAsync(h, Item("SP-1"));
        await CreateItemAsync(h, Item("SP-2", category: "mechanical", uom: "nos"));   // matched to the list's own spelling
        Assert.Equal(2, (await CategoriesAsync(h, search: "mech")).Items.Single().ItemCount);
        Assert.Equal("Mechanical", (await h.Items.FindOneAsync(MongoDB.Driver.Builders<InventoryItem>.Filter.Eq(x => x.ItemCode, "SP-2")))!.Category);

        var tabs = ValueOf<ItemMasterTabCounts>(await ItemMasterListEndpoints.TabCountsAsync(h.Items, h.Lists, Actor, default));
        Assert.Equal((2, ItemMasterDefaults.Categories.Length, ItemMasterDefaults.Units.Length, 0L, 0L),
            (tabs.Items, tabs.Categories, tabs.UnitsOfMeasure, tabs.Attributes, tabs.ItemGroups));
    }

    [Fact]
    public async Task A_category_is_unique_renames_carry_to_items_and_one_in_use_cannot_be_deleted()
    {
        var h = await InventoryHarness.CreateAsync(mongo);

        var created = await CreateCategoryAsync(h, new SaveItemCategoryRequest(null, "Instrumentation", "Gauges and sensors", "#0ea5e9", null, null, null));
        Assert.Equal(201, StatusOf(created));
        var category = ValueOf<ItemCategoryResponse>(created);
        Assert.Equal("INSTRUMENTATION", category.Code);
        Assert.Equal("#0EA5E9", category.Color);
        Assert.Equal(409, StatusOf(await CreateCategoryAsync(h, new SaveItemCategoryRequest(null, "instrumentation", null, null, null, null, null))));
        Assert.Equal(["Color"], ErrorKeys(await CreateCategoryAsync(h, new SaveItemCategoryRequest(null, "Bad", null, "blue", null, null, null))));

        await CreateItemAsync(h, Item("IN-1", category: "Instrumentation"));
        var renamed = await UpdateCategoryAsync(h, category.Id, new SaveItemCategoryRequest("INST", "Instruments", null, null, null, null, null));
        Assert.Equal(1, ValueOf<ItemCategoryResponse>(renamed).ItemCount);
        Assert.Equal("Instruments", (await h.Items.FindOneAsync(MongoDB.Driver.Builders<InventoryItem>.Filter.Eq(x => x.ItemCode, "IN-1")))!.Category);

        Assert.Equal(409, StatusOf(await ItemMasterListEndpoints.DeleteAsync(ItemMasterListKind.Category, category.Id, h.Lists.Categories, h.Lists, Actor, h.Log, default)));

        // Inactive: no new items in it, but its items keep it.
        await UpdateCategoryAsync(h, category.Id, new SaveItemCategoryRequest("INST", "Instruments", null, null, null, null, "Inactive"));
        Assert.Equal(["Category"], ErrorKeys(await CreateItemAsync(h, Item("IN-2", category: "Instruments"))));
        Assert.Equal(["Category"], ErrorKeys(await CreateItemAsync(h, Item("XX-1", category: "Unknown"))));
    }

    [Fact]
    public async Task A_unit_in_use_keeps_its_code()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var drum = ValueOf<UnitOfMeasureResponse>(await ItemMasterListEndpoints.CreateAsync(ItemMasterListKind.Uom,
            new SaveUnitOfMeasureRequest("Drum", "Drum (200 L)", "Pack", 0, null, null, null), h.Lists.Units, h.Lists, Actor, h.Log, UnitOfMeasureResponse.From, default));
        Assert.Equal(["Code"], ErrorKeys(await ItemMasterListEndpoints.CreateAsync(ItemMasterListKind.Uom,
            new SaveUnitOfMeasureRequest(null, "No code", null, null, null, null, null), h.Lists.Units, h.Lists, Actor, h.Log, UnitOfMeasureResponse.From, default)));

        await CreateItemAsync(h, Item("OIL-1", category: "Consumables", uom: "drum"));

        var recode = await ItemMasterListEndpoints.UpdateAsync(ItemMasterListKind.Uom, drum.Id, new SaveUnitOfMeasureRequest("DRM", "Drum", "Pack", 0, null, null, null),
            h.Lists.Units, h.Lists, Actor, h.Log, UnitOfMeasureResponse.From, default);
        Assert.Equal(409, StatusOf(recode));

        var rename = await ItemMasterListEndpoints.UpdateAsync(ItemMasterListKind.Uom, drum.Id, new SaveUnitOfMeasureRequest("Drum", "Drum (210 L)", "Pack", 0, null, null, null),
            h.Lists.Units, h.Lists, Actor, h.Log, UnitOfMeasureResponse.From, default);
        Assert.Equal("Drum (210 L)", ValueOf<UnitOfMeasureResponse>(rename).Name);
    }

    [Fact]
    public async Task Attribute_values_on_items_follow_their_definition()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        Task<IResult> Define(SaveItemAttributeRequest r) =>
            ItemMasterListEndpoints.CreateAsync(ItemMasterListKind.Attribute, r, h.Lists.Attributes, h.Lists, Actor, h.Log, ItemAttributeResponse.From, default);

        Assert.Equal(201, StatusOf(await Define(new SaveItemAttributeRequest(null, "Bore", "Number", "mm", null, ["Mechanical"], true, null, null, null))));
        Assert.Equal(201, StatusOf(await Define(new SaveItemAttributeRequest(null, "Seal Type", "dropdown", null, ["2RS", "ZZ", "Open"], null, false, null, null, null))));
        Assert.Equal(["Options"], ErrorKeys(await Define(new SaveItemAttributeRequest(null, "Empty", "Dropdown", null, [], null, false, null, null, null))));
        Assert.Equal(["DataType"], ErrorKeys(await Define(new SaveItemAttributeRequest(null, "Odd", "Colour", null, null, null, false, null, null, null))));

        // Bore is required for Mechanical items only.
        Assert.Equal(["Attributes"], ErrorKeys(await CreateItemAsync(h, Item("SP-1"))));
        Assert.Equal(201, StatusOf(await CreateItemAsync(h, Item("CS-1", category: "Consumables"))));

        Assert.Equal(["Attributes"], ErrorKeys(await CreateItemAsync(h, Item("SP-2", attributes: [new("Bore", "twenty")]))));
        Assert.Equal(["Attributes"], ErrorKeys(await CreateItemAsync(h, Item("SP-3", attributes: [new("Bore", "25"), new("Seal Type", "rubber")]))));

        var ok = ValueOf<ItemMasterResponse>(await CreateItemAsync(h, Item("SP-4", attributes: [new("bore", "25 mm"), new("seal type", "2rs"), new("Colour", "Black")])));
        Assert.Equal([("Bore", "25"), ("Seal Type", "2RS"), ("Colour", "Black")], ok.Attributes.Select(a => (a.Name!, a.Value!)));

        var attributes = ValueOf<PagedResult<ItemAttributeResponse>>(await ItemMasterListEndpoints.ListAsync(ItemMasterListKind.Attribute, null, null, null, null,
            h.Lists.Attributes, h.Lists, Actor, ItemAttributeResponse.From, default));
        Assert.Equal(1, attributes.Items.Single(a => a.Name == "Bore").ItemCount);

        var form = ValueOf<ItemMasterFormOptions>(await ItemMasterEndpoints.FormOptionsAsync(h.Warehouses, h.Lists, h.Numbers, Actor, default));
        Assert.Equal(["Bore", "Seal Type"], form.Attributes.Select(a => a.Name));
    }

    [Fact]
    public async Task Item_groups_feed_the_item_form_and_none_means_no_group()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        Task<IResult> Create(string name) => ItemMasterListEndpoints.CreateAsync(ItemMasterListKind.ItemGroup, new SaveItemGroupRequest(null, name, null, null, null),
            h.Lists.Groups, h.Lists, Actor, h.Log, ItemGroupResponse.From, default);

        var bearings = ValueOf<ItemGroupResponse>(await Create("Bearings"));
        Assert.Equal("BEARINGS", bearings.Code);
        Assert.Equal(["Name"], ErrorKeys(await Create("None")));

        var form = ValueOf<ItemMasterFormOptions>(await ItemMasterEndpoints.FormOptionsAsync(h.Warehouses, h.Lists, h.Numbers, Actor, default));
        Assert.Equal(["None", "Bearings"], form.ItemGroups);

        Assert.Null(ValueOf<ItemMasterResponse>(await CreateItemAsync(h, Item("SP-1", group: "None"))).ItemGroup);
        Assert.Equal("Bearings", ValueOf<ItemMasterResponse>(await CreateItemAsync(h, Item("SP-2", group: "bearings"))).ItemGroup);
        Assert.Equal(["ItemGroup"], ErrorKeys(await CreateItemAsync(h, Item("SP-3", group: "Belts"))));

        Assert.Equal(409, StatusOf(await ItemMasterListEndpoints.DeleteAsync(ItemMasterListKind.ItemGroup, bearings.Id, h.Lists.Groups, h.Lists, Actor, h.Log, default)));
        var spare = ValueOf<ItemGroupResponse>(await Create("Filters"));
        Assert.Equal(204, StatusOf(await ItemMasterListEndpoints.DeleteAsync(ItemMasterListKind.ItemGroup, spare.Id, h.Lists.Groups, h.Lists, Actor, h.Log, default)));
    }
}
