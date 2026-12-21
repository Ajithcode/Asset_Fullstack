using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Endpoints;
using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Tests;

/// <summary>Screen endpoints, called the way the HTTP routes call them.</summary>
[Collection(MongoCollection.Name)]
public sealed class InventoryEndpointTests(MongoFixture mongo)
{
    private static int? StatusOf(IResult result) => result is IStatusCodeHttpResult status ? status.StatusCode : null;

    private static T ValueOf<T>(IResult result) =>
        (T)(result.GetType().GetProperty("Value", BindingFlags.Public | BindingFlags.Instance)?.GetValue(result)
            ?? throw new InvalidOperationException($"{result.GetType().Name} has no value."));

    [Fact]
    public async Task Transactions_list_filters_and_summary_values_standing_entries()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var store = await h.WarehouseAsync("MAIN");
        var item = await h.ItemAsync("GLV-L");
        await h.PostAsync("Receipt", item, store, 10, unitCost: 2);
        var issue = await h.PostAsync("Issue", item, store, 3);
        await h.Ledger.ReverseAsync(issue.Value!.Id, "mistake", InventoryHarness.Actor, default);
        await h.PostAsync("Issue", item, store, 1);

        var issues = ValueOf<PagedResult<StockTransactionResponse>>(await TransactionEndpoints.ListAsync("issue", null, null, null, null, null, null, null, null,
            null, null, null, h.Transactions, InventoryHarness.Actor, default));
        Assert.Equal(2, issues.Total);
        Assert.All(issues.Items, t => Assert.Equal("Out", t.Direction));

        var summary = ValueOf<TransactionSummary>(await TransactionEndpoints.SummaryAsync(null, null, h.Transactions, InventoryHarness.Actor, default));
        Assert.Equal(4, summary.Total);
        Assert.Equal(20, summary.ReceivedValue);
        Assert.Equal(2, summary.IssuedValue);
        Assert.Equal(1, summary.Reversed);

        Assert.Equal(400, StatusOf(await TransactionEndpoints.ListAsync("teleport", null, null, null, null, null, null, null, null, null, null, null, h.Transactions,
            InventoryHarness.Actor, default)));
    }
}
