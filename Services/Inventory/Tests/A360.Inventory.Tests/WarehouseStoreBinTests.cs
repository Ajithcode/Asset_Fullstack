using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Endpoints;

namespace A360.Inventory.Tests;

/// <summary>Inventory › Warehouse / Store / Bin, called the way the HTTP routes call them.</summary>
[Collection(MongoCollection.Name)]
public sealed class WarehouseStoreBinTests(MongoFixture mongo)
{
    private static readonly Api.Ledger.InventoryActor Actor = InventoryHarness.Actor;

    private static int? StatusOf(IResult result) => result is IStatusCodeHttpResult status ? status.StatusCode : null;

    private static T ValueOf<T>(IResult result) =>
        (T)(result.GetType().GetProperty("Value", BindingFlags.Public | BindingFlags.Instance)?.GetValue(result)
            ?? throw new InvalidOperationException($"{result.GetType().Name} has no value: {StatusOf(result)}"));

    private static SaveWarehouseRequest Warehouse(string name, string? code = null) =>
        new(code, name, "Bhiwandi, India", "Central Warehouse", "Vikram Singh", "+91 98200 11223", 5000, 6000);

    private static async Task<WarehouseResponse> AddWarehouseAsync(InventoryHarness h, string name, string? code = null) =>
        ValueOf<WarehouseResponse>(await WarehouseEndpoints.CreateAsync(Warehouse(name, code), h.Warehouses, Actor, h.Log, default));

    private static async Task<StoreResponse> AddStoreAsync(InventoryHarness h, string warehouseId, string name, string type = "Spare Parts Store") =>
        ValueOf<StoreResponse>(await WarehouseEndpoints.CreateStoreAsync(new SaveStoreRequest(warehouseId, name, type, "Anil"), h.Warehouses, h.Stores, h.Places,
            Actor, h.Log, default));

    private static Task<IResult> AddBinAsync(InventoryHarness h, string warehouseId, string storeId, string code, string name, double capacity, double count = 0,
        double volume = 0) =>
        WarehouseEndpoints.CreateBinAsync(new SaveBinRequest(warehouseId, storeId, code, name, capacity, count, volume), h.Warehouses, h.Stores, h.Bins, Actor,
            h.Log, default);

    private static async Task<WarehouseFormOptions> OptionsAsync(InventoryHarness h, string? warehouseId = null, string? storeId = null) =>
        ValueOf<WarehouseFormOptions>(await WarehouseEndpoints.FormOptionsAsync(warehouseId, storeId, h.Places, Actor, default));

    [Fact]
    public async Task Codes_are_suggested_like_the_forms_show_them()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        Assert.Equal(("WH-01", "ST-01"), ((await OptionsAsync(h)).NextWarehouseCode, (await OptionsAsync(h)).NextStoreCode));

        var central = await AddWarehouseAsync(h, "Central Warehouse");
        await AddWarehouseAsync(h, "Plant 2 Store");
        await AddWarehouseAsync(h, "Transit", "TRANSIT");   // typed codes outside the series are ignored
        Assert.Equal(("WH-01", "WH-01 – Central Warehouse"), (central.Code, central.Label));
        Assert.Equal("WH-03", (await OptionsAsync(h)).NextWarehouseCode);

        var spares = await AddStoreAsync(h, central.Id, "Spare Parts Store");
        var consumables = await AddStoreAsync(h, central.Id, "Consumables Store", "Consumables Store");
        Assert.Equal(("ST-01", "ST-02"), (spares.Code, consumables.Code));

        Assert.Equal("BIN-A11", (await OptionsAsync(h, storeId: spares.Id)).NextBinCode);
        Assert.Equal("BIN-A21", (await OptionsAsync(h, storeId: consumables.Id)).NextBinCode);
        foreach (var (code, name) in new[] { ("BIN-A11", "Mechanical"), ("BIN-A12", "Electrical"), ("BIN-A13", "HVAC") })
        {
            Assert.Equal(201, StatusOf(await AddBinAsync(h, central.Id, spares.Id, code, name, 500)));
        }

