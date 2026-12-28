using System.Reflection;
using Microsoft.AspNetCore.Http;
using MongoDB.Driver;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Endpoints;
using A360.Inventory.Api.Ledger;
using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Tests;

/// <summary>Inventory › Stock Management: Receipt, Issue, Transfer, Adjustment and Reservation documents.</summary>
[Collection(MongoCollection.Name)]
public sealed class StockManagementTests(MongoFixture mongo)
{
    private static readonly InventoryActor Actor = InventoryHarness.Actor;

    private static int? StatusOf(IResult result) => result is IStatusCodeHttpResult status ? status.StatusCode : null;

    private static T ValueOf<T>(IResult result) =>
        (T)(result.GetType().GetProperty("Value", BindingFlags.Public | BindingFlags.Instance)?.GetValue(result)
            ?? throw new InvalidOperationException($"{result.GetType().Name} has no value: {StatusOf(result)}"));

    /// <summary>WH-01 with ST-01 (bins A11, A12) and WH-02 with ST-02 (bin B11), and two items.</summary>
    private sealed record Site(InventoryHarness H, Warehouse Central, InventoryStore Spares, StorageBin A11, StorageBin A12, Warehouse Plant, InventoryStore PlantStore,
        StorageBin B11, InventoryItem Bearing, InventoryItem Oil);

