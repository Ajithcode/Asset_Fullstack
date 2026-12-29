using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Endpoints;
using A360.Inventory.Api.IoC;
using A360.Inventory.Api.Ledger;
using A360.Inventory.Api.Middlewares;
using A360.Inventory.Domain.Entities;
using A360.Repository.Settings;

namespace A360.Inventory.Tests;

/// <summary>The fields and actions the Inventory screens show: settings, documents, purchase requests, returns, GRN, held postings.</summary>
[Collection(MongoCollection.Name)]
public sealed class ScreenFieldTests(MongoFixture mongo)
{
    private static readonly InventoryActor Actor = InventoryHarness.Actor;
    private static readonly InventoryActor Stranger = new("other", "client-2", "tenant-2");

    private static int? StatusOf(IResult result) => result is IStatusCodeHttpResult status ? status.StatusCode : null;

    private static T ValueOf<T>(IResult result) =>
        (T)(result.GetType().GetProperty("Value", BindingFlags.Public | BindingFlags.Instance)?.GetValue(result)
            ?? throw new InvalidOperationException($"{result.GetType().Name} has no value: {StatusOf(result)}"));

    private static async Task SetAsync(InventoryHarness h, SaveInventorySettingsRequest request) =>
        Assert.Equal(200, StatusOf(await h.Preferences.SaveAsync(request, Actor, default)));

    private static async Task<StockDocument> OkAsync(Task<DocumentResult> action)
    {
        var result = await action;
        Assert.True(result.Problem is null, result.Message);
        return result.Document!;
    }

    // ================================================================ start-up

