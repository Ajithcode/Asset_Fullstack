using System.Reflection;
using Microsoft.AspNetCore.Http;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Endpoints;
using A360.Inventory.Api.Ledger;
using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Tests;

/// <summary>Inventory › Integration with WO &amp; WIP.</summary>
[Collection(MongoCollection.Name)]
public sealed class WoWipIntegrationTests(MongoFixture mongo)
{
    private static readonly InventoryActor Actor = InventoryHarness.Actor;

    private static int? StatusOf(IResult result) => result is IStatusCodeHttpResult status ? status.StatusCode : null;

    private static T ValueOf<T>(IResult result) =>
        (T)(result.GetType().GetProperty("Value", BindingFlags.Public | BindingFlags.Instance)?.GetValue(result)
            ?? throw new InvalidOperationException($"{result.GetType().Name} has no value: {StatusOf(result)}"));

    /// <summary>40 V-belts at 380 and 20 coolant cans at 2600, in bins.</summary>
    private static async Task<(InventoryHarness H, InventoryItem Belt, InventoryItem Coolant, Warehouse Wh, StorageBin Bin)> StockedAsync(MongoFixture mongo)
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var belt = await h.ItemAsync("SP-000187");
        var coolant = await h.ItemAsync("CH-000077");
        var wh = await h.WarehouseAsync("WH-01");
        var bin = await h.BinAsync(wh, "A-01-01");
        await h.PostAsync("Receipt", belt, wh, 40, unitCost: 380, bin: bin);
        await h.PostAsync("Receipt", coolant, wh, 20, unitCost: 2600, bin: bin);
        return (h, belt, coolant, wh, bin);
    }

    [Fact]
    public async Task Approving_requests_posts_issues_and_reservations_against_the_job()
    {
        var (h, belt, coolant, wh, bin) = await StockedAsync(mongo);
        var svc = h.Integration;

        var wo = ValueOf<MaterialRequestResponse>(await svc.CreateAsync(new SaveMaterialRequest("WO", "wo-0032", belt.Id, 4, AssetJob: "AST-0007 belt replacement",
            RequestedBy: "Kabir Shah", ExternalReference: "maint-req-1"), Actor, default));
        Assert.Equal(("MR-WO-0001", "WO-0032", 1520d, "Pending"), (wo.RequestNumber, wo.ReferenceNo, wo.Value, wo.Status));
        Assert.Equal(200, StatusOf(await svc.CreateAsync(new SaveMaterialRequest("WO", "WO-0032", belt.Id, 4, ExternalReference: "maint-req-1"), Actor, default)));

        var wip = ValueOf<MaterialRequestResponse>(await svc.CreateAsync(new SaveMaterialRequest("WIP", "WIP-000352", coolant.Id, 3, "Reservation", Stage: "Stage 2",
            WorkCell: "Line 3 – Assembly"), Actor, default));
        Assert.Equal(("MR-WIP-0001", "Stage 2 · Line 3 – Assembly"), (wip.RequestNumber, wip.StageWorkCell));
        var tooMuch = ValueOf<MaterialRequestResponse>(await svc.CreateAsync(new SaveMaterialRequest("WO", "WO-0035", belt.Id, 500), Actor, default));

        // Approve: an Issue against WO-0032 from the bin; a Reservation for the WIP job.
        var issued = ValueOf<MaterialRequestResponse>(await svc.ApproveAsync(wo.Id, new DecideMaterialRequest(null), Actor, default));
        Assert.Equal(("Approved", bin.Id), (issued.Status, issued.BinId));
        Assert.Equal(36, (await h.BalanceAsync(belt, wh, bin))!.QuantityOnHand);
        var reserved = ValueOf<MaterialRequestResponse>(await svc.ApproveAsync(wip.Id, new DecideMaterialRequest(null), Actor, default));
        Assert.NotNull(reserved.ReservationNumber);
        Assert.Equal(3, (await h.BalanceAsync(coolant, wh, bin))!.QuantityReserved);

        // Short stock: the ledger refuses and the request stays Pending.
        Assert.Equal(409, StatusOf(await svc.ApproveAsync(tooMuch.Id, new DecideMaterialRequest(null), Actor, default)));
        Assert.Equal(400, StatusOf(await svc.RejectAsync(tooMuch.Id, new DecideMaterialRequest(null), Actor, default)));
        Assert.Equal("Rejected", ValueOf<MaterialRequestResponse>(await svc.RejectAsync(tooMuch.Id, new DecideMaterialRequest("Not in stock"), Actor, default)).Status);

        Assert.Equal(409, StatusOf(await svc.DeleteAsync(wo.Id, Actor, default)));
        Assert.Equal(409, StatusOf(await svc.UpdateAsync(wo.Id, new SaveMaterialRequest("WO", "WO-0032", belt.Id, 5), Actor, default)));

        // The reservation is later issued to the job.
        await svc.IssueReservedAsync(wip.Id, new IssueMaterialRequest(null, "Line 3 – Assembly"), Actor, default);
        Assert.Equal((17d, 0d), ((await h.BalanceAsync(coolant, wh, bin))!.QuantityOnHand, (await h.BalanceAsync(coolant, wh, bin))!.QuantityReserved));

        var wipList = ValueOf<PagedResult<MaterialRequestResponse>>(await WoWipIntegrationEndpoints.ListRequestsAsync("WIP", null, null, null, null, svc, Actor, default));
        Assert.Equal("MR-WIP-0001", Assert.Single(wipList.Items).RequestNumber);
        var summary = await svc.SummaryAsync(Actor, default);
        Assert.Equal((0, 0), (summary.PendingWoRequests, summary.PendingWipRequests));
    }

    [Fact]
    public async Task Direct_postings_show_in_transactions_and_consumption_history()
    {
        var (h, belt, coolant, wh, bin) = await StockedAsync(mongo);
        var svc = h.Integration;

        var consumed = ValueOf<IntegrationTransactionRow>(await svc.PostAsync(new PostIntegrationTransaction("WIP", "WIP-000331", "Consumption", coolant.Id, 2,
            PostedBy: "Cell 1 – Machining", ExternalReference: "wip-line-1"), Actor, default));
        Assert.Equal(("Consumption", "Completed", 5200d, "Cell 1 – Machining"), (consumed.TransactionType, consumed.Status, consumed.Total, consumed.PostedBy));
        Assert.Equal(200, StatusOf(await svc.PostAsync(new PostIntegrationTransaction("WIP", "WIP-000331", "Consumption", coolant.Id, 2,
            ExternalReference: "wip-line-1"), Actor, default)));

        await svc.PostAsync(new PostIntegrationTransaction("WO", "WO-0014", "consumption", belt.Id, 1, PostedBy: "Vikram Joshi"), Actor, default);
        await svc.PostAsync(new PostIntegrationTransaction("WO", "WO-0008", "Issue", belt.Id, 3), Actor, default);
        // Unused material back to where it was issued from.
        var returned = ValueOf<IntegrationTransactionRow>(await svc.PostAsync(new PostIntegrationTransaction("WO", "WO-0008", "Return (Unused)", belt.Id, 2), Actor,
            default));
        Assert.Equal(("Return (Unused)", "Returned", "WH-01 / A-01-01"), (returned.TransactionType, returned.Status, returned.Location));
        Assert.Equal(400, StatusOf(await svc.PostAsync(new PostIntegrationTransaction("WO", "WO-9999", "Return", belt.Id, 1), Actor, default)));

        // A plain receipt (no WO / WIP reference) is not an integration transaction.
        var page = ValueOf<IntegrationTransactionPage>(await WoWipIntegrationEndpoints.TransactionsAsync(null, null, null, DateTime.UtcNow.AddDays(-1), DateTime.UtcNow,
            null, null, null, svc, Actor, default));
        Assert.Equal(4, page.Total);
        Assert.Equal(5200 + 380 + 1140 + 760, page.TotalValue);
        var wipOnly = ValueOf<IntegrationTransactionPage>(await WoWipIntegrationEndpoints.TransactionsAsync(null, "WIP", null, null, null, null, null, null, svc, Actor,
            default));
        Assert.Equal("WIP-000331", Assert.Single(wipOnly.Items).ReferenceNo);

        var history = await svc.ConsumptionAsync(Actor, null, null, null, null, null, null, default);
        Assert.Equal((5580d, 380d, 5200d, 2), (history.TotalConsumption, history.AgainstWorkOrders, history.AgainstWip, history.Items.Count));
    }
}
