using System.Reflection;
using Microsoft.AspNetCore.Http;
using MongoDB.Driver;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Endpoints;
using A360.Inventory.Api.Ledger;
using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Tests;

/// <summary>Inventory › Batch / Lot / Serial Number.</summary>
[Collection(MongoCollection.Name)]
public sealed class BatchSerialTests(MongoFixture mongo)
{
    private static readonly InventoryActor Actor = InventoryHarness.Actor;

    private static int? StatusOf(IResult result) => result is IStatusCodeHttpResult status ? status.StatusCode : null;

    private static T ValueOf<T>(IResult result) =>
        (T)(result.GetType().GetProperty("Value", BindingFlags.Public | BindingFlags.Instance)?.GetValue(result)
            ?? throw new InvalidOperationException($"{result.GetType().Name} has no value: {StatusOf(result)}"));

    private static async Task<(InventoryHarness H, InventoryItem Item, Warehouse Wh, StorageBin Bin)> SetupAsync(MongoFixture mongo, string tracking)
    {
        var h = await InventoryHarness.CreateAsync(mongo);
        var item = await h.ItemAsync("SP-000184");
        var wh = await h.WarehouseAsync("WH-01");
        var bin = await h.BinAsync(wh, "BIN-A11");
        Assert.Equal(200, StatusOf(await BatchSerialEndpoints.SetTrackingAsync(item.Id, new ItemTrackingRequest(tracking, "BB6205"), h.Items, h.Balances, h.Batches, Actor,
            h.Log, default)));
        return (h, (await h.Items.GetByIdAsync(item.Id))!, wh, bin);
    }

    private static SaveBatchRequest Batch(string itemId, string? number, double received, double available, DateTime? expiry = null, Warehouse? wh = null,
        StorageBin? bin = null) =>
        new(itemId, number, new DateTime(2026, 10, 9), expiry ?? new DateTime(2028, 10, 9), received, available, "Apex Industrial Supplies", "PO-004392",
            WarehouseId: wh?.Id, BinId: bin?.Id);

    private static Task<IResult> CreateBatchAsync(InventoryHarness h, SaveBatchRequest form) =>
        BatchSerialEndpoints.CreateBatchAsync(form, h.Items, h.Batches, h.Serials, h.Balances, h.Transactions, h.Warehouses, h.Bins, h.Preferences, Actor, h.Log, default);

    private static async Task<List<BatchResponse>> BatchesAsync(InventoryHarness h, string itemId, string? expiry = null, string? status = null) =>
        ValueOf<PagedResult<BatchResponse>>(await BatchSerialEndpoints.ListBatchesAsync(itemId, null, expiry, status, null, null, h.Batches, h.Serials, h.Balances,
            h.Transactions, h.Preferences, Actor, default)).Items.ToList();

