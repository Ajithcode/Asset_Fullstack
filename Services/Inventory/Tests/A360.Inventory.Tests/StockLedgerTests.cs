using A360.Inventory.Api.Contracts;
using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Tests;

/// <summary>Type labels and stock levels, without a database.</summary>
public sealed class InventoryRuleTests
{
    [Theory]
    [InlineData("GRN", StockTransactionTypes.Receipt)]
    [InlineData("Goods Receipt", StockTransactionTypes.Receipt)]
    [InlineData("adjustment-in", StockTransactionTypes.AdjustmentIn)]
    [InlineData("Adjustment Out", StockTransactionTypes.AdjustmentOut)]
    [InlineData("material consumption", StockTransactionTypes.Consumption)]
    [InlineData("Write-off", StockTransactionTypes.Scrap)]
    [InlineData("teleport", null)]
    public void Transaction_types_are_read_from_codes_and_screen_labels(string text, string? expected) =>
        Assert.Equal(expected, StockTransactionTypes.Of(text));

    [Theory]
    [InlineData(0, StockLevels.OutOfStock)]
    [InlineData(5, StockLevels.LowStock)]
    [InlineData(6, StockLevels.InStock)]
    [InlineData(21, StockLevels.Overstock)]
    public void Stock_level_follows_reorder_level_and_maximum(double onHand, string expected) =>
        Assert.Equal(expected, StockLevels.Of(new InventoryItem { ReorderLevel = 5, MaximumStock = 20 }, onHand));
}

[Collection(MongoCollection.Name)]
public sealed class StockLedgerTests(MongoFixture mongo)
{
    [Fact]
    public async Task Receipts_add_stock_at_moving_average_cost_and_issues_take_it_at_that_cost()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var store = await h.WarehouseAsync("MAIN");
        var bearing = await h.ItemAsync("BRG-6205");

        var first = await h.PostAsync("Receipt", bearing, store, 10, unitCost: 100);
        var second = await h.PostAsync("GRN", bearing, store, 10, unitCost: 200);
        Assert.Equal(201, first.StatusCode);
        Assert.StartsWith($"GRN-{DateTime.UtcNow.Year}-", first.Value!.TransactionNumber);
        Assert.NotEqual(first.Value.TransactionNumber, second.Value!.TransactionNumber);

        var balance = await h.BalanceAsync(bearing, store);
        Assert.Equal(20, balance!.QuantityOnHand);
        Assert.Equal(150, balance.AverageCost, 6);