        var options = await OptionsAsync(h, central.Id, spares.Id);
        Assert.Equal("BIN-A14", options.NextBinCode);
        Assert.Equal(["ST-01 – Spare Parts Store", "ST-02 – Consumables Store"], options.Stores.Select(s => s.Label));

        // Required fields, a duplicate bin, and a store from another warehouse are refused.
        var bad = await WarehouseEndpoints.CreateAsync(new SaveWarehouseRequest(null, "No place", null, null, null, null, null, 0), h.Warehouses, Actor, h.Log, default);
        Assert.Equal(["Location", "InCharge", "CapacityVolume", "CapacityItems"],
            ((HttpValidationProblemDetails)Assert.IsType<ProblemHttpResult>(bad).ProblemDetails).Errors.Keys);
        Assert.Equal(409, StatusOf(await AddBinAsync(h, central.Id, spares.Id, "bin-a11", "Again", 10)));
        var other = await AddWarehouseAsync(h, "Other");
        Assert.Equal(400, StatusOf(await AddBinAsync(h, other.Id, spares.Id, "BIN-X1", "Wrong", 10)));
    }

    [Fact]
    public async Task Details_hierarchy_and_capacity_use_ledger_stock()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var central = await AddWarehouseAsync(h, "Central Warehouse");
        var spares = await AddStoreAsync(h, central.Id, "Spare Parts Store");
        var consumables = await AddStoreAsync(h, central.Id, "Consumables Store");
        var mechanical = ValueOf<BinResponse>(await AddBinAsync(h, central.Id, spares.Id, "BIN-A11", "Mechanical", 100, volume: 12));
        var lubricants = ValueOf<BinResponse>(await AddBinAsync(h, central.Id, consumables.Id, "BIN-A21", "Lubricants & Chemicals", 50, count: 45, volume: 8));

        var warehouse = (await h.Warehouses.GetByIdAsync(central.Id))!;
        var bin = (await h.Bins.GetByIdAsync(mechanical.Id))!;
        var bearing = await h.ItemAsync("BRG-1", reorderLevel: 100, unitCost: 10);
        await h.PostAsync("Receipt", bearing, warehouse, 90, bin: bin, unitCost: 10);
        await h.Ledger.ReserveAsync(new CreateReservationRequest(bearing.Id, null, central.Id, null, mechanical.Id, null, null, 4, "Work Order", null, "WO-9", null,
            null, null, null, null, null), Actor, default);

        var detail = ValueOf<WarehouseDetailResponse>(await WarehouseEndpoints.GetAsync(central.Id, h.Places, Actor, default));
        Assert.Equal((2, 2), (detail.Warehouse.StoreCount, detail.Warehouse.BinCount));
        Assert.Equal((90d, 86d, 4d, 1, 900d), (detail.Warehouse.Stock.TotalQuantity, detail.Warehouse.Stock.InStock, detail.Warehouse.Stock.Reserved,
            detail.Warehouse.Stock.LowStockItems, detail.Warehouse.Stock.StockValue));
        Assert.Equal((1.5, 0.4), (detail.Warehouse.Utilization.ItemUtilizationPercent, detail.Warehouse.Utilization.VolumeUtilizationPercent));

        // A bin with ledger entries shows the ledger's quantity; one without shows its counted figure.
        var a11 = detail.Bins.Single(b => b.Code == "BIN-A11");
        var a21 = detail.Bins.Single(b => b.Code == "BIN-A21");
        Assert.Equal((90d, true, "Near Full", 10d), (a11.CurrentItemCount, a11.FromLedger, a11.Utilization.Status, a11.AvailableCapacity!.Value));
        Assert.Equal((45d, false, "Near Full"), (a21.CurrentItemCount, a21.FromLedger, a21.Utilization.Status));
        Assert.Equal(90, detail.Stores.Single(s => s.Code == "ST-01").Stock.TotalQuantity);

        var tree = ValueOf<List<HierarchyNode>>(await WarehouseEndpoints.HierarchyAsync(null, null, h.Places, Actor, default));
        Assert.Equal(["ST-01", "ST-02"], Assert.Single(tree).Children.Select(c => c.Code));
        var found = Assert.Single(ValueOf<List<HierarchyNode>>(await WarehouseEndpoints.HierarchyAsync("lubricant", null, h.Places, Actor, default)));
        Assert.Equal("BIN-A21 – Lubricants & Chemicals", Assert.Single(Assert.Single(found.Children).Children).Label);

        var capacity = ValueOf<CapacityReport>(await WarehouseEndpoints.CapacityAsync("bin", null, null, h.Places, Actor, default));
        Assert.Equal((2, 2), (capacity.Rows.Count, capacity.NearFull));
    }

    [Fact]
    public async Task Things_in_use_cannot_be_deleted_or_recoded()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var central = await AddWarehouseAsync(h, "Central Warehouse");
        var spares = await AddStoreAsync(h, central.Id, "Spare Parts Store");
        var empty = await AddStoreAsync(h, central.Id, "Spare room");
        var used = ValueOf<BinResponse>(await AddBinAsync(h, central.Id, spares.Id, "BIN-A11", "Mechanical", 100));
        var unused = ValueOf<BinResponse>(await AddBinAsync(h, central.Id, spares.Id, "BIN-A12", "Electrical", 100));
        await h.PostAsync("Receipt", await h.ItemAsync("BRG-1"), (await h.Warehouses.GetByIdAsync(central.Id))!, 5, bin: (await h.Bins.GetByIdAsync(used.Id))!);

        Assert.Equal(409, StatusOf(await WarehouseEndpoints.DeleteBinAsync(used.Id, h.Bins, h.Balances, h.Transactions, Actor, h.Log, default)));
        Assert.Equal(409, StatusOf(await WarehouseEndpoints.UpdateBinAsync(used.Id, new SaveBinRequest(central.Id, spares.Id, "BIN-Z9", "Mechanical", 100), h.Warehouses,
            h.Stores, h.Bins, h.Balances, Actor, h.Log, default)));
        // Moving a bin to another store of the same warehouse is fine.
        var moved = ValueOf<BinResponse>(await WarehouseEndpoints.UpdateBinAsync(used.Id, new SaveBinRequest(central.Id, empty.Id, "BIN-A11", "Mechanical", 120),
            h.Warehouses, h.Stores, h.Bins, h.Balances, Actor, h.Log, default));
        Assert.Equal((empty.Code, 5d), (moved.StoreCode, moved.CurrentItemCount));

        Assert.Equal(409, StatusOf(await WarehouseEndpoints.DeleteStoreAsync(empty.Id, h.Stores, h.Bins, Actor, h.Log, default)));
        Assert.Equal(204, StatusOf(await WarehouseEndpoints.DeleteBinAsync(unused.Id, h.Bins, h.Balances, h.Transactions, Actor, h.Log, default)));
        Assert.Equal(204, StatusOf(await WarehouseEndpoints.DeleteStoreAsync(spares.Id, h.Stores, h.Bins, Actor, h.Log, default)));

        Assert.Equal(409, StatusOf(await WarehouseEndpoints.DeleteAsync(central.Id, h.Warehouses, h.Stores, h.Bins, h.Balances, h.Transactions, h.Reservations, Actor,
            h.Log, default)));
        var recode = Warehouse("Central Warehouse", "WH-99");
        Assert.Equal(409, StatusOf(await WarehouseEndpoints.UpdateAsync(central.Id, recode, h.Warehouses, h.Stores, h.Bins, h.Balances, h.Places, Actor, h.Log, default)));

        // An unused warehouse goes with its stores and bins.
        var spare = await AddWarehouseAsync(h, "Overflow");
        var st = await AddStoreAsync(h, spare.Id, "Overflow store");
        await AddBinAsync(h, spare.Id, st.Id, "BIN-1", "Floor", 10);
        Assert.Equal(204, StatusOf(await WarehouseEndpoints.DeleteAsync(spare.Id, h.Warehouses, h.Stores, h.Bins, h.Balances, h.Transactions, h.Reservations, Actor,
            h.Log, default)));
        Assert.Null(await h.Stores.GetByIdAsync(st.Id));
    }
}