    [Fact]
    public async Task A_serial_tracked_batch_generates_a_serial_per_unit()
    {
        var (h, item, wh, bin) = await SetupAsync(mongo, "Batch / Lot / Serial");
        var options = ValueOf<BatchSerialFormOptions>(await BatchSerialEndpoints.FormOptionsAsync(item.Id, null, h.Items, h.Batches, h.Serials, h.Warehouses, h.Bins,
            Actor, default));
        Assert.Equal(($"LOT-{DateTime.UtcNow.Year}-001", "BB6205"), (options.NextBatchNo, options.SerialPrefix));
        Assert.Contains(options.Locations, l => l.Label == "WH-01 / BIN-A11");

        // In-stock units need a place to be.
        Assert.Equal(400, StatusOf(await CreateBatchAsync(h, Batch(item.Id, "LOT-2026-001", 100, 80))));
        var batch = ValueOf<BatchResponse>(await CreateBatchAsync(h, Batch(item.Id, "lot-2026-001", 100, 80, wh: wh, bin: bin)));
        Assert.Equal(("LOT-2026-001", 100, 80, 80, false), (batch.BatchNo, batch.SerialCount, batch.SerialsInStock, batch.AvailableQty, batch.FromLedger));

        var serials = ValueOf<PagedResult<SerialResponse>>(await BatchSerialEndpoints.ListSerialsAsync(item.Id, batch.Id, "In Stock", null, null, 1, 5, h.Serials, Actor,
            default));
        Assert.Equal(80, serials.Total);
        Assert.Equal(("BB6205-001-0001", "WH-01 / BIN-A11"), (serials.Items[0].SerialNumber, serials.Items[0].Location));

        // One unit more than the batch holds adds to its quantities, until the ledger has entries for the batch.
        Task<IResult> Extra(string number) => BatchSerialEndpoints.CreateSerialAsync(new SaveSerialRequest(batch.Id, number, null, wh.Id, bin.Id, null,
            new DateTime(2028, 10, 9)), h.Items, h.Batches, h.Serials, h.Warehouses, h.Bins, h.Transactions, Actor, h.Log, default);
        Assert.Equal(201, StatusOf(await Extra("BB6205-001-0101")));
        Assert.Equal((101d, 81d), (Assert.Single(await BatchesAsync(h, item.Id)).ReceivedQty, Assert.Single(await BatchesAsync(h, item.Id)).AvailableQty));
        await h.PostAsync("Receipt", (await h.Items.GetByIdAsync(item.Id, default))!, wh, 5, bin: bin, unitCost: 10, batch: "LOT-2026-001");
        Assert.Equal(409, StatusOf(await Extra("BB6205-001-0102")));
        Assert.Equal(409, StatusOf(await CreateBatchAsync(h, Batch(item.Id, "LOT-2026-001", 1, 1, wh: wh))));
        Assert.Equal(409, StatusOf(await BatchSerialEndpoints.UpdateBatchAsync(batch.Id, Batch(item.Id, "LOT-2026-001", 50, 40), h.Batches, h.Serials, h.Balances,
            h.Transactions, h.Preferences, Actor, h.Log, default)));
    }

    [Fact]
    public async Task Serials_are_registered_moved_and_traced()
    {
        var (h, item, wh, bin) = await SetupAsync(mongo, "serial");
        var batch = ValueOf<BatchResponse>(await CreateBatchAsync(h, Batch(item.Id, "LOT-2026-002", 3, 3) with { GenerateSerials = false }));

        var next = ValueOf<BatchSerialFormOptions>(await BatchSerialEndpoints.FormOptionsAsync(null, batch.Id, h.Items, h.Batches, h.Serials, h.Warehouses, h.Bins, Actor,
            default)).NextSerialNumber;
        Assert.Equal("BB6205-002-0001", next);

        var form = new SaveSerialRequest(batch.Id, next, "In Stock", $"{wh.Id}|{bin.Id}", null, null, new DateTime(2028, 10, 9));
        var serial = ValueOf<SerialResponse>(await BatchSerialEndpoints.CreateSerialAsync(form, h.Items, h.Batches, h.Serials, h.Warehouses, h.Bins, h.Transactions, Actor, h.Log,
            default));
        Assert.Equal(("WH-01 / BIN-A11", "Under Warranty"), (serial.Location, serial.WarrantyState));
        Assert.Equal(409, StatusOf(await BatchSerialEndpoints.CreateSerialAsync(form, h.Items, h.Batches, h.Serials, h.Warehouses, h.Bins, h.Transactions, Actor, h.Log, default)));
        Assert.Equal(400, StatusOf(await BatchSerialEndpoints.CreateSerialAsync(form with { SerialNumber = "X-1", WarehouseId = null }, h.Items, h.Batches, h.Serials,
            h.Warehouses, h.Bins, h.Transactions, Actor, h.Log, default)));

        var installed = ValueOf<SerialResponse>(await BatchSerialEndpoints.UpdateSerialAsync(serial.Id, form with { Status = "Installed", WarehouseId = null,
            LinkedTo = "wo-000123" }, h.Serials, h.Warehouses, h.Bins, Actor, h.Log, default));
        Assert.Equal(("Installed", "WO-000123", null as string), (installed.Status, installed.LinkedTo, installed.Location));
        Assert.Equal(["Registered", "Status: Installed"], installed.History.Select(e => e.Action));
        Assert.Equal(409, StatusOf(await BatchSerialEndpoints.DeleteSerialAsync(serial.Id, h.Serials, Actor, h.Log, default)));
        Assert.Equal(409, StatusOf(await BatchSerialEndpoints.DeleteBatchAsync(batch.Id, h.Batches, h.Serials, h.Balances, h.Transactions, Actor, h.Log, default)));

        var trace = ValueOf<List<TraceEvent>>(await BatchSerialEndpoints.TraceabilityAsync(null, null, serial.Id, null, h.Batches, h.Serials, h.Transactions, Actor,
            default));
        Assert.Equal(["Serial Status: Installed", "Serial Registered", "Batch created"], trace.Select(e => e.Event));
    }

