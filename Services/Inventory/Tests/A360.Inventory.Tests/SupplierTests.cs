using System.Reflection;
using Microsoft.AspNetCore.Http;
using MongoDB.Bson;
using MongoDB.Driver;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Endpoints;
using A360.Inventory.Api.Ledger;
using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Tests;

/// <summary>Inventory › Supplier.</summary>
[Collection(MongoCollection.Name)]
public sealed class SupplierTests(MongoFixture mongo)
{
    private static readonly InventoryActor Actor = InventoryHarness.Actor;

    private static int? StatusOf(IResult result) => result is IStatusCodeHttpResult status ? status.StatusCode : null;

    private static T ValueOf<T>(IResult result) =>
        (T)(result.GetType().GetProperty("Value", BindingFlags.Public | BindingFlags.Instance)?.GetValue(result)
            ?? throw new InvalidOperationException($"{result.GetType().Name} has no value: {StatusOf(result)}"));

    private static SaveSupplierRequest Apex(DateTime? end = null) =>
        new("Apex Industrial Supplies", "Mechanical Spares", "Ramesh Nambiar", "sales@apex.example", "+91 20 4100 2200", "Plot 14, Bhosari MIDC, Pune",
            ContractStart: new DateTime(2026, 1, 1), ContractEnd: end ?? DateTime.UtcNow.Date.AddDays(200));

    private static Task<IResult> CreateAsync(InventoryHarness h, SaveSupplierRequest form) =>
        SupplierEndpoints.CreateAsync(form, h.Suppliers, h.Items, h.Preferences, Actor, h.Log, default);

    [Fact]
    public async Task Suppliers_get_codes_contracts_and_tiles()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        Assert.Equal(400, StatusOf(await CreateAsync(h, Apex() with { Email = "not-an-email" })));

        var apex = ValueOf<SupplierResponse>(await CreateAsync(h, Apex()));
        Assert.Equal(("SUP-0001", $"CONT-{DateTime.UtcNow.Year}-001", "30 Days", "INR", "Active", "Active"),
            (apex.Code, apex.ContractNo, apex.PaymentTerms, apex.Currency, apex.Status, apex.ContractState));
        Assert.Equal(409, StatusOf(await CreateAsync(h, Apex() with { SupplierName = "apex industrial supplies" })));

        var orion = ValueOf<SupplierResponse>(await CreateAsync(h, Apex(DateTime.UtcNow.Date.AddDays(10)) with { SupplierName = "Orion Electricals",
            Category = "Electrical Spares", ContactPerson = "Sunita Deshpande", Email = "sales@orion.example" }));
        Assert.Equal(("SUP-0002", "Expiring Soon"), (orion.Code, orion.ContractState));
        var summit = ValueOf<SupplierResponse>(await CreateAsync(h, new SaveSupplierRequest("Summit Service Partners", "Tools & Equipment", "Pallavi Joshi",
            "ops@summit.example")));
        Assert.Equal(("No Contract", null as string), (summit.ContractState, summit.ContractNo));

        // The screen puts a supplier on hold without asking for a reason.
        Assert.Equal(200, StatusOf(await SupplierEndpoints.SetStatusAsync(summit.Id, new SupplierStatusRequest("On Hold"), h.Suppliers, h.Items, h.Preferences, Actor, h.Log, default)));
        await SupplierEndpoints.SetStatusAsync(summit.Id, new SupplierStatusRequest("on hold", "Pending KYC"), h.Suppliers, h.Items, h.Preferences, Actor, h.Log, default);

        var tiles = ValueOf<SupplierSummary>(await SupplierEndpoints.SummaryAsync(h.Suppliers, h.Transactions, h.PurchaseRequests, h.Preferences, Actor, default));
        Assert.Equal((3, 2, 2, 1, 1), (tiles.TotalSuppliers, tiles.ActiveSuppliers, tiles.WithContract, tiles.ContractsExpiring, tiles.OnHold));