        var issue = await h.PostAsync("Issue", bearing, store, 4);
        Assert.Equal(201, issue.StatusCode);
        Assert.Equal(150, issue.Value!.UnitCost, 6);
        Assert.Equal(600, issue.Value.TotalCost, 6);
        Assert.Equal(16, issue.Value.BalanceAfter);
    }

    [Fact]
    public async Task Stock_never_goes_negative()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var store = await h.WarehouseAsync("MAIN");
        var filter = await h.ItemAsync("FLT-01");
        await h.PostAsync("Receipt", filter, store, 3, unitCost: 5);

        var result = await h.PostAsync("Issue", filter, store, 5);

        Assert.Equal(409, result.StatusCode);
        Assert.Contains("3 EA available", result.Error);
        Assert.Equal(3, (await h.BalanceAsync(filter, store))!.QuantityOnHand);
        Assert.Equal(1, await h.Transactions.CountAsync(MongoDB.Driver.Builders<StockTransaction>.Filter.Empty));

        // The refused issue took no number.
        var issue = await h.PostAsync("Issue", filter, store, 2);
        Assert.Equal($"ISS-{DateTime.UtcNow.Year}-00001", issue.Value!.TransactionNumber);
    }

    [Fact]
    public async Task Concurrent_issues_cannot_both_take_the_last_units()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var store = await h.WarehouseAsync("MAIN");
        var belt = await h.ItemAsync("BELT-A42");
        await h.PostAsync("Receipt", belt, store, 10, unitCost: 1);

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => h.PostAsync("Issue", belt, store, 3)));

        Assert.Equal(3, results.Count(r => r.StatusCode == 201));
        Assert.Equal(1, (await h.BalanceAsync(belt, store))!.QuantityOnHand);
    }

    [Fact]
    public async Task A_transfer_moves_stock_and_its_cost_between_warehouses_and_bins()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var main = await h.WarehouseAsync("MAIN");
        var site = await h.WarehouseAsync("SITE");
        var shelf = await h.BinAsync(site, "A-01");
        var valve = await h.ItemAsync("VLV-2IN");
        await h.PostAsync("Receipt", valve, main, 10, unitCost: 40);

        var transfer = await h.PostAsync("Transfer", valve, main, 4, to: site, toBin: shelf);

        Assert.Equal(201, transfer.StatusCode);
        Assert.Equal("SITE", transfer.Value!.ToWarehouseCode);
        Assert.Equal("A-01", transfer.Value.ToBinCode);
        Assert.Equal(6, (await h.BalanceAsync(valve, main))!.QuantityOnHand);
        var arrived = await h.BalanceAsync(valve, site, shelf);
        Assert.Equal(4, arrived!.QuantityOnHand);
        Assert.Equal(40, arrived.AverageCost, 6);

        var same = await h.PostAsync("Transfer", valve, main, 1, to: main);
        Assert.Equal(400, same.StatusCode);
    }

    [Fact]
    public async Task Reversing_an_entry_undoes_it_once()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var store = await h.WarehouseAsync("MAIN");
        var site = await h.WarehouseAsync("SITE");
        var oil = await h.ItemAsync("OIL-15W40");
        await h.PostAsync("Receipt", oil, store, 20, unitCost: 8);
        var issue = await h.PostAsync("Issue", oil, store, 5);
        var transfer = await h.PostAsync("Transfer", oil, store, 5, to: site);

        Assert.Equal(400, (await h.Ledger.ReverseAsync(issue.Value!.Id, " ", InventoryHarness.Actor, default)).StatusCode);

        var reversal = await h.Ledger.ReverseAsync(issue.Value.Id, "Issued to wrong work order", InventoryHarness.Actor, default);
        Assert.Equal(201, reversal.StatusCode);
        Assert.Equal(StockTransactionTypes.Reversal, reversal.Value!.TransactionType);
        Assert.StartsWith("REV-", reversal.Value.TransactionNumber);
        Assert.Equal(StockTransactionStatuses.Reversed, (await h.Transactions.GetByIdAsync(issue.Value.Id))!.Status);
        Assert.Equal(15, (await h.BalanceAsync(oil, store))!.QuantityOnHand);

        Assert.Equal(409, (await h.Ledger.ReverseAsync(issue.Value.Id, "again", InventoryHarness.Actor, default)).StatusCode);
        Assert.Equal(409, (await h.Ledger.ReverseAsync(reversal.Value.Id, "reverse the reversal", InventoryHarness.Actor, default)).StatusCode);

        Assert.Equal(201, (await h.Ledger.ReverseAsync(transfer.Value!.Id, "Not sent", InventoryHarness.Actor, default)).StatusCode);
        Assert.Equal(20, (await h.BalanceAsync(oil, store))!.QuantityOnHand);
        Assert.Equal(0, (await h.BalanceAsync(oil, site))!.QuantityOnHand);
    }

    [Fact]
    public async Task A_receipt_whose_stock_was_already_issued_cannot_be_reversed()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var store = await h.WarehouseAsync("MAIN");
        var seal = await h.ItemAsync("SEAL-30");
        var receipt = await h.PostAsync("Receipt", seal, store, 5, unitCost: 2);
        await h.PostAsync("Issue", seal, store, 4);

        var result = await h.Ledger.ReverseAsync(receipt.Value!.Id, "Wrong supplier", InventoryHarness.Actor, default);

        Assert.Equal(409, result.StatusCode);
        Assert.Equal(StockTransactionStatuses.Posted, (await h.Transactions.GetByIdAsync(receipt.Value.Id))!.Status);
    }

    [Fact]
    public async Task The_same_external_posting_is_counted_once()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var store = await h.WarehouseAsync("MAIN");
        var resin = await h.ItemAsync("RESIN-X");
        await h.PostAsync("Receipt", resin, store, 50, unitCost: 3);

        var first = await h.PostAsync("Consumption", resin, store, 7, sourceModule: "WIP / Operations", externalReference: "MC-0001");
        var again = await h.PostAsync("Consumption", resin, store, 7, sourceModule: "WIP / Operations", externalReference: "MC-0001");

        Assert.Equal(201, first.StatusCode);
        Assert.True(again.Duplicate);
        Assert.Equal(first.Value!.Id, again.Value!.Id);
        Assert.Equal(43, (await h.BalanceAsync(resin, store))!.QuantityOnHand);
    }

    [Fact]
    public async Task Reserved_stock_is_held_for_its_order_until_issued_or_released()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var store = await h.WarehouseAsync("MAIN");
        var motor = await h.ItemAsync("MTR-5KW", unitCost: 900);
        await h.PostAsync("Receipt", motor, store, 5);

        var reservation = await h.Ledger.ReserveAsync(new CreateReservationRequest(motor.Id, null, store.Id, null, null, null, null, 4,
            "Work Order", "wo-1", "WO-2026-001", "Maintenance", "WO-2026-001/MTR", DateTime.UtcNow.AddDays(2), null, null, null), InventoryHarness.Actor, default);
        Assert.Equal(201, reservation.StatusCode);
        Assert.StartsWith("RSV-", reservation.Value!.ReservationNumber);

        // Only 1 is free now.
        Assert.Equal(409, (await h.PostAsync("Issue", motor, store, 2)).StatusCode);
        Assert.Equal(201, (await h.PostAsync("Issue", motor, store, 1)).StatusCode);

        var issued = await h.Ledger.IssueReservationAsync(reservation.Value.Id, new IssueReservationRequest(3, null, null, null, null), InventoryHarness.Actor, default);
        Assert.Equal(201, issued.StatusCode);
        Assert.Equal(reservation.Value.Id, issued.Value!.ReservationId);
        var partly = await h.Reservations.GetByIdAsync(reservation.Value.Id);
        Assert.Equal(ReservationStatuses.PartiallyIssued, partly!.Status);
        Assert.Equal(1, partly.QuantityOpen);

        Assert.Equal(409, (await h.Ledger.IssueReservationAsync(reservation.Value.Id, new IssueReservationRequest(2, null, null, null, null), InventoryHarness.Actor, default)).StatusCode);

        var released = await h.Ledger.ReleaseAsync(reservation.Value.Id, new ReleaseReservationRequest(null, "Job finished"), InventoryHarness.Actor, default);
        Assert.Equal(ReservationStatuses.Issued, released.Value!.Status);

        var balance = await h.BalanceAsync(motor, store);
        Assert.Equal(1, balance!.QuantityOnHand);
        Assert.Equal(0, balance.QuantityReserved);
    }

    [Fact]
    public async Task Batch_tracked_items_need_a_batch_and_keep_batches_apart()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var store = await h.WarehouseAsync("MAIN");
        var grease = await h.ItemAsync("GRS-EP2", batchTracked: true);

        Assert.Equal(400, (await h.PostAsync("Receipt", grease, store, 5, unitCost: 4)).StatusCode);
        await h.PostAsync("Receipt", grease, store, 5, unitCost: 4, batch: "B-001");
        await h.PostAsync("Receipt", grease, store, 2, unitCost: 4, batch: "B-002");

        Assert.Equal(409, (await h.PostAsync("Issue", grease, store, 3, batch: "B-002")).StatusCode);
        Assert.Equal(201, (await h.PostAsync("Issue", grease, store, 3, batch: "B-001")).StatusCode);
        Assert.Equal(2, (await h.BalanceAsync(grease, store, batch: "B-001"))!.QuantityOnHand);
    }

    [Fact]
    public async Task Inactive_warehouses_take_in_no_stock_and_other_clients_records_are_invisible()
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var closed = await h.WarehouseAsync("OLD", RecordStatuses.Inactive);
        var item = await h.ItemAsync("NUT-M10");
        Assert.Equal(409, (await h.PostAsync("Receipt", item, closed, 1, unitCost: 1)).StatusCode);

        var outsider = new Api.Ledger.InventoryActor("someone", "client-2", null);
        var store = await h.WarehouseAsync("MAIN");
        var result = await h.Ledger.PostAsync(new PostStockTransactionRequest("Receipt", item.Id, null, 1, 1, store.Id, null, null, null, null, null, null, null,
            null, null, null, null, null, null, null, null, null, null, null, null), outsider, default);
        Assert.Equal(404, result.StatusCode);
    }
}
