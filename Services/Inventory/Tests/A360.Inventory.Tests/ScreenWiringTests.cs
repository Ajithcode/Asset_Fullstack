using System.Reflection;
using Microsoft.AspNetCore.Http;
using MongoDB.Bson;
using MongoDB.Driver;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Endpoints;
using A360.Inventory.Api.Ledger;
using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Tests;

/// <summary>What the Inventory screens do that the API did not offer before they were connected to it.</summary>
[Collection(MongoCollection.Name)]
public sealed class ScreenWiringTests(MongoFixture mongo)
{
    private static readonly InventoryActor Actor = InventoryHarness.Actor;

    private static int? StatusOf(IResult result) => result is IStatusCodeHttpResult status ? status.StatusCode : null;

    private static T ValueOf<T>(IResult result) =>
        (T)(result.GetType().GetProperty("Value", BindingFlags.Public | BindingFlags.Instance)?.GetValue(result)
            ?? throw new InvalidOperationException($"{result.GetType().Name} has no value: {StatusOf(result)}"));

    private static async Task<StockDocument> OkAsync(Task<DocumentResult> action)
    {
        var result = await action;
        Assert.True(result.Problem is null, result.Message);
        return result.Document!;
    }

    [Fact]
    public async Task A_receipt_of_a_batch_tracked_item_makes_its_lot_and_withdrawn_transfers_are_drafts_again()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var wh = await h.WarehouseAsync("WH-01");
        var other = await h.WarehouseAsync("WH-02");
        var bin = await h.BinAsync(wh, "BIN-A11");
        var toBin = await h.BinAsync(other, "BIN-B11");
        var item = await h.ItemAsync("CS-000321", batchTracked: true);
        var docs = h.StockDocuments;

        var receipt = await OkAsync(docs.CreateAsync(StockDocumentKinds.Receipt, new(Type: "Purchase Receipt", ReferenceNo: "PO-1", Supplier: "Apex", WarehouseId: wh.Id,
            BinId: bin.Id, Items: [new StockDocumentLineRequest(item.Id, null, 12, UnitCost: 5)]), Actor, default));
        var posted = await OkAsync(docs.PostAsync(StockDocumentKinds.Receipt, receipt.Id, Actor, default));
        var lot = Assert.Single(posted.Lines).BatchNo;
        Assert.StartsWith("LOT-", lot);
        var batch = Assert.Single(await h.Batches.FindAsync(Builders<ItemBatch>.Filter.Eq(x => x.ItemId, item.Id)));
        Assert.Equal((lot, "Apex", "PO-1"), (batch.BatchNo, batch.Supplier, batch.PoNo));
        Assert.Equal(12, (await h.BalanceAsync(item, wh, bin, lot))!.QuantityOnHand);

        var transfer = await OkAsync(docs.CreateAsync(StockDocumentKinds.Transfer, new(Type: "Inter Warehouse", WarehouseId: wh.Id, BinId: bin.Id, ToWarehouseId: other.Id,
            ToBinId: toBin.Id, RequestedBy: "Kabir Shah", Items: [new StockDocumentLineRequest(item.Id, null, 2)]), Actor, default));
        Assert.Equal(409, (await docs.WithdrawAsync(StockDocumentKinds.Transfer, transfer.Id, Actor, default)).Status);
        Assert.Equal(StockDocumentStatuses.PendingApproval, (await OkAsync(docs.SubmitAsync(StockDocumentKinds.Transfer, transfer.Id, Actor, default))).DocumentStatus);
        Assert.Equal(StockDocumentStatuses.Draft, (await OkAsync(docs.WithdrawAsync(StockDocumentKinds.Transfer, transfer.Id, Actor, default))).DocumentStatus);
        Assert.Equal(12, (await h.BalanceAsync(item, wh, bin, lot))!.QuantityOnHand);