    [Fact]
    public async Task The_ledger_takes_over_a_batchs_quantities_and_expiry_drives_status()
    {
        var (h, item, wh, _) = await SetupAsync(mongo, "Batch / Lot");
        var batch = ValueOf<BatchResponse>(await CreateBatchAsync(h, Batch(item.Id, null, 100, 80)));
        Assert.Equal($"LOT-{DateTime.UtcNow.Year}-001", batch.BatchNo);
        await CreateBatchAsync(h, Batch(item.Id, "LOT-OLD", 10, 10, expiry: DateTime.UtcNow.Date.AddDays(-1)));
        await CreateBatchAsync(h, Batch(item.Id, "LOT-SOON", 10, 10, expiry: DateTime.UtcNow.Date.AddDays(10)));

        await h.PostAsync("Receipt", item, wh, 60, unitCost: 240, batch: batch.BatchNo);
        await h.PostAsync("Issue", item, wh, 15, batch: batch.BatchNo);
        var rows = await BatchesAsync(h, item.Id);
        var ledgerBatch = rows.Single(b => b.Id == batch.Id);
        Assert.Equal((true, 60d, 45d), (ledgerBatch.FromLedger, ledgerBatch.ReceivedQty, ledgerBatch.AvailableQty));
        Assert.Equal("LOT-OLD", Assert.Single(await BatchesAsync(h, item.Id, expiry: "Expired")).BatchNo);
        Assert.Equal("LOT-SOON", Assert.Single(await BatchesAsync(h, item.Id, expiry: "expiring soon")).BatchNo);
        Assert.Equal(BatchStatuses.Expired, rows.Single(b => b.BatchNo == "LOT-OLD").Status);

        // Used by the ledger: kept, and its number is fixed; batch tracking can no longer be switched off.
        Assert.Equal(409, StatusOf(await BatchSerialEndpoints.DeleteBatchAsync(batch.Id, h.Batches, h.Serials, h.Balances, h.Transactions, Actor, h.Log, default)));
        Assert.Equal(409, StatusOf(await BatchSerialEndpoints.UpdateBatchAsync(batch.Id, Batch(item.Id, "LOT-RENAMED", 100, 80), h.Batches, h.Serials, h.Balances,
            h.Transactions, h.Preferences, Actor, h.Log, default)));
        Assert.Equal(409, StatusOf(await BatchSerialEndpoints.SetTrackingAsync(item.Id, new ItemTrackingRequest("None", null), h.Items, h.Balances, h.Batches, Actor,
            h.Log, default)));
        var old = rows.Single(b => b.BatchNo == "LOT-OLD");
        Assert.Equal(204, StatusOf(await BatchSerialEndpoints.DeleteBatchAsync(old.Id, h.Batches, h.Serials, h.Balances, h.Transactions, Actor, h.Log, default)));

        var trace = ValueOf<List<TraceEvent>>(await BatchSerialEndpoints.TraceabilityAsync(null, batch.Id, null, null, h.Batches, h.Serials, h.Transactions, Actor,
            default));
        Assert.Equal(["Batch created", "Issue", "Receipt"], trace.Select(e => e.Event).Order());

        // An item that is not batch tracked gets no batches.
        var plain = await h.ItemAsync("CS-1");
        Assert.Equal(409, StatusOf(await CreateBatchAsync(h, Batch(plain.Id, null, 1, 1))));
    }
}