        var list = ValueOf<PagedResult<SupplierResponse>>(await SupplierEndpoints.ListAsync("ramesh", null, "Active", null, null, null, h.Suppliers, h.Items, h.Transactions, h.PurchaseRequests, h.Preferences, Actor,
            default));
        Assert.Equal("SUP-0001", Assert.Single(list.Items).Code);
    }

    [Fact]
    public async Task Spend_items_and_on_time_delivery_come_from_receipts_and_purchase_requests()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var apex = ValueOf<SupplierResponse>(await CreateAsync(h, Apex()));
        var bearing = await h.ItemAsync("SP-000184");
        bearing.PreferredSupplier = "Apex Industrial Supplies";
        await h.Items.UpdateAsync(bearing.Id, bearing);
        var wh = await h.WarehouseAsync("WH-01");
        await h.BinAsync(wh, "A-01-01");

        await h.Ledger.PostAsync(new PostStockTransactionRequest("Receipt", bearing.Id, null, 100, 240, wh.Id, null, null, null, null, null, null, null, null, null, null,
            "GRN-1", null, null, null, "apex industrial supplies", null, null, null, null), Actor, default);

        // A purchase request raised from a reorder suggestion, received on time.
        var (row, _, _) = await h.Reorder.UpsertAsync(new SaveReorderLevelRequest(bearing.Id, wh.Id, "A-01-01", 5, 20, 40, null, 60), null, Actor, default);
        var pr = ValueOf<PurchaseRequestResponse>(await h.Reorder.CreateRequestAsync(new CreatePurchaseRequest([row!.Id]), Actor, default));
        await h.Reorder.SetRequestStatusAsync(pr.Id, new PurchaseRequestStatusRequest("Received"), Actor, default);

        var detail = ValueOf<SupplierDetail>(await SupplierEndpoints.GetAsync(apex.Id, h.Suppliers, h.Items, h.Transactions, h.PurchaseRequests, h.Preferences, Actor, default));
        Assert.Equal((24000d, 1, 1, 100d), (detail.Spend.SpendYtd, detail.Spend.Receipts, detail.Spend.TotalOrders, detail.Spend.OnTimeDelivery!.Value));
        Assert.Equal(1, detail.Supplier.SuppliedItems);

        var supplied = ValueOf<List<SuppliedItem>>(await SupplierEndpoints.ItemsAsync(apex.Id, h.Suppliers, h.Items, h.Transactions, h.Balances, Actor, default));
        Assert.Equal(("SP-000184", true, 100d), (supplied.Single().ItemCode, supplied.Single().Preferred, supplied.Single().QuantityReceived));

        // Renaming carries to the item; a supplier with receipts and items is kept.
        await SupplierEndpoints.UpdateAsync(apex.Id, Apex() with { SupplierName = "Apex Industrial Supplies Pvt Ltd" }, h.Suppliers, h.Items, h.Preferences, Actor, h.Log, default);
        Assert.Equal("Apex Industrial Supplies Pvt Ltd", (await h.Items.GetByIdAsync(bearing.Id))!.PreferredSupplier);
        Assert.Equal(409, StatusOf(await SupplierEndpoints.DeleteAsync(apex.Id, h.Suppliers, h.Items, h.Transactions, h.PurchaseRequests, Actor, h.Log, default)));
    }

    [Fact]
    public async Task Fields_owned_by_master_data_are_kept_when_inventory_saves()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var apex = ValueOf<SupplierResponse>(await CreateAsync(h, Apex()));

        // A field Inventory does not know, as Master Data Management could add.
        var raw = h.Suppliers.GetType().BaseType!.GetProperty("Collection", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public)!
            .GetValue(h.Suppliers) as IMongoCollection<SupplierRecord>;
        var docs = raw!.Database.GetCollection<BsonDocument>(SupplierRecord.CollectionName);
        await docs.UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", ObjectId.Parse(apex.Id)), Builders<BsonDocument>.Update.Set("tax_id", "27AAACA1234A1Z5"));

        await SupplierEndpoints.UpdateAsync(apex.Id, Apex() with { Phone = "+91 20 4100 9999" }, h.Suppliers, h.Items, h.Preferences, Actor, h.Log, default);
        var doc = await docs.Find(Builders<BsonDocument>.Filter.Eq("_id", ObjectId.Parse(apex.Id))).SingleAsync();
        Assert.Equal(("27AAACA1234A1Z5", "+91 20 4100 9999", "Apex Industrial Supplies"), (doc["tax_id"].AsString, doc["phone"].AsString, doc["supplier_name"].AsString));
    }
}