        // details=true: whole documents, as the screens show them.
        var full = ValueOf<PagedResult<StockDocumentResponse>>(await StockManagementEndpoints.ListAsync(StockDocumentKinds.Receipt, null, null, null, null, null, null, null,
            1, 50, h.Documents, Actor, default, docs));
        Assert.Equal((1L, 12d), ((long)full.Total, Assert.Single(full.Items).Summary.TotalQuantity));
    }

    [Fact]
    public async Task Wo_wip_transactions_return_once_and_reservations_are_issued_or_let_go()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var wh = await h.WarehouseAsync("WH-01");
        var item = await h.ItemAsync("SP-000187");
        await h.PostAsync("Receipt", item, wh, 40, unitCost: 380);
        var svc = h.Integration;
        async Task<StockBalance> Stock() => (await h.BalanceAsync(item, wh))!;
        async Task<string> StatusNow(string id) => (await svc.TransactionsAsync(Actor, null, null, null, null, null, null, default)).Single(r => r.Id == id).Status;

        var used = ValueOf<IntegrationTransactionRow>(await svc.PostAsync(new PostIntegrationTransaction("WO", "WO-0040", "Consumption", item.Id, 4), Actor, default));
        Assert.Equal(36, (await Stock()).QuantityOnHand);
        Assert.Equal(404, StatusOf(await svc.ReturnAsync(used.Id, new InventoryActor("other", "client-2", "tenant-2"), default)));
        await Task.WhenAll(svc.ReturnAsync(used.Id, Actor, default), svc.ReturnAsync(used.Id, Actor, default));   // a double click
        Assert.Equal((40d, "Returned"), ((await Stock()).QuantityOnHand, await StatusNow(used.Id)));
        Assert.Equal(409, StatusOf(await svc.ReturnAsync(used.Id, Actor, default)));

        async Task<string> Reserve(double quantity)
        {
            var request = ValueOf<MaterialRequestResponse>(await svc.CreateAsync(new SaveMaterialRequest("WIP", "WIP-000352", item.Id, quantity, "Reservation"), Actor, default));
            Assert.Equal(200, StatusOf(await svc.ApproveAsync(request.Id, new(null), Actor, default)));
            return (await h.MaterialRequests.GetByIdAsync(request.Id))!.ReservationId!;
        }

        var issued = await Reserve(3);
        Assert.Equal(200, StatusOf(await svc.CompleteAsync(issued, Actor, default)));
        Assert.Equal((37d, 0d, "Issued"), ((await Stock()).QuantityOnHand, (await Stock()).QuantityReserved, await StatusNow(issued)));

        var dropped = await Reserve(5);
        Assert.Equal(5, (await Stock()).QuantityReserved);
        Assert.Equal(204, StatusOf(await svc.ReturnAsync(dropped, Actor, default)));
        Assert.Equal((37d, 0d, "Released"), ((await Stock()).QuantityOnHand, (await Stock()).QuantityReserved, await StatusNow(dropped)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_disposed_lot_can_be_restored_with_its_quantity(bool inLedger)
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var wh = await h.WarehouseAsync("WH-01");
        var bin = await h.BinAsync(wh, "A-01-01");
        var item = await h.ItemAsync("CH-000077", batchTracked: true);
        if (inLedger) await h.PostAsync("Receipt", item, wh, 20, bin: bin, batch: "LOT-1");
        var lot = ValueOf<ExpiryItemResponse>(await ExpiryManagementEndpoints.CreateAsync(new SaveExpiryRequest(item.Id, "LOT-1", DateTime.UtcNow.Date.AddDays(5), 20, wh.Id, bin.Id),
            h.Expiries, h.ExpirySettings, h.Items, h.Batches, h.Serials, h.Balances, h.Warehouses, h.Bins, Actor, h.Log, default));
        async Task<ExpiryItemResponse> Act(string action) => ValueOf<ExpiryItemResponse>(await ExpiryManagementEndpoints.ActAsync(lot.Id, new ExpiryActionRequest(action),
            h.Expiries, h.ExpirySettings, h.Items, h.Batches, h.Serials, h.Balances, h.Ledger, Actor, h.Log, default));

        for (var round = 0; round < 2; round++)
        {
            var disposed = await Act("Dispose");
            Assert.Equal((ExpiryDispositions.Disposed, 0d), (disposed.Disposition, disposed.AvailableQty));
            var restored = await Act("Reopen");
            Assert.Equal((ExpiryDispositions.Open, 20d), (restored.Disposition, restored.AvailableQty));
            if (inLedger) Assert.Equal(20, (await h.BalanceAsync(item, wh, bin, "LOT-1"))!.QuantityOnHand);
        }
    }

    [Fact]
    public async Task Item_information_is_saved_and_a_serial_beyond_the_batch_adds_a_unit()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var wh = await h.WarehouseAsync("WH-01");
        var bin = await h.BinAsync(wh, "BIN-A11");
        var item = await h.ItemAsync("SP-000184");
        Task<IResult> Set(string? uom) => BatchSerialEndpoints.SetTrackingAsync(item.Id, new ItemTrackingRequest(TrackingMethods.BatchAndSerial, "BB", "Bearings", uom), h.Items, h.Balances,
            h.Batches, Actor, h.Log, default);
        Assert.Equal(200, StatusOf(await Set("BOX")));
        var saved = (await h.Items.GetByIdAsync(item.Id))!;
        Assert.Equal(("Bearings", "BOX", true), (saved.Category, saved.Uom, saved.SerialTracked));

        var batch = ValueOf<BatchResponse>(await BatchSerialEndpoints.CreateBatchAsync(new SaveBatchRequest(item.Id, "LOT-9", new DateTime(2026, 1, 1), new DateTime(2030, 1, 1), 1, 1, "Apex", "PO-1", WarehouseId: wh.Id,
            BinId: bin.Id), h.Items, h.Batches, h.Serials, h.Balances, h.Transactions, h.Warehouses, h.Bins, h.Preferences, Actor, h.Log, default));
        Assert.Equal(201, StatusOf(await BatchSerialEndpoints.CreateSerialAsync(new SaveSerialRequest(batch.Id, "BB-EXTRA", null, wh.Id, bin.Id, null, new DateTime(2030, 1, 1)),
            h.Items, h.Batches, h.Serials, h.Warehouses, h.Bins, h.Transactions, Actor, h.Log, default)));
        var grown = (await h.Batches.GetByIdAsync(batch.Id))!;
        Assert.Equal((2d, 2d), (grown.ReceivedQty, grown.AvailableQty));

        await h.PostAsync("Receipt", item, wh, 1, bin: bin, batch: "LOT-9");
        Assert.Equal(409, StatusOf(await Set("KG")));
    }

    [Fact]
    public async Task Category_attributes_warehouse_status_unit_cost_and_reorder_levels_save_as_the_screens_send_them()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var category = ValueOf<ItemCategoryDetailResponse>(await ItemCategoryEndpoints.CreateAsync(new SaveItemCategoryRequest(null, "Bearings", null, null, null, null, null,
            Attributes: ["Bore", "Grade"]), h.Lists, h.Items, h.Balances, h.Preferences, Actor, h.Log, default)).Category;
        var attributes = ValueOf<IEnumerable<CategoryAttributeResponse>>(await ItemCategoryEndpoints.AttributesAsync(category.Id, h.Lists, Actor, default));
        Assert.Equal(["Bore", "Grade"], attributes.Select(a => a.Name).Order());

        var wh = await h.WarehouseAsync("WH-01");
        Task<IResult> Status(string? s) => WarehouseEndpoints.SetStatusAsync(wh.Id, new WarehouseStatusRequest(s), h.Warehouses, h.Places, Actor, h.Log, default);
        Assert.Equal(400, StatusOf(await Status("Closed")));
        Assert.Equal(200, StatusOf(await Status("Inactive")));
        Assert.Equal(RecordStatuses.Inactive, (await h.Warehouses.GetByIdAsync(wh.Id))!.Status);
        Assert.Equal(200, StatusOf(await Status("Active")));

        var bin = await h.BinAsync(wh, "BIN-A11");
        var item = await h.ItemAsync("SP-000184", unitCost: 240);
        Assert.Equal(204, StatusOf(await h.UnitCosts.RemoveAsync(item.Id, Actor, default)));
        Assert.Equal(0, (await h.Items.GetByIdAsync(item.Id))!.UnitCost);
        await h.PostAsync("Receipt", item, wh, 5, unitCost: 240, bin: bin);
        Assert.Equal(409, StatusOf(await h.UnitCosts.RemoveAsync(item.Id, Actor, default)));

        var (row, _, error) = await h.Reorder.UpsertAsync(new SaveReorderLevelRequest(item.Id, wh.Id, bin.Id, 5, 10, 40, 40, 30), null, Actor, default);
        Assert.Null(error);
        Assert.Equal(40, row!.MaximumLevel);
    }

    [Fact]
    public async Task Every_stock_form_opens_before_a_warehouse_is_chosen()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var wh = await h.WarehouseAsync("WH-01");
        await h.BinAsync(wh, "BIN-A11");
        foreach (var kind in new[] { StockDocumentKinds.Receipt, StockDocumentKinds.Issue, StockDocumentKinds.Transfer, StockDocumentKinds.Adjustment, StockDocumentKinds.Reservation })
        {
            async Task<StockDocumentFormOptions> Options(string? warehouseId) => ValueOf<StockDocumentFormOptions>(await StockManagementEndpoints.FormOptionsAsync(kind,
                warehouseId, null, h.Warehouses, h.Stores, h.Bins, h.Items, h.Documents, h.Numbers, Actor, default, new WorkSources(h.Database)));
            var blank = await Options(null);
            Assert.NotNull(blank.NextNumber);
            Assert.Equal((1, 0), (blank.Warehouses.Count, blank.Bins.Count));
            Assert.Single((await Options(wh.Id)).Bins);
        }
    }

    [Fact]
    public async Task Stock_forms_offer_the_open_projects_and_work_orders_of_the_callers_client()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        async Task Add(string collection, params BsonDocument[] rows) => await h.Database.GetCollection<BsonDocument>(collection).InsertManyAsync(rows);
        await Add("projects", new() { ["project_code"] = "PRJ-1", ["project_name"] = "Chiller", ["client_id"] = "client-1", ["status"] = "Active" },
            new() { ["project_code"] = "PRJ-2", ["project_name"] = "Old", ["client_id"] = "client-1", ["status"] = "Completed" },
            new() { ["project_code"] = "PRJ-3", ["project_name"] = "Theirs", ["client_id"] = "client-2", ["status"] = "Active" });
        await Add("work_orders", new() { ["work_order_id"] = "WO-1", ["title"] = "Fix pump", ["client_id"] = "client-1", ["status"] = "Open" },
            new() { ["work_order_id"] = "WO-2", ["title"] = "Gone", ["client_id"] = "client-1", ["status"] = "Open", ["is_deleted"] = true });
        var sources = new WorkSources(h.Database);
        Assert.Equal("PRJ-1 – Chiller", Assert.Single(await sources.ProjectsAsync(Actor, default)).Label);
        Assert.Equal("WO-1", Assert.Single(await sources.WorkOrdersAsync(Actor, default)).Value);
        Assert.Empty(await sources.PeopleAsync(Actor, default));
    }
}