    [Fact]
    public async Task Every_route_builds_once_and_its_services_resolve()
    {
        // Only these settings, never an appsettings file: the connection is the throw-away server's.
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"{MongoDbSettings.SectionName}:ConnectionString"] = $"mongodb://{mongo.Client.Settings.Server}", [$"{MongoDbSettings.SectionName}:DatabaseName"] = "inv_routes",
            ["Jwt:SigningKey"] = new string('k', 64), ["Jwt:Issuer"] = "test", ["Jwt:Audience"] = "test",
        });
        builder.Services.AddInventoryApiServices(builder.Configuration);
        await using var app = builder.Build();
        app.UseInventoryApiMiddlewares();

        var routes = ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>()
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? []).Select(m => $"{m} {e.RoutePattern.RawText?.TrimEnd('/')}")).ToList();
        Assert.Empty(routes.GroupBy(r => r).Where(g => g.Count() > 1).Select(g => g.Key));
        Assert.Contains("PUT /api/inventory/settings", routes);
        Assert.Contains("POST /api/inventory/stock-management/stock-receipts/{id}/verification/approve", routes);

        await using var scope = app.Services.CreateAsyncScope();
        foreach (var type in new[] { typeof(StockReturns), typeof(WoWipIntegration), typeof(ReorderLevels), typeof(UnitCosts), typeof(ItemCatalog), typeof(Places), typeof(ItemInsights) })
        {
            Assert.NotNull(scope.ServiceProvider.GetRequiredService(type));
        }
    }

    // ================================================================ settings

    [Fact]
    public async Task Settings_have_defaults_are_patched_and_belong_to_the_client()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var start = await h.Preferences.GetAsync(Actor.ClientId, default);
        Assert.Equal((9, "CAT-", 90, 12, true), (start.ItemMaster.RowsPerPage, start.ItemCategory.CodePrefix, start.Supplier.ExpiryWindowDays, start.BatchSerial.NearExpiryMonths, start.WoWip.AutoUpdates));

        await SetAsync(h, new(ItemMaster: new(RowsPerPage: 25), Warehouse: new(NearFullPercent: 75)));
        await SetAsync(h, new(ItemMaster: new(LowStockRule: "below")));
        var saved = await h.Preferences.GetAsync(Actor.ClientId, default);
        Assert.Equal((25, "below", 60, 75), (saved.ItemMaster.RowsPerPage, saved.ItemMaster.LowStockRule, saved.Warehouse.HealthyPercent, saved.Warehouse.NearFullPercent));
        Assert.Equal(9, (await h.Preferences.GetAsync(Stranger.ClientId, default)).ItemMaster.RowsPerPage);

        Assert.Equal(400, StatusOf(await h.Preferences.SaveAsync(new(Warehouse: new(HealthyPercent: 80)), Actor, default)));   // above Near Full
        Assert.Equal(400, StatusOf(await h.Preferences.SaveAsync(new(ItemMaster: new(LowStockRule: "sometimes")), Actor, default)));
        Assert.Equal(60, (await h.Preferences.GetAsync(Actor.ClientId, default)).Warehouse.HealthyPercent);
    }

    // ================================================================ items

    [Fact]
    public async Task Items_keep_tags_remarks_documents_and_follow_the_low_stock_rule()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var wh = await h.WarehouseAsync("WH-01");
        var item = await h.ItemAsync("SP-000184", reorderLevel: 10);
        await h.PostAsync("Receipt", item, wh, 10);

        async Task<ItemMasterResponse> Row() => ValueOf<ItemMasterDetailResponse>(await ItemMasterEndpoints.GetAsync(item.Id, h.Items, h.Balances, h.Transactions, h.Insights,
            Actor, h.Log, default)).Item;
        Assert.Equal("Low Stock", (await Row()).DisplayStatus);
        await SetAsync(h, new(ItemMaster: new(LowStockRule: "below")));
        Assert.NotEqual("Low Stock", (await Row()).DisplayStatus);

        var form = new SaveItemMasterRequest(item.ItemCode, item.ItemName, "Mechanical", null, "EA", null, 10, null, null, 10, null, null, null, null, null,
            AttributeTags: ["Voltage", " voltage ", "Size"], Remarks: "Keep dry");
        form.ApplyTo(item, isNew: false);
        Assert.Equal((2, "Keep dry"), (item.AttributeTags.Count, item.Remarks));
        (form with { AttributeTags = null, Remarks = null }).ApplyTo(item, isNew: false);
        Assert.Equal((2, "Keep dry"), (item.AttributeTags.Count, item.Remarks));   // left out: kept

        Assert.Equal(400, StatusOf(await ItemMasterEndpoints.AttachDocumentAsync(item.Id, new("a.pdf", Url: "javascript:alert(1)"), h.Items, Actor, h.Log, default)));
        Assert.Equal(404, StatusOf(await ItemMasterEndpoints.AttachDocumentAsync(item.Id, new("a.pdf"), h.Items, Stranger, h.Log, default)));
        var documents = ValueOf<List<ItemDocument>>(await ItemMasterEndpoints.AttachDocumentAsync(item.Id, new("datasheet.pdf", "Datasheet", "/media/1.pdf", 2048), h.Items, Actor,
            h.Log, default));
        Assert.Equal(("datasheet.pdf", "storekeeper"), (Assert.Single(documents).Name, documents[0].AddedBy));
        Assert.Single((await Row()).Documents);
        await ItemMasterEndpoints.RemoveDocumentAsync(item.Id, documents[0].Id, h.Items, Actor, h.Log, default);
        Assert.Empty((await Row()).Documents);

        Assert.Equal(404, StatusOf(await ItemMasterEndpoints.SetStatusAsync(new([item.Id, "64b000000000000000000000"], "Inactive"), h.Items, Actor, h.Log, default)));
        Assert.Equal(RecordStatuses.Active, (await h.Items.GetByIdAsync(item.Id))!.Status);   // all or none
        Assert.Equal(200, StatusOf(await ItemMasterEndpoints.SetStatusAsync(new([item.Id], "Inactive"), h.Items, Actor, h.Log, default)));
        Assert.Equal(RecordStatuses.Inactive, (await h.Items.GetByIdAsync(item.Id))!.Status);
    }

    [Fact]
    public async Task Purchase_requests_for_items_use_the_quantity_rule_and_count_as_on_order()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var wh = await h.WarehouseAsync("WH-01");
        var item = await h.ItemAsync("SP-000184", reorderLevel: 20, unitCost: 5);
        item.ReorderQuantity = 10;
        await h.Items.UpdateAsync(item.Id, item);
        var bare = await h.ItemAsync("SP-000185");
        await h.PostAsync("Receipt", item, wh, 4);

        Assert.Equal(400, StatusOf(await h.Reorder.CreateItemRequestsAsync(new([item.Id, bare.Id]), Actor, default)));   // bare has no quantity
        Assert.Equal(0, await h.PurchaseRequests.CountAsync(Builders<InventoryPurchaseRequest>.Filter.Empty));
        var first = Assert.Single(ValueOf<List<ItemPurchaseRequestRow>>(await h.Reorder.CreateItemRequestsAsync(new([item.Id]), Actor, default)));
        Assert.Equal((10d, "Pending"), (first.Quantity, first.Status));

        await SetAsync(h, new(SpareParts: new(PrQtyMode: "gap")));
        var second = Assert.Single(ValueOf<List<ItemPurchaseRequestRow>>(await h.Reorder.CreateItemRequestsAsync(new([item.Id]), Actor, default)));
        Assert.Equal(26, second.Quantity);   // 2 × 20 − 4 on hand − 10 on order
        Assert.Equal(36, (await h.Insights.OnOrderAsync(Actor, default))[item.Id]);

        Assert.Equal(200, StatusOf(await h.Reorder.SetRequestStatusAsync(first.Id, new("Approved"), Actor, default)));
        Assert.Equal(200, StatusOf(await h.Reorder.SetRequestStatusAsync(first.Id, new("Ordered"), Actor, default)));
        Assert.Equal(409, StatusOf(await h.Reorder.SetRequestStatusAsync(first.Id, new("Approved"), Actor, default)));
        Assert.Equal(36, (await h.Insights.OnOrderAsync(Actor, default))[item.Id]);
        Assert.Equal(200, StatusOf(await h.Reorder.SetRequestStatusAsync(second.Id, new("Cancelled"), Actor, default)));
        Assert.Equal(10, (await h.Insights.OnOrderAsync(Actor, default))[item.Id]);

        var listed = ValueOf<PagedResult<ItemPurchaseRequestRow>>(await SparePartEndpoints.ListPurchaseRequestsAsync(null, null, null, null, h.PurchaseRequests, Actor, default));
        Assert.Equal("Ordered", Assert.Single(listed.Items).Status);

        // The receipt form's PO picker, and what has arrived against it.
        await OkAsync(h.StockDocuments.CreateAsync(StockDocumentKinds.Receipt, new(Type: "Purchase Receipt", ReferenceNo: first.RequestNumber, Supplier: "Apex", WarehouseId: wh.Id,
            Items: [new(item.Id, null, 4, OrderedQty: 10)], Action: "Post"), Actor, default));
        var order = Assert.Single(ValueOf<List<OpenPurchaseOrder>>(await StockFollowUpEndpoints.PurchaseOrdersAsync(null, h.PurchaseRequests, h.Documents, Actor, default)));
        Assert.Equal((10d, 4d), (order.Lines[0].Ordered, order.Lines[0].Received));
    }

    [Fact]
    public async Task Categories_carry_tracking_flags_figures_prefix_and_required_description()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        await SetAsync(h, new(ItemCategory: new(CodePrefix: "GRP-", RequireDescription: true)));
        Task<IResult> Create(SaveItemCategoryRequest form) => ItemCategoryEndpoints.CreateAsync(form, h.Lists, h.Items, h.Balances, h.Preferences, Actor, h.Log, default);
        Assert.Equal(400, StatusOf(await Create(new(null, "Bearings", null, null, null, null, null))));
        Assert.Equal(201, StatusOf(await Create(new(null, "Bearings", "Ball and roller", null, null, null, null, null, TrackBatch: true, LowStockAlerts: false))));

        var item = await h.ItemAsync("SP-1", reorderLevel: 5);
        (item.Category, item.ItemGroup, item.MinimumStock) = ("Bearings", "Ball Bearings", 2);
        await h.Items.UpdateAsync(item.Id, item);
        var row = ValueOf<PagedResult<ItemCategoryResponse>>(await ItemCategoryEndpoints.ListAsync("Bearings", null, null, null, null, h.Lists, h.Items, h.Balances, Actor, default))
            .Items.Single(c => c.Name == "Bearings");
        Assert.StartsWith("GRP-", row.Code);
        Assert.Equal((true, false, false, 1, 1), (row.TrackBatch, row.TrackSerial, row.LowStockAlerts, row.MinStockAlerts, row.ReorderItems));
        Assert.Equal(["Ball Bearings"], row.ItemGroups);
    }

    // ================================================================ suppliers

    [Fact]
    public async Task Suppliers_carry_scores_spend_and_orders()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var wh = await h.WarehouseAsync("WH-01");
        var item = await h.ItemAsync("SP-000184");
        var form = new SaveSupplierRequest("Apex", "Mechanical Spares", "R N", "sales@apex.example", ContractStart: DateTime.UtcNow.Date.AddDays(-5),
            ContractEnd: DateTime.UtcNow.Date.AddDays(60), Quality: 97, Price: 88, Rating: 4.5);
        Task<IResult> Create(SaveSupplierRequest f) => SupplierEndpoints.CreateAsync(f, h.Suppliers, h.Items, h.Preferences, Actor, h.Log, default);
        Assert.Equal(400, StatusOf(await Create(form with { Quality = 101 })));
        Assert.Equal(400, StatusOf(await Create(form with { Rating = 6 })));
        var apex = ValueOf<SupplierResponse>(await Create(form));
        Assert.Equal(("Expiring Soon", 97d, 88d, 4.5), (apex.ContractState, apex.Quality, apex.Price, apex.Rating));
        await SetAsync(h, new(Supplier: new(ExpiryWindowDays: 30)));

        await OkAsync(h.StockDocuments.CreateAsync(StockDocumentKinds.Receipt, new(Type: "Purchase Receipt", ReferenceNo: "PO-7", Supplier: "Apex", WarehouseId: wh.Id,
            Items: [new(item.Id, null, 6, OrderedQty: 10, UnitCost: 50)], Action: "Post"), Actor, default));
        var row = Assert.Single(ValueOf<PagedResult<SupplierResponse>>(await SupplierEndpoints.ListAsync(null, null, null, null, null, null, h.Suppliers, h.Items, h.Transactions,
            h.PurchaseRequests, h.Preferences, Actor, default)).Items);
        Assert.Equal(("Active", 300d, null), (row.ContractState, row.SpendYtd, row.OnTimeDelivery));
        Assert.Equal(300, ValueOf<SupplierSummary>(await SupplierEndpoints.SummaryAsync(h.Suppliers, h.Transactions, h.PurchaseRequests, h.Preferences, Actor, default)).TotalSpendYtd);

        async Task<List<SupplierOrderRow>> Orders() => ValueOf<List<SupplierOrderRow>>(await SupplierEndpoints.OrdersAsync(apex.Id, h.Suppliers, h.PurchaseRequests, h.Documents, Actor, default));
        Assert.Equal(("PO-7", "Partially Received", 500d), (Assert.Single(await Orders()).Number, (await Orders())[0].Status, (await Orders())[0].Amount));
        await OkAsync(h.StockDocuments.CreateAsync(StockDocumentKinds.Receipt, new(Type: "Purchase Receipt", ReferenceNo: "PO-7", Supplier: "Apex", WarehouseId: wh.Id,
            Items: [new(item.Id, null, 4, OrderedQty: 10, UnitCost: 50)], Action: "Post"), Actor, default));
        Assert.Equal(("Received", 500d), (Assert.Single(await Orders()).Status, (await Orders())[0].Amount));

        var detail = ValueOf<SupplierDetail>(await SupplierEndpoints.GetAsync(apex.Id, h.Suppliers, h.Items, h.Transactions, h.PurchaseRequests, h.Preferences, Actor, default));
        Assert.Equal((12, 97d, null), (detail.Trend.Count, detail.Trend[^1].Quality, detail.Trend[0].Quality));
    }

    // ================================================================ stock documents

    [Fact]
    public async Task A_receipt_is_verified_then_approved_and_its_grn_moves_on()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var wh = await h.WarehouseAsync("WH-01");
        var item = await h.ItemAsync("SP-000184");
        const string kind = StockDocumentKinds.Receipt;
        var doc = await OkAsync(h.StockDocuments.CreateAsync(kind, new(Type: "Opening Stock", WarehouseId: wh.Id, Items: [new(item.Id, null, 5)]), Actor, default));
        Assert.Equal(409, (await h.StockDocuments.VerifyAsync(doc.Id, null, Actor, default)).Status);   // still a draft
        await OkAsync(h.StockDocuments.PostAsync(kind, doc.Id, Actor, default));
        Assert.Equal(409, (await h.StockDocuments.ApproveAsync(kind, doc.Id, null, Actor, default)).Status);   // not verified
        await OkAsync(h.StockDocuments.VerifyAsync(doc.Id, "Counted", Actor, default));
        var approved = await OkAsync(h.StockDocuments.ApproveAsync(kind, doc.Id, null, Actor, default));
        Assert.Equal(409, (await h.StockDocuments.ApproveAsync(kind, doc.Id, null, Actor, default)).Status);

        var view = await StockManagementEndpoints.ResponseAsync(approved, h.StockDocuments, default);
        Assert.Equal(("Posted", "Approved", 3, "Pending QC"), (view.Status, view.DisplayStatus, view.Stage, view.GrnStatus));
        Assert.All(view.Workflow, s => Assert.Equal("Done", s.State));
        Assert.Equal(5, (await h.BalanceAsync(item, wh))!.QuantityOnHand);   // approving did not move stock again

        async Task<int> Listed(string status) => (int)ValueOf<PagedResult<StockDocumentListRow>>(await StockManagementEndpoints.ListAsync(kind, null, status, null, null, null, null,
            null, null, null, h.Documents, Actor, default)).Total;
        Assert.Equal((1, 0), (await Listed("Approved"), await Listed("Posted")));

        async Task<GrnRow> Grn() => Assert.Single(ValueOf<GrnList>(await StockFollowUpEndpoints.GrnAsync(null, null, null, null, null, null, h.Documents, Actor, default)).Items);
        Assert.StartsWith("GRN-", (await Grn()).GrnNumber);
        await OkAsync(h.StockDocuments.AdvanceGrnAsync(doc.Id, null, Actor, default));
        Assert.Equal("Inspected", (await Grn()).Status);
        await OkAsync(h.StockDocuments.AdvanceGrnAsync(doc.Id, null, Actor, default));
        Assert.Equal("Completed", (await Grn()).Status);
        Assert.Equal(409, (await h.StockDocuments.AdvanceGrnAsync(doc.Id, null, Actor, default)).Status);
    }

    [Fact]
    public async Task Returns_go_back_where_they_came_from_and_never_exceed_the_issue()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var wh = await h.WarehouseAsync("WH-01");
        StorageBin a = await h.BinAsync(wh, "A"), b = await h.BinAsync(wh, "B");
        var item = await h.ItemAsync("SP-000184");
        await h.PostAsync("Receipt", item, wh, 6, unitCost: 10, bin: a);
        await h.PostAsync("Receipt", item, wh, 4, unitCost: 20, bin: b);
        var issue = await OkAsync(h.StockDocuments.CreateAsync(StockDocumentKinds.Issue, new(WarehouseId: wh.Id, IssueToType: "Work Order", IssueTo: "WO-1",
            Items: [new(item.Id, null, 8)], Action: "Post"), Actor, default));   // 6 from A, 2 from B

        Task<IResult> Return(double quantity, string condition, InventoryActor? who = null) =>
            h.Returns.CreateAsync(issue.Id, new(item.Id, null, quantity, condition, "Not needed"), who ?? Actor, default);
        Assert.Equal(404, StatusOf(await Return(1, "Damaged", Stranger)));
        Assert.Equal(400, StatusOf(await Return(9, "Damaged")));
        Assert.Equal(400, StatusOf(await Return(1, "Rusty")));

        var damaged = ValueOf<StockReturnResponse>(await Return(5, "Damaged"));
        Assert.Equal(("RT-000001", false), (damaged.ReturnNumber, damaged.Restocked));
        Assert.Equal((0d, 2d), ((await h.BalanceAsync(item, wh, a))!.QuantityOnHand, (await h.BalanceAsync(item, wh, b))!.QuantityOnHand));

        var good = ValueOf<StockReturnResponse>(await Return(3, "Good – Restock"));   // the last of A's six, and both of B's
        Assert.Equal(2, good.TransactionNumbers.Count);
        var (backA, backB) = ((await h.BalanceAsync(item, wh, a))!, (await h.BalanceAsync(item, wh, b))!);
        Assert.Equal((1d, 10d, 4d, 20d), (backA.QuantityOnHand, backA.AverageCost, backB.QuantityOnHand, backB.AverageCost));
        Assert.Equal(400, StatusOf(await Return(1, "Damaged")));   // all eight are back

        Assert.Equal(409, (await h.StockDocuments.ReverseAsync(StockDocumentKinds.Issue, issue.Id, "mistake", Actor, default)).Status);
        Assert.Equal(2, (await h.Returns.ListAsync(Actor, issue.Id, null, null, null, default)).Count);
        Assert.Empty(await h.Returns.ListAsync(Stranger, issue.Id, null, null, null, default));
    }

    [Fact]
    public async Task Two_returns_at_once_cannot_both_take_the_same_quantity()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var wh = await h.WarehouseAsync("WH-01");
        var item = await h.ItemAsync("SP-000184");
        await h.PostAsync("Receipt", item, wh, 5, unitCost: 10);
        var issue = await OkAsync(h.StockDocuments.CreateAsync(StockDocumentKinds.Issue, new(WarehouseId: wh.Id, IssueToType: "User", IssueTo: "A", Items: [new(item.Id, null, 5)],
            Action: "Post"), Actor, default));
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => h.Returns.CreateAsync(issue.Id, new(item.Id, null, 5, "Good – Restock", "Back"), Actor, default)));
        Assert.Equal(5, (await h.BalanceAsync(item, wh))!.QuantityOnHand);
        Assert.Single(await h.Returns.ListAsync(Actor, issue.Id, null, null, null, default));
    }

    [Fact]
    public async Task Adjustments_are_signed_and_approval_can_be_switched_off()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var wh = await h.WarehouseAsync("WH-01");
        var item = await h.ItemAsync("SP-000184");
        await h.PostAsync("Receipt", item, wh, 10);
        const string kind = StockDocumentKinds.Adjustment;
        SaveStockDocumentRequest Form(string type, double quantity, string? remarks = null, double? counted = null) =>
            new(Type: type, ReasonCategory: "Damage / Expiry", WarehouseId: wh.Id, Items: [new(item.Id, null, quantity, CountedQty: counted, Remarks: remarks)], Action: "Submit");
        async Task<double> OnHand() => (await h.BalanceAsync(item, wh))!.QuantityOnHand;

        var waiting = await OkAsync(h.StockDocuments.CreateAsync(kind, Form("Quantity Adjustment", -3), Actor, default));
        Assert.Equal((StockDocumentStatuses.PendingApproval, 10d), (waiting.DocumentStatus, await OnHand()));
        await OkAsync(h.StockDocuments.ApproveAsync(kind, waiting.Id, null, Actor, default));
        Assert.Equal(7, await OnHand());

        await SetAsync(h, new(StockAdjustment: new(RequireApproval: false, RequireLineRemarks: true)));
        Assert.Equal(400, (await h.StockDocuments.CreateAsync(kind, Form("Quantity Adjustment", 2), Actor, default)).Status);
        var posted = await OkAsync(h.StockDocuments.CreateAsync(kind, Form("Quantity Adjustment", 2, "found"), Actor, default));
        Assert.Equal((StockDocumentStatuses.Posted, 9d), (posted.DocumentStatus, await OnHand()));
        Assert.NotNull((await h.StockDocuments.CreateAsync(kind, Form("Write-off", 2, "x"), Actor, default)).Problem);
        await OkAsync(h.StockDocuments.CreateAsync(kind, Form("Physical Count Variance", 0, "count", counted: 6), Actor, default));
        Assert.Equal(6, await OnHand());

        // More than there is: nothing moves and the draft is left as a draft.
        var tooMuch = await h.StockDocuments.CreateAsync(kind, Form("Write-off", -50, "x"), Actor, default);
        Assert.Equal((409, StockDocumentStatuses.Draft, 6d), (tooMuch.Status, (await h.Documents.GetByIdAsync(tooMuch.Document!.Id))!.DocumentStatus, await OnHand()));
    }

    // ================================================================ batch / serial, unit cost, warehouse, expiry

    [Fact]
    public async Task Serial_only_items_have_serials_without_batch_stock()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var wh = await h.WarehouseAsync("WH-01");
        var item = await h.ItemAsync("SP-000184");
        Task<IResult> Track(string method) => BatchSerialEndpoints.SetTrackingAsync(item.Id, new(method, "BB"), h.Items, h.Balances, h.Batches, Actor, h.Log, default);
        Assert.Equal(200, StatusOf(await Track("Serial Only")));
        Assert.Equal("Serial Only", TrackingMethods.Of((await h.Items.GetByIdAsync(item.Id))!));
        Assert.Equal(201, (await h.PostAsync("Receipt", item, wh, 3)).StatusCode);   // no batch number asked for

        var today = DateTime.UtcNow.Date;
        var batch = ValueOf<BatchResponse>(await BatchSerialEndpoints.CreateBatchAsync(new(item.Id, null, today.AddDays(-9), today.AddMonths(8), 3, 2, "Apex", "PO-1", WarehouseId: wh.Id),
            h.Items, h.Batches, h.Serials, h.Balances, h.Transactions, h.Warehouses, h.Bins, h.Preferences, Actor, h.Log, default));
        Assert.Equal((3, "Expiring Soon"), (batch.SerialCount, batch.ExpiryState));   // within the default 12 months
        Assert.Equal(409, StatusOf(await Track("None")));
        await SetAsync(h, new(BatchSerial: new(NearExpiryMonths: 6)));
        var summary = ValueOf<BatchSerialSummary>(await BatchSerialEndpoints.SummaryAsync(item.Id, h.Batches, h.Serials, h.Balances, h.Transactions, h.Preferences, Actor, default));
        Assert.Equal((0, 3d, 2d, 1d), (summary.ExpiringSoon, summary.ReceivedQty, summary.AvailableQty, summary.IssuedQty));

        Assert.Equal(404, StatusOf(await BatchSerialEndpoints.SetWarrantyAsync(new(today, BatchId: batch.Id), h.Serials, Stranger, h.Log, default)));
        Assert.Equal(200, StatusOf(await BatchSerialEndpoints.SetWarrantyAsync(new(today.AddYears(2), BatchId: batch.Id), h.Serials, Actor, h.Log, default)));
        Assert.All(await h.Serials.FindAsync(Builders<ItemSerial>.Filter.Eq(x => x.BatchId, batch.Id)), s => Assert.Equal(today.AddYears(2), s.WarrantyUntil));

        await OkAsync(h.StockDocuments.CreateAsync(StockDocumentKinds.Issue, new(WarehouseId: wh.Id, IssueToType: "Work Order", IssueTo: "WO-9", Items: [new(item.Id, null, 1)],
            Action: "Post"), Actor, default));
        await h.PostAsync("Issue", item, wh, 1);   // from another module, against WO-2026-001
        Assert.Equal(new TraceabilitySummary(1, 2, 2, 0), ValueOf<TraceabilitySummary>(await BatchSerialEndpoints.TraceabilitySummaryAsync(item.Id, null, h.Batches, h.Serials,
            h.Transactions, Actor, default)));
    }

    [Fact]
    public async Task Unit_costs_are_imported_row_by_row()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var a = await h.ItemAsync("SP-1", unitCost: 10);
        await h.ItemAsync("SP-2", unitCost: 10);
        const string csv = "Item Code,Item Name,Category,Valuation Method,Unit Cost (INR),Current Stock\r\nsp-1,\"Bearing, ball\",X,FIFO,\"1,250.50\",99\r\nSP-2,,,,10,\r\nSP-9,,,,5,\r\nSP-1,,,,7,\r\nSP-2,,,,abc,\r\n";
        var result = ValueOf<ImportUnitCostsResult>(await h.UnitCosts.ImportAsync(new(csv), Actor, default));
        Assert.Equal((1, 1), (result.Updated, result.Unchanged));
        Assert.Equal([4, 5, 6], result.Skipped.Select(s => s.Row));

        var row = (await h.UnitCosts.RowsAsync(Actor, "SP-1", null, null, null, default)).Single();
        Assert.Equal((1250.5, "FIFO", "Import", 0d, null), (row.UnitCost, row.ValuationMethod, row.LastCostSource, row.CurrentStock, row.WarehouseCode));
        Assert.Equal(1250.5, (await h.Items.GetByIdAsync(a.Id))!.UnitCost);
        Assert.Equal(400, StatusOf(await h.UnitCosts.ImportAsync(new("Code,Price\r\nSP-1,5"), Actor, default)));

        var wh = await h.WarehouseAsync("WH-01");
        await h.PostAsync("Receipt", a, wh, 2, unitCost: 5);
        Assert.Equal("WH-01", (await h.UnitCosts.RowsAsync(Actor, "SP-1", null, null, null, default)).Single().WarehouseCode);
    }

    [Fact]
    public async Task Near_full_follows_the_setting()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var wh = await h.WarehouseAsync("WH-01");
        var bin = await h.BinAsync(wh, "A");
        (bin.Capacity, bin.CurrentItemCount) = (100, 85);
        await h.Bins.UpdateAsync(bin.Id, bin);
        async Task<string> Status() => (await h.Places.LoadAsync(Actor, default)).Bin(bin).Utilization.Status;
        Assert.Equal("Available", await Status());
        await SetAsync(h, new(Warehouse: new(NearFullPercent: 80)));
        Assert.Equal("Near Full", await Status());
    }

    // ================================================================ WO / WIP

    [Fact]
    public async Task With_automatic_updates_off_postings_wait_until_completed()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var wh = await h.WarehouseAsync("WH-01");
        var item = await h.ItemAsync("SP-000187");
        await h.PostAsync("Receipt", item, wh, 10, unitCost: 100);
        await SetAsync(h, new(WoWip: new(AutoUpdates: false)));
        var svc = h.Integration;
        async Task<double> OnHand() => (await h.BalanceAsync(item, wh))!.QuantityOnHand;
        async Task<List<IntegrationTransactionRow>> Pending() => await svc.TransactionsAsync(Actor, null, null, "Pending", null, null, null, default);

        var form = new PostIntegrationTransaction("WO", "WO-0040", "Consumption", item.Id, 2, ExternalReference: "job-1");
        var held = ValueOf<IntegrationTransactionRow>(await svc.PostAsync(form, Actor, default));
        Assert.Equal(held.Id, ValueOf<IntegrationTransactionRow>(await svc.PostAsync(form, Actor, default)).Id);   // sent twice: held once
        var request = ValueOf<MaterialRequestResponse>(await svc.CreateAsync(new SaveMaterialRequest("WIP", "WIP-000352", item.Id, 3), Actor, default));
        var approved = ValueOf<MaterialRequestResponse>(await svc.ApproveAsync(request.Id, new(null), Actor, default));
        Assert.Equal(("Approved", true, 10d, 2), (approved.Status, approved.PostingPending, await OnHand(), (await Pending()).Count));
        Assert.Equal(0, (await svc.ConsumptionAsync(Actor, null, null, null, null, null, null, default)).TotalConsumption);

        Assert.Equal(404, StatusOf(await svc.CompleteAsync(held.Id, Stranger, default)));
        await Task.WhenAll(svc.CompleteAsync(held.Id, Actor, default), svc.CompleteAsync(held.Id, Actor, default));   // a double click
        Assert.Equal(8, await OnHand());
        Assert.Equal(200, StatusOf(await svc.CompleteAsync(request.Id, Actor, default)));
        Assert.Equal(409, StatusOf(await svc.CompleteAsync(request.Id, Actor, default)));
        Assert.Equal((5d, 0), (await OnHand(), (await Pending()).Count));

        var unwanted = ValueOf<IntegrationTransactionRow>(await svc.PostAsync(form with { ExternalReference = null, Quantity = 500 }, Actor, default));
        Assert.Equal(409, StatusOf(await svc.CompleteAsync(unwanted.Id, Actor, default)));   // short: stays pending
        Assert.Single(await Pending());
        Assert.Equal(204, StatusOf(await svc.DiscardAsync(unwanted.Id, Actor, default)));
        Assert.Empty(await Pending());
    }
}