    private static async Task<Site> SiteAsync(MongoFixture mongo)
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var central = await h.WarehouseAsync("WH-01");
        var plant = await h.WarehouseAsync("WH-02");
        async Task<InventoryStore> Store(Warehouse w, string code) => await h.Stores.CreateAsync(new InventoryStore
            { WarehouseId = w.Id, WarehouseCode = w.Code, Code = code, Name = $"{code} store", ClientId = w.ClientId, Status = RecordStatuses.Active });
        async Task<StorageBin> Bin(Warehouse w, InventoryStore s, string code) => await h.Bins.CreateAsync(new StorageBin
            { WarehouseId = w.Id, WarehouseCode = w.Code, StoreId = s.Id, StoreCode = s.Code, Code = code, ClientId = w.ClientId, Status = RecordStatuses.Active });
        var spares = await Store(central, "ST-01");
        var plantStore = await Store(plant, "ST-02");
        return new Site(h, central, spares, await Bin(central, spares, "BIN-A11"), await Bin(central, spares, "BIN-A12"), plant, plantStore,
            await Bin(plant, plantStore, "BIN-B11"), await h.ItemAsync("SP-000184", reorderLevel: 10, unitCost: 240), await h.ItemAsync("CS-000321", unitCost: 1850));
    }

    private static async Task<StockDocument> CreateAsync(InventoryHarness h, string kind, SaveStockDocumentRequest form)
    {
        var result = await h.StockDocuments.CreateAsync(kind, form, Actor, default);
        Assert.True(result.Problem is null, result.Message);
        return result.Document!;
    }

    private static SaveStockDocumentRequest Receipt(Site s, params StockDocumentLineRequest[] lines) =>
        new(Type: "Purchase Receipt", ReferenceNo: "PO-004392", Supplier: "Apex Industrial Supplies", WarehouseId: s.Central.Id, StoreId: s.Spares.Id, BinId: s.A11.Id,
            Remarks: "Received items as per PO-004392.", Items: [.. lines]);

    private static async Task<double> OnHandAsync(Site s, InventoryItem item, StorageBin bin) =>
        (await s.H.Balances.FindAsync(Builders<StockBalance>.Filter.Eq(x => x.ItemId, item.Id) & Builders<StockBalance>.Filter.Eq(x => x.BinId, bin.Id)))
        .Sum(b => b.QuantityOnHand);

    [Fact]
    public async Task A_receipt_is_drafted_posted_to_the_ledger_and_reversed()
    {
        var s = await SiteAsync(mongo);
        var h = s.H;
        var draft = await CreateAsync(h, StockDocumentKinds.Receipt, Receipt(s,
            new StockDocumentLineRequest(s.Bearing.Id, null, 67, OrderedQty: 67, UnitCost: 240),
            new StockDocumentLineRequest(null, "CS-000321", 10, OrderedQty: 12)));

        Assert.Equal(("SR-000001", StockDocumentStatuses.Draft), (draft.DocumentNumber, draft.DocumentStatus));
        var view = await StockManagementEndpoints.ResponseAsync(draft, h.StockDocuments, default);
        Assert.Equal((2, 77d, 79d, 34580d), (view.Summary.TotalItems, view.Summary.TotalQuantity, view.Summary.TotalOrderedQty, view.Summary.TotalValue));
        Assert.Equal(["Received (Stores)", "Verified (Supervisor)", "Approved (Inventory)"], view.Workflow.Select(w => w.Name));
        Assert.Contains("post", view.AllowedActions);
        Assert.Equal(0, await OnHandAsync(s, s.Bearing, s.A11));   // a draft moves nothing

        var posted = (await h.StockDocuments.PostAsync(StockDocumentKinds.Receipt, draft.Id, Actor, default)).Document!;
        Assert.Equal(StockDocumentStatuses.Posted, posted.DocumentStatus);
        Assert.Equal(67, await OnHandAsync(s, s.Bearing, s.A11));
        Assert.StartsWith("GRN-", Assert.Single(posted.Lines[0].Postings).TransactionNumber);

        // Posted documents are fixed: no edits, no delete; a reversal takes the stock back out.
        Assert.Equal(409, (await h.StockDocuments.UpdateAsync(StockDocumentKinds.Receipt, draft.Id, Receipt(s), Actor, default)).Status);
        Assert.Equal(409, (await h.StockDocuments.DeleteAsync(StockDocumentKinds.Receipt, draft.Id, Actor, default)).Status);
        Assert.Equal(400, StatusOf((await h.StockDocuments.ReverseAsync(StockDocumentKinds.Receipt, draft.Id, null, Actor, default)).Problem!));
        var reversed = (await h.StockDocuments.ReverseAsync(StockDocumentKinds.Receipt, draft.Id, "Wrong PO", Actor, default)).Document!;
        Assert.Equal(StockDocumentStatuses.Reversed, reversed.DocumentStatus);
        Assert.Equal(0, await OnHandAsync(s, s.Bearing, s.A11));

        // A purchase receipt needs its PO reference and supplier.
        var invalid = await h.StockDocuments.CreateAsync(StockDocumentKinds.Receipt, Receipt(s) with { ReferenceNo = null, Supplier = " " }, Actor, default);
        Assert.Equal(["ReferenceNo", "Supplier"], ((HttpValidationProblemDetails)((Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult)invalid.Problem!).ProblemDetails)
            .Errors.Keys);
    }

    [Fact]
    public async Task An_issue_posts_all_lines_or_none_and_shows_availability()
    {
        var s = await SiteAsync(mongo);
        var h = s.H;
        await h.PostAsync("Receipt", s.Bearing, s.Central, 56, bin: s.A11, unitCost: 240);
        await h.PostAsync("Receipt", s.Oil, s.Central, 2, bin: s.A11, unitCost: 1850);

        var form = new SaveStockDocumentRequest(Type: "General Issue", ReferenceNo: "WO-0001", WarehouseId: s.Central.Id, StoreId: s.Spares.Id, BinId: s.A11.Id,
            IssueToType: "Work Order", IssueTo: "WO-0001", RequestedBy: "Kabir Shah", Department: "Maintenance",
            Items: [new(s.Bearing.Id, null, 4), new(s.Oil.Id, null, 3)], Action: "Post");
        var refused = await h.StockDocuments.CreateAsync(StockDocumentKinds.Issue, form, Actor, default);
        Assert.Equal(409, refused.Status);
        Assert.Contains("Insufficient stock of CS-000321", refused.Message);
        Assert.Equal(56, await OnHandAsync(s, s.Bearing, s.A11));   // the bearing line was not issued either
        var draft = Assert.Single(await h.Documents.FindAsync(Builders<StockDocument>.Filter.Eq(x => x.Kind, StockDocumentKinds.Issue)));
        Assert.Equal(StockDocumentStatuses.Draft, draft.DocumentStatus);   // kept as a draft to fix

        var availability = ValueOf<StockAvailabilityResponse>(await StockManagementEndpoints.AvailabilityAsync(s.Bearing.Id, s.Central.Id, s.Spares.Id, s.A11.Id, 4,
            h.Items, h.Balances, h.Bins, h.Insights, Actor, default));
        Assert.Equal((56d, 4d, 52d, "Sufficient"), (availability.Available, availability.RequestedQty, availability.BalanceQty, availability.Status));

        var fixedForm = form with { Items = [new(s.Bearing.Id, null, 4), new(s.Oil.Id, null, 2)] };
        var posted = (await h.StockDocuments.UpdateAsync(StockDocumentKinds.Issue, draft.Id, fixedForm, Actor, default)).Document!;
        Assert.Equal((StockDocumentStatuses.Posted, "SI-000001"), (posted.DocumentStatus, posted.DocumentNumber));
        Assert.Equal(52, await OnHandAsync(s, s.Bearing, s.A11));
        Assert.Equal(4 * 240 + 2 * 1850, StockManagementEndpoints.Totals(posted).TotalValue);
    }

    [Fact]
    public async Task A_transfer_needs_approval_and_draws_from_the_fullest_bins_of_the_store()
    {
        var s = await SiteAsync(mongo);
        var h = s.H;
        await h.PostAsync("Receipt", s.Bearing, s.Central, 30, bin: s.A11, unitCost: 240);
        await h.PostAsync("Receipt", s.Bearing, s.Central, 20, bin: s.A12, unitCost: 240);

        var transfer = await CreateAsync(h, StockDocumentKinds.Transfer, new SaveStockDocumentRequest(Type: "Inter-Warehouse Transfer", WarehouseId: s.Central.Id,
            StoreId: s.Spares.Id, ToWarehouseId: s.Plant.Id, ToStoreId: s.PlantStore.Id, Items: [new(s.Bearing.Id, null, 45)]));
        Assert.Equal("ST-000001", transfer.DocumentNumber);
        Assert.Equal(409, (await h.StockDocuments.PostAsync(StockDocumentKinds.Transfer, transfer.Id, Actor, default)).Status);   // needs approval

        Assert.Equal(StockDocumentStatuses.PendingApproval,
            (await h.StockDocuments.SubmitAsync(StockDocumentKinds.Transfer, transfer.Id, Actor, default)).Document!.DocumentStatus);
        Assert.Equal(409, (await h.StockDocuments.UpdateAsync(StockDocumentKinds.Transfer, transfer.Id, new SaveStockDocumentRequest(WarehouseId: s.Central.Id,
            ToWarehouseId: s.Plant.Id), Actor, default)).Status);

        var approved = (await h.StockDocuments.ApproveAsync(StockDocumentKinds.Transfer, transfer.Id, "OK", Actor, default)).Document!;
        Assert.Equal(StockDocumentStatuses.Posted, approved.DocumentStatus);
        Assert.Equal([("BIN-A11", 30d), ("BIN-A12", 15d)], approved.Lines[0].Postings.Select(p => (p.BinCode!, p.Quantity)));
        Assert.Equal((0d, 5d, 45d), (await OnHandAsync(s, s.Bearing, s.A11), await OnHandAsync(s, s.Bearing, s.A12), await OnHandAsync(s, s.Bearing, s.B11)));
        Assert.All(StockManagementEndpoints.Workflow(approved), step => Assert.Equal("Done", step.State));
    }

    [Fact]
    public async Task A_physical_count_adjusts_by_the_difference_once_approved()
    {
        var s = await SiteAsync(mongo);
        var h = s.H;
        await h.PostAsync("Receipt", s.Bearing, s.Central, 50, bin: s.A11, unitCost: 240);
        await h.PostAsync("Receipt", s.Oil, s.Central, 4, bin: s.A12, unitCost: 1850);

        var count = await CreateAsync(h, StockDocumentKinds.Adjustment, new SaveStockDocumentRequest(Type: "Physical Count", ReasonCategory: "Physical Count Variance",
            ReferenceNo: "PC-2026-0112", WarehouseId: s.Central.Id, StoreId: s.Spares.Id,
            Items: [new(s.Bearing.Id, null, null, CountedQty: 47), new(s.Oil.Id, null, null, CountedQty: 5)]));
        Assert.Equal("ADJ-000001", count.DocumentNumber);

        var view = await StockManagementEndpoints.ResponseAsync(count, h.StockDocuments, default);
        Assert.Equal([(50d, -3d, 47d), (4d, 1d, 5d)], view.Items.Select(l => (l.SystemQty!.Value, l.Quantity, l.AdjustedQty!.Value)));
        Assert.Equal((1850d, -720d, 1130d), (view.Summary.IncreaseValue, view.Summary.DecreaseValue, view.Summary.NetValueChange));
        Assert.Equal(["Created (Initiator)", "Pending (Manager)", "Approved (Inventory)"], view.Workflow.Select(w => w.Name));

        await h.StockDocuments.SubmitAsync(StockDocumentKinds.Adjustment, count.Id, Actor, default);
        var rejected = (await h.StockDocuments.RejectAsync(StockDocumentKinds.Adjustment, count.Id, "Recount bay A", Actor, default)).Document!;
        Assert.Equal(StockDocumentStatuses.Rejected, rejected.DocumentStatus);

        // The screen rejects without asking for a reason.
        await h.StockDocuments.SubmitAsync(StockDocumentKinds.Adjustment, count.Id, Actor, default);
        Assert.Null((await h.StockDocuments.RejectAsync(StockDocumentKinds.Adjustment, count.Id, null, Actor, default)).Problem);

        await h.StockDocuments.SubmitAsync(StockDocumentKinds.Adjustment, count.Id, Actor, default);
        var posted = (await h.StockDocuments.ApproveAsync(StockDocumentKinds.Adjustment, count.Id, null, Actor, default)).Document!;
        Assert.Equal(StockDocumentStatuses.Posted, posted.DocumentStatus);
        Assert.Equal((47d, 5d), (await OnHandAsync(s, s.Bearing, s.A11), await OnHandAsync(s, s.Oil, s.A12)));
        var types = await h.Transactions.FindAsync(Builders<StockTransaction>.Filter.Eq(x => x.ReferenceId, count.Id));
        Assert.Equal([StockTransactionTypes.AdjustmentIn, StockTransactionTypes.AdjustmentOut], types.Select(t => t.TransactionType).Order());
        Assert.All(types, t => Assert.Equal("Physical Count Variance", t.Reason));
    }

    [Fact]
    public async Task A_reservation_holds_stock_once_approved_then_is_issued_or_released()
    {
        var s = await SiteAsync(mongo);
        var h = s.H;
        await h.PostAsync("Receipt", s.Bearing, s.Central, 20, bin: s.A11, unitCost: 240);
        var from = DateTime.UtcNow.Date.AddDays(1);

        SaveStockDocumentRequest Form(double qty) => new(Type: "Work Order", RequestedBy: "Kabir Shah", Department: "Maintenance", Project: "WO-0001",
            RequiredFrom: from, RequiredTo: from.AddDays(9), WarehouseId: s.Central.Id, StoreId: s.Spares.Id, Remarks: "Pump overhaul", Items: [new(s.Bearing.Id, null, qty)]);

        var first = await CreateAsync(h, StockDocumentKinds.Reservation, Form(8));
        Assert.Equal("RSV-000001", first.DocumentNumber);
        await h.StockDocuments.SubmitAsync(StockDocumentKinds.Reservation, first.Id, Actor, default);
        var reserved = (await h.StockDocuments.ApproveAsync(StockDocumentKinds.Reservation, first.Id, null, Actor, default)).Document!;
        Assert.Equal(StockDocumentStatuses.Reserved, reserved.DocumentStatus);
        Assert.Equal(12, ValueOf<StockAvailabilityResponse>(await StockManagementEndpoints.AvailabilityAsync(s.Bearing.Id, s.Central.Id, null, null, null, h.Items,
            h.Balances, h.Bins, h.Insights, Actor, default)).Available);
        Assert.Equal("Current", StockManagementEndpoints.Workflow(reserved)[2].State);

        var calendar = ValueOf<AvailabilityCalendar>(await StockManagementEndpoints.CalendarAsync(s.Bearing.Id, s.Central.Id, null, from.ToString("yyyy-MM"), h.Items,
            h.Balances, h.Bins, h.Reservations, h.Documents, Actor, default));
        var day = calendar.Days.Single(d => d.Date == DateOnly.FromDateTime(from));
        Assert.Equal((8d, 12d, "Reserved"), (day.Reserved, day.Available, day.Status));

        // A second request for more than is left cannot be submitted.
        var second = await CreateAsync(h, StockDocumentKinds.Reservation, Form(15));
        Assert.Equal(409, (await h.StockDocuments.SubmitAsync(StockDocumentKinds.Reservation, second.Id, Actor, default)).Status);

        var issued = (await h.StockDocuments.IssueReservedAsync(first.Id, null, Actor, default)).Document!;
        Assert.Equal(StockDocumentStatuses.Issued, issued.DocumentStatus);
        Assert.Equal(12, await OnHandAsync(s, s.Bearing, s.A11));
        Assert.All(StockManagementEndpoints.Workflow(issued), step => Assert.Equal("Done", step.State));

        var third = await CreateAsync(h, StockDocumentKinds.Reservation, Form(5));
        await h.StockDocuments.SubmitAsync(StockDocumentKinds.Reservation, third.Id, Actor, default);
        await h.StockDocuments.ApproveAsync(StockDocumentKinds.Reservation, third.Id, null, Actor, default);
        Assert.Equal(409, (await h.StockDocuments.DeleteAsync(StockDocumentKinds.Reservation, third.Id, Actor, default)).Status);
        var released = (await h.StockDocuments.ReleaseAsync(third.Id, "Job postponed", Actor, default)).Document!;
        Assert.Equal(StockDocumentStatuses.Released, released.DocumentStatus);
        Assert.Equal(0, (await h.Balances.FindAsync(Builders<StockBalance>.Filter.Eq(x => x.ItemId, s.Bearing.Id))).Sum(b => b.QuantityReserved));
    }
}
