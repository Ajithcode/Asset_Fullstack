using System.Text.RegularExpressions;
using MongoDB.Driver;
using A360.Domain.Entities;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Ledger;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;
using A360.Repository.Activity;
using static A360.Inventory.Api.Endpoints.EndpointSupport;

namespace A360.Inventory.Api.Endpoints;

/// <summary>
/// Inventory › Batch / Lot / Serial Number: an item's batches (LOT-2026-001) with dates, supplier and PO, its serial
/// numbers (BB6205-001-0101) with status, location, link and warranty, and the History &amp; Traceability of both.
/// Quantities come from the stock ledger once it has entries for a batch.
/// </summary>
public static class BatchSerialEndpoints
{
    public const string Root = "/api/inventory/batch-lot-serial";
    private const int MaxGeneratedSerials = 10_000;
    private static readonly string[] Inbound = [StockTransactionTypes.Receipt, StockTransactionTypes.Return, StockTransactionTypes.AdjustmentIn];

    public static IEndpointRouteBuilder MapBatchSerialEndpoints(this IEndpointRouteBuilder routes)
    {
        var root = routes.MapGroup(Root).WithTags("Inventory · Batch / Lot / Serial Number");
        root.MapGet("/item-info", ItemInfoAsync).WithName("BatchSerialItemInfo");
        root.MapPut("/items/{itemId}/tracking", SetTrackingAsync).WithName("SetItemTracking");
        root.MapGet("/summary", SummaryAsync).WithName("BatchSerialSummary");
        root.MapGet("/form-options", FormOptionsAsync).WithName("BatchSerialFormOptions");
        root.MapGet("/traceability/summary", TraceabilitySummaryAsync).WithName("BatchSerialTraceabilitySummary");
        root.MapGet("/traceability", TraceabilityAsync).WithName("BatchSerialTraceability");

        root.MapGet("/batches", ListBatchesAsync).WithName("ListItemBatches");
        root.MapGet("/batches/{id}", GetBatchAsync).WithName("GetItemBatch");
        root.MapPost("/batches", CreateBatchAsync).WithName("CreateItemBatch");
        root.MapPut("/batches/{id}", UpdateBatchAsync).WithName("UpdateItemBatch");
        root.MapDelete("/batches/{id}", DeleteBatchAsync).WithName("DeleteItemBatch");

        root.MapGet("/serials", ListSerialsAsync).WithName("ListItemSerials");
        root.MapGet("/serials/{id}", GetSerialAsync).WithName("GetItemSerial");
        root.MapPost("/serials", CreateSerialAsync).WithName("RegisterItemSerial");
        root.MapPut("/serials/warranty", SetWarrantyAsync).WithName("SetItemSerialWarranty");
        root.MapPut("/serials/{id}", UpdateSerialAsync).WithName("UpdateItemSerial");
        root.MapDelete("/serials/{id}", DeleteSerialAsync).WithName("DeleteItemSerial");
        return routes;
    }

    // ================================================================ item panel and settings

    public static async Task<IResult> ItemInfoAsync(string? itemId, IInventoryItemRepository items, IItemBatchRepository batches, IItemSerialRepository serials,
        IStockBalanceRepository balances, InventoryActor actor, CancellationToken ct)
    {
        var item = await ItemAsync(itemId, items, actor, ct);
        if (item is null) return NotFound("Item");
        var onHand = (await balances.FindAsync(Builders<StockBalance>.Filter.Eq(x => x.ItemId, item.Id), cancellationToken: ct)).Sum(b => b.QuantityOnHand);
        return Results.Ok(new TrackedItemInfo(item.Id, item.ItemCode, item.ItemName, item.Description, item.Category, item.Uom, TrackingMethods.Of(item), PrefixOf(item),
            (int)await batches.CountAsync(Builders<ItemBatch>.Filter.Eq(x => x.ItemId, item.Id), ct),
            (int)await serials.CountAsync(Builders<ItemSerial>.Filter.Eq(x => x.ItemId, item.Id), ct), onHand));
    }

    /// <summary>
    /// Settings: Tracking Method (None, Batch / Lot, Batch / Lot / Serial, Serial Only) and serial prefix. Batch tracking cannot be
    /// switched once the item has stock, since the ledger keys its stock by batch.
    /// </summary>
    public static async Task<IResult> SetTrackingAsync(string itemId, ItemTrackingRequest request, IInventoryItemRepository items, IStockBalanceRepository balances,
        IItemBatchRepository batches, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var item = await ItemAsync(itemId, items, actor, ct);
        if (item is null) return NotFound("Item");

        var method = Text.Clean(request.TrackingMethod) is null ? TrackingMethods.Of(item) : TrackingMethods.Parse(request.TrackingMethod);
        if (method is null) return Invalid(new() { ["TrackingMethod"] = [$"Tracking Method must be one of: {string.Join(", ", TrackingMethods.All)}."] });
        if (Text.Clean(request.SerialPrefix) is { } prefix && !Regex.IsMatch(prefix, "^[A-Za-z0-9-]{1,20}$"))
        {
            return Invalid(new() { ["SerialPrefix"] = ["Serial prefix: up to 20 letters, digits or dashes."] });
        }

        // Serial Only keeps batches as the records its serials belong to, but the ledger does not ask for a batch number.
        var batchTracked = method is TrackingMethods.Batch or TrackingMethods.BatchAndSerial;
        if (batchTracked != item.BatchTracked)
        {
            if (await balances.CountAsync(Builders<StockBalance>.Filter.Eq(x => x.ItemId, item.Id), ct) > 0)
            {
                return Problem(409, $"Item {item.ItemCode} has stock history; batch tracking cannot be switched. Serial Only is still possible.");
            }
        }

        if (method == TrackingMethods.None && TrackingMethods.Of(item) != TrackingMethods.None
            && await batches.CountAsync(Builders<ItemBatch>.Filter.Eq(x => x.ItemId, item.Id), ct) > 0)
        {
            return Problem(409, $"Item {item.ItemCode} has batches; delete them before switching tracking off.");
        }

        if (Text.Clean(request.Uom) is { } unit && !Text.Is(unit, item.Uom))
        {
            if (await balances.CountAsync(Builders<StockBalance>.Filter.Eq(x => x.ItemId, item.Id), ct) > 0)
            {
                return Problem(409, $"Item {item.ItemCode} has stock history; its unit of measure cannot change.");
            }

            item.Uom = unit;
        }

        item.Category = Text.Clean(request.Category) ?? item.Category;
        item.BatchTracked = batchTracked;
        item.SerialTracked = method is TrackingMethods.BatchAndSerial or TrackingMethods.SerialOnly;
        item.SerialPrefix = Text.Clean(request.SerialPrefix)?.ToUpperInvariant() ?? item.SerialPrefix;
        item.UpdatedBy = actor.UserName;
        item.UpdatedAt = DateTime.UtcNow;
        await items.UpdateAsync(item.Id, item, ct);
        await log.LogDetailedAsync("InventoryItem", item.Id, item.ItemCode, EventAction.Updated, $"Tracking: {method}", ct);
        return Results.Ok(new { itemId = item.Id, trackingMethod = method, serialPrefix = PrefixOf(item) });
    }

    public static async Task<IResult> SummaryAsync(string? itemId, IItemBatchRepository batches, IItemSerialRepository serials, IStockBalanceRepository balances,
        IStockTransactionRepository transactions, InventoryPreferences preferences, InventoryActor actor, CancellationToken ct)
    {
        var rows = await BatchViewsAsync(batches, serials, balances, transactions, await MonthsAsync(preferences, actor, ct), actor, itemId, ct);
        var serialFilter = actor.Filter<ItemSerial>();
        if (Text.Clean(itemId) is { } id) serialFilter &= Builders<ItemSerial>.Filter.Eq(x => x.ItemId, id);
        var serialRows = await serials.FindAsync(serialFilter, cancellationToken: ct);
        return Results.Ok(new BatchSerialSummary(rows.Count, serialRows.Count, rows.Count(r => r.ExpiryState == "Expired"), rows.Count(r => r.ExpiryState == "Expiring Soon"),
            rows.Count(r => r.Status == BatchStatuses.Quarantine), SerialStatuses.All.ToDictionary(s => s, s => serialRows.Count(x => x.SerialStatus == s)),
            rows.Sum(r => r.ReceivedQty), rows.Sum(r => r.AvailableQty), rows.Sum(r => r.Reserved),
            rows.Sum(r => Math.Max(0, r.ReceivedQty - r.AvailableQty - r.Reserved))));
    }

    /// <param name="itemId">The item on the screen: its batches and serial prefix.</param>
    /// <param name="batchId">The batch on the Register Serial form: suggests its next serial number.</param>
    public static async Task<IResult> FormOptionsAsync(string? itemId, string? batchId, IInventoryItemRepository items, IItemBatchRepository batches,
        IItemSerialRepository serials, IWarehouseRepository warehouses, IStorageBinRepository bins, InventoryActor actor, CancellationToken ct)
    {
        var allBatches = await batches.FindAsync(actor.Filter<ItemBatch>(), cancellationToken: ct);
        var item = await ItemAsync(itemId, items, actor, ct);
        var batch = Text.Clean(batchId) is { } bid ? allBatches.FirstOrDefault(b => b.Id == bid) : null;
        item ??= batch is null ? null : await items.GetByIdAsync(batch.ItemId, ct);

        string? nextSerial = null;
        if (batch is not null && item is not null)
        {
            var used = await serials.FindAsync(Builders<ItemSerial>.Filter.Eq(x => x.BatchId, batch.Id), cancellationToken: ct);
            nextSerial = SerialNumber(item, batch, used.Select(s => UnitOf(s.SerialNumber)).DefaultIfEmpty(0).Max() + 1);
        }

        var tracked = await items.FindAsync(ItemMasterEndpoints.ItemsOf(actor)
            & (Builders<InventoryItem>.Filter.Eq(x => x.BatchTracked, true) | Builders<InventoryItem>.Filter.Eq(x => x.SerialTracked, true)),
            Builders<InventoryItem>.Sort.Ascending(x => x.ItemCode), cancellationToken: ct);
        var warehouseRows = await warehouses.FindAsync(actor.Filter<Warehouse>() & Builders<Warehouse>.Filter.Ne(x => x.Status, RecordStatuses.Inactive),
            Builders<Warehouse>.Sort.Ascending(x => x.Code), cancellationToken: ct);
        var binRows = await bins.FindAsync(actor.Filter<StorageBin>() & Builders<StorageBin>.Filter.Ne(x => x.Status, RecordStatuses.Inactive),
            Builders<StorageBin>.Sort.Ascending(x => x.Code), cancellationToken: ct);
        // "WH-01 / BIN-A11": value is warehouseId|binId.
        var locations = warehouseRows.SelectMany(w => binRows.Where(b => b.WarehouseId == w.Id).Select(b => new Option($"{w.Id}|{b.Id}", $"{w.Code} / {b.Code}"))
            .Prepend(new Option(w.Id, w.Code))).ToList();

        return Results.Ok(new BatchSerialFormOptions(
            NextBatchNo(allBatches),
            nextSerial,
            item is null ? null : PrefixOf(item),
            tracked.Select(i => new Option(i.Id, $"{i.ItemName} ({i.ItemCode})")).ToList(),
            allBatches.Where(b => item is null || b.ItemId == item.Id).OrderBy(b => b.BatchNo).Select(b => new Option(b.Id, b.BatchNo)).ToList(),
            (await items.FindAsync(actor.Filter<InventoryItem>(), cancellationToken: ct)).Select(i => i.PreferredSupplier).Concat(allBatches.Select(b => b.Supplier))
                .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList(),
            locations,
            BatchStatuses.Settable,
            SerialStatuses.All,
            ["All", "Expired", "Expiring Soon", "Valid", "No Expiry"],
            TrackingMethods.All));
    }

    // ================================================================ batches

    /// <param name="expiry">Expired, Expiring Soon, Valid or No Expiry.</param>
    /// <param name="status">Active, Quarantine, Blocked, Expired or Consumed.</param>
    public static async Task<IResult> ListBatchesAsync(string? itemId, string? search, string? expiry, string? status, int? page, int? pageSize,
        IItemBatchRepository batches, IItemSerialRepository serials, IStockBalanceRepository balances, IStockTransactionRepository transactions,
        InventoryPreferences preferences, InventoryActor actor, CancellationToken ct)
    {
        var search_ = Text.Search(search);
        var rows = (await BatchViewsAsync(batches, serials, balances, transactions, await MonthsAsync(preferences, actor, ct), actor, itemId, ct))
            .Where(b => Text.Matches(search_, b.BatchNo, b.Supplier, b.PoNo, b.ItemCode))
            .Where(b => Text.Clean(expiry) is not { } e || Text.Is(e, "All") || Text.Is(b.ExpiryState, e))
            .Where(b => Text.Clean(status) is not { } s || Text.Is(s, "All") || Text.Is(b.Status, s))
            .ToList();
        return Results.Ok(Paging.Slice(rows, page, pageSize));
    }

    public static async Task<IResult> GetBatchAsync(string id, IItemBatchRepository batches, IItemSerialRepository serials, IStockBalanceRepository balances,
        IStockTransactionRepository transactions, InventoryPreferences preferences, InventoryActor actor, CancellationToken ct)
    {
        var batch = await batches.GetByIdAsync(id, ct);
        if (!actor.CanSee(batch)) return NotFound("Batch");
        return Results.Ok(await ViewAsync(batch!, serials, balances, transactions, await MonthsAsync(preferences, actor, ct), ct));
    }

    public static async Task<IResult> CreateBatchAsync(SaveBatchRequest request, IInventoryItemRepository items, IItemBatchRepository batches,
        IItemSerialRepository serials, IStockBalanceRepository balances, IStockTransactionRepository transactions, IWarehouseRepository warehouses,
        IStorageBinRepository bins, InventoryPreferences preferences, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);

        var item = await ItemAsync(request.ItemId, items, actor, ct);
        if (item is null) return Problem(400, "Item not found.");
        if (!item.BatchTracked && !item.SerialTracked) return Problem(409, $"Item {item.ItemCode} is not batch or serial tracked. Choose its Tracking Method under Item Information first.");

        var existing = await batches.FindAsync(Builders<ItemBatch>.Filter.Eq(x => x.ClientId, item.ClientId), cancellationToken: ct);
        var batch = new ItemBatch
        {
            ItemId = item.Id, ItemCode = item.ItemCode, ItemName = item.ItemName, ClientId = item.ClientId, TenantId = item.TenantId,
            CreatedBy = actor.UserName, CreatedAt = DateTime.UtcNow,
        };
        Apply(batch, request);
        batch.BatchNo = Text.Clean(request.BatchNo)?.ToUpperInvariant() ?? NextBatchNo(existing);
        if (existing.Any(b => b.ItemId == item.Id && Text.Is(b.BatchNo, batch.BatchNo))) return Problem(409, $"Batch {batch.BatchNo} already exists for {item.ItemCode}.");

        // Serials for every received unit of a serial-tracked item.
        var generate = item.SerialTracked && request.GenerateSerials != false && batch.ReceivedQty > 0;
        Warehouse? warehouse = null;
        StorageBin? bin = null;
        if (generate)
        {
            if (Math.Abs(batch.ReceivedQty - Math.Round(batch.ReceivedQty)) > 1e-9) return Problem(400, "A serial-tracked batch is received in whole units.");
            if (batch.ReceivedQty > MaxGeneratedSerials) return Problem(400, $"At most {MaxGeneratedSerials} serial numbers are generated at once.");
            if (batch.AvailableQty > 0)
            {
                (warehouse, bin, var placeError) = await PlaceAsync(request.WarehouseId, request.BinId, item.ClientId, warehouses, bins, ct);
                if (placeError is not null) return placeError;
                if (warehouse is null) return Invalid(new() { ["WarehouseId"] = ["Give the warehouse / bin the In Stock units are kept in."] });
            }
        }

        try
        {
            await batches.CreateAsync(batch, ct);
        }
        catch (MongoWriteException exception) when (IsDuplicateKey(exception))
        {
            return Problem(409, $"Batch {batch.BatchNo} already exists for {item.ItemCode}.");
        }

        if (generate)
        {
            var now = DateTime.UtcNow;
            var units = (int)Math.Round(batch.ReceivedQty);
            var inStock = (int)Math.Floor(batch.AvailableQty);
            var created = Enumerable.Range(1, units).Select(n =>
            {
                var status = n <= inStock ? SerialStatuses.InStock : SerialStatuses.Issued;
                var serial = new ItemSerial
                {
                    ItemId = item.Id, ItemCode = item.ItemCode, BatchId = batch.Id, BatchNo = batch.BatchNo, SerialNumber = SerialNumber(item, batch, n),
                    SerialStatus = status, ClientId = item.ClientId, TenantId = item.TenantId, CreatedBy = actor.UserName, CreatedAt = now,
                };
                if (status == SerialStatuses.InStock) (serial.WarehouseId, serial.WarehouseCode, serial.BinId, serial.BinCode) = (warehouse!.Id, warehouse.Code, bin?.Id, bin?.Code);
                serial.History.Add(new SerialEvent { Action = "Generated", Status = status, Location = Location(serial), By = actor.UserName, At = now });
                return serial;
            }).ToList();

            try
            {
                await serials.InsertManyAsync(created, ct);
            }
            catch (MongoBulkWriteException)
            {
                await serials.DeleteByBatchAsync(batch.Id, ct);
                await batches.DeleteAsync(batch.Id, ct);
                return Problem(409, $"Serial numbers for {batch.BatchNo} clash with existing ones; set another serial prefix or batch number.");
            }
        }

        await log.LogAsync("InventoryBatch", batch.Id, $"{item.ItemCode}/{batch.BatchNo}", EventAction.Created, ct);
        return Results.Created($"{Root}/batches/{batch.Id}",
            await ViewAsync(batch, serials, balances, transactions, await MonthsAsync(preferences, actor, ct), ct));
    }

    /// <summary>Edits a batch. Its number is fixed once the ledger has entries for it; the received quantity cannot go below its serial count.</summary>
    public static async Task<IResult> UpdateBatchAsync(string id, SaveBatchRequest request, IItemBatchRepository batches, IItemSerialRepository serials,
        IStockBalanceRepository balances, IStockTransactionRepository transactions, InventoryPreferences preferences, InventoryActor actor, IEventLogger log,
        CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);

        var batch = await batches.GetByIdAsync(id, ct);
        if (!actor.CanSee(batch)) return NotFound("Batch");
        if (Text.Clean(request.ItemId) != batch!.ItemId) return Problem(409, "A batch cannot move to another item.");

        var oldNo = batch.BatchNo;
        Apply(batch, request);
        if (Text.Clean(request.BatchNo) is { } number) batch.BatchNo = number.ToUpperInvariant();

        if (oldNo != batch.BatchNo)
        {
            if (await InLedgerAsync(batch.ItemId, oldNo, balances, transactions, ct)) return Problem(409, $"Batch {oldNo} has stock entries; its number cannot change.");
            if (await batches.CountAsync(Builders<ItemBatch>.Filter.Eq(x => x.ClientId, batch.ClientId) & Builders<ItemBatch>.Filter.Eq(x => x.ItemId, batch.ItemId)
                    & Builders<ItemBatch>.Filter.Eq(x => x.BatchNo, batch.BatchNo), ct) > 0)
            {
                return Problem(409, $"Batch {batch.BatchNo} already exists for {batch.ItemCode}.");
            }
        }

        var serialCount = await serials.CountAsync(Builders<ItemSerial>.Filter.Eq(x => x.BatchId, id), ct);
        if (serialCount > batch.ReceivedQty + 1e-9) return Problem(409, $"Batch {batch.BatchNo} has {serialCount} serial numbers; Received Qty cannot be less.");

        batch.UpdatedBy = actor.UserName;
        batch.UpdatedAt = DateTime.UtcNow;
        await batches.UpdateAsync(batch.Id, batch, ct);
        if (oldNo != batch.BatchNo)
        {
            foreach (var serial in await serials.FindAsync(Builders<ItemSerial>.Filter.Eq(x => x.BatchId, id), cancellationToken: ct))
            {
                serial.BatchNo = batch.BatchNo;
                await serials.UpdateAsync(serial.Id, serial, ct);
            }
        }

        await log.LogAsync("InventoryBatch", batch.Id, $"{batch.ItemCode}/{batch.BatchNo}", EventAction.Updated, ct);
        return Results.Ok(await ViewAsync(batch, serials, balances, transactions, await MonthsAsync(preferences, actor, ct), ct));
    }

    /// <summary>Deletes a batch the ledger never used, with its serial numbers while all of them are still in stock and unlinked.</summary>
    public static async Task<IResult> DeleteBatchAsync(string id, IItemBatchRepository batches, IItemSerialRepository serials, IStockBalanceRepository balances,
        IStockTransactionRepository transactions, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var batch = await batches.GetByIdAsync(id, ct);
        if (!actor.CanSee(batch)) return NotFound("Batch");
        if (await InLedgerAsync(batch!.ItemId, batch.BatchNo, balances, transactions, ct))
        {
            return Problem(409, $"Batch {batch.BatchNo} has stock entries and is kept for traceability. Set it Blocked instead.");
        }

        var used = await serials.CountAsync(Builders<ItemSerial>.Filter.Eq(x => x.BatchId, id)
            & (Builders<ItemSerial>.Filter.Ne(x => x.SerialStatus, SerialStatuses.InStock) | Builders<ItemSerial>.Filter.Ne(x => x.LinkedTo, null)), ct);
        if (used > 0) return Problem(409, $"{used} serial number(s) of batch {batch.BatchNo} have been issued or linked; the batch is kept for traceability.");

        await serials.DeleteByBatchAsync(id, ct);
        await batches.DeleteAsync(id, ct);
        await log.LogAsync("InventoryBatch", id, $"{batch.ItemCode}/{batch.BatchNo}", EventAction.Deleted, ct);
        return Results.NoContent();
    }

    // ================================================================ serials

    public static async Task<IResult> ListSerialsAsync(string? itemId, string? batchId, string? status, string? warehouseId, string? search, int? page, int? pageSize,
        IItemSerialRepository serials, InventoryActor actor, CancellationToken ct)
    {
        var filter = actor.Filter<ItemSerial>();
        if (Text.Clean(itemId) is { } item) filter &= Builders<ItemSerial>.Filter.Eq(x => x.ItemId, item);
        if (Text.Clean(batchId) is { } batch) filter &= Builders<ItemSerial>.Filter.Eq(x => x.BatchId, batch);
        if (Text.Clean(status) is { } s && !Text.Is(s, "All")) filter &= Builders<ItemSerial>.Filter.Eq(x => x.SerialStatus, SerialStatuses.Of(s) ?? s);
        if (Text.Clean(warehouseId) is { } w) filter &= Builders<ItemSerial>.Filter.Eq(x => x.WarehouseId, w);

        var search_ = Text.Search(search);
        var rows = (await serials.FindAsync(filter, Builders<ItemSerial>.Sort.Ascending(x => x.BatchNo).Ascending(x => x.SerialNumber), cancellationToken: ct))
            .Where(x => Text.Matches(search_, x.SerialNumber, x.BatchNo, x.LinkedTo, x.WarehouseCode, x.BinCode))
            .Select(SerialResponse.From)
            .ToList();
        return Results.Ok(Paging.Slice(rows, page, pageSize));
    }

    public static async Task<IResult> GetSerialAsync(string id, IItemSerialRepository serials, InventoryActor actor, CancellationToken ct)
    {
        var serial = await serials.GetByIdAsync(id, ct);
        return actor.CanSee(serial) ? Results.Ok(SerialResponse.From(serial!)) : NotFound("Serial number");
    }

    public static async Task<IResult> CreateSerialAsync(SaveSerialRequest request, IInventoryItemRepository items, IItemBatchRepository batches,
        IItemSerialRepository serials, IWarehouseRepository warehouses, IStorageBinRepository bins, IStockTransactionRepository transactions, InventoryActor actor,
        IEventLogger log, CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);

        var batch = await batches.GetByIdAsync(request.BatchId!.Trim(), ct);
        if (!actor.CanSee(batch)) return Problem(400, "Batch not found.");
        var item = await items.GetByIdAsync(batch!.ItemId, ct);
        if (item is null || !item.SerialTracked) return Problem(409, $"Item {batch.ItemCode} is not serial tracked. Set its Tracking Method to {TrackingMethods.BatchAndSerial} first.");

        // A unit more than the batch holds adds to its quantities, as the screen says; the ledger's own quantities are not touched.
        var count = await serials.CountAsync(Builders<ItemSerial>.Filter.Eq(x => x.BatchId, batch.Id), ct);
        var extra = count + 1 > batch.ReceivedQty + 1e-9;
        if (extra && await transactions.CountAsync(Builders<StockTransaction>.Filter.Eq(x => x.ItemId, item.Id) & Builders<StockTransaction>.Filter.Eq(x => x.BatchNo, batch.BatchNo), ct) > 0)
        {
            return Problem(409, $"Batch {batch.BatchNo} received {batch.ReceivedQty} unit(s) and all have serial numbers.");
        }

        var serial = new ItemSerial
        {
            ItemId = item.Id, ItemCode = item.ItemCode, BatchId = batch.Id, BatchNo = batch.BatchNo, ClientId = batch.ClientId, TenantId = batch.TenantId,
            CreatedBy = actor.UserName, CreatedAt = DateTime.UtcNow,
        };
        var problem = await ApplyAsync(serial, request, warehouses, bins, ct);
        if (problem is not null) return problem;
        serial.History.Add(new SerialEvent { Action = "Registered", Status = serial.SerialStatus, Location = Location(serial), LinkedTo = serial.LinkedTo, By = actor.UserName,
            At = DateTime.UtcNow });

        try
        {
            await serials.CreateAsync(serial, ct);
        }
        catch (MongoWriteException exception) when (IsDuplicateKey(exception))
        {
            return Problem(409, $"Serial number {serial.SerialNumber} is already registered for {item.ItemCode}.");
        }

        if (extra)
        {
            batch.ReceivedQty = count + 1;
            if (serial.SerialStatus == SerialStatuses.InStock) batch.AvailableQty += 1;
            batch.UpdatedBy = actor.UserName;
            batch.UpdatedAt = DateTime.UtcNow;
            await batches.UpdateAsync(batch.Id, batch, ct);
        }

        await log.LogAsync("InventorySerial", serial.Id, serial.SerialNumber, EventAction.Created, ct);
        return Results.Created($"{Root}/serials/{serial.Id}", SerialResponse.From(serial));
    }

    /// <summary>Updates a unit's status, location, link or warranty (each change goes into its history). The serial number and batch are fixed.</summary>
    public static async Task<IResult> UpdateSerialAsync(string id, SaveSerialRequest request, IItemSerialRepository serials, IWarehouseRepository warehouses,
        IStorageBinRepository bins, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);

        var serial = await serials.GetByIdAsync(id, ct);
        if (!actor.CanSee(serial)) return NotFound("Serial number");
        if (request.BatchId!.Trim() != serial!.BatchId) return Problem(409, "A serial number cannot move to another batch.");
        if (!Text.Is(request.SerialNumber, serial.SerialNumber)) return Problem(409, "A serial number cannot be renamed; register the correct one and scrap this one.");

        var before = (serial.SerialStatus, Location(serial), serial.LinkedTo);
        var problem = await ApplyAsync(serial, request, warehouses, bins, ct);
        if (problem is not null) return problem;

        if (before != (serial.SerialStatus, Location(serial), serial.LinkedTo))
        {
            serial.History.Add(new SerialEvent { Action = before.SerialStatus != serial.SerialStatus ? $"Status: {serial.SerialStatus}" : "Updated", Status = serial.SerialStatus,
                Location = Location(serial), LinkedTo = serial.LinkedTo, By = actor.UserName, At = DateTime.UtcNow });
        }

        serial.UpdatedBy = actor.UserName;
        serial.UpdatedAt = DateTime.UtcNow;
        await serials.UpdateAsync(serial.Id, serial, ct);
        await log.LogAsync("InventorySerial", serial.Id, serial.SerialNumber, EventAction.Updated, ct);
        return Results.Ok(SerialResponse.From(serial));
    }

    /// <summary>Sets one warranty date on several serial numbers; all of them or none.</summary>
    public static async Task<IResult> SetWarrantyAsync(WarrantyRequest request, IItemSerialRepository serials, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var ids = (request.SerialIds ?? []).Select(Text.Clean).OfType<string>().Distinct().ToList();
        var batchId = Text.Clean(request.BatchId);
        var errors = Text.Errors();
        if (request.WarrantyUntil is null) errors["WarrantyUntil"] = ["Warranty Until is required."];
        if (ids.Count == 0 && batchId is null) errors["SerialIds"] = ["Give serial numbers or a batch."];
        if (errors.Count > 0) return Invalid(errors);

        var filter = actor.Filter<ItemSerial>();
        if (ids.Count > 0) filter &= Builders<ItemSerial>.Filter.In(x => x.Id, ids);
        if (batchId is not null) filter &= Builders<ItemSerial>.Filter.Eq(x => x.BatchId, batchId);
        var rows = await serials.FindAsync(filter, cancellationToken: ct);
        if (rows.Count == 0 || rows.Count < ids.Count) return Problem(404, "Some serial numbers were not found.", ids.Except(rows.Select(r => r.Id)).ToList());

        var until = Day(request.WarrantyUntil);
        foreach (var serial in rows.Where(s => s.WarrantyUntil != until))
        {
            serial.WarrantyUntil = until;
            serial.History.Add(new SerialEvent { Action = $"Warranty until {until:dd MMM yyyy}", Status = serial.SerialStatus, Location = Location(serial),
                LinkedTo = serial.LinkedTo, By = actor.UserName, At = DateTime.UtcNow });
            serial.UpdatedBy = actor.UserName;
            serial.UpdatedAt = DateTime.UtcNow;
            await serials.UpdateAsync(serial.Id, serial, ct);
            await log.LogDetailedAsync("InventorySerial", serial.Id, serial.SerialNumber, EventAction.Updated, $"Warranty until {until:dd MMM yyyy}", ct);
        }

        return Results.Ok(new { updated = rows.Count, warrantyUntil = until });
    }

    /// <summary>Deletes a serial registered by mistake; one that was issued, installed or linked is kept (set it Scrapped instead).</summary>
    public static async Task<IResult> DeleteSerialAsync(string id, IItemSerialRepository serials, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var serial = await serials.GetByIdAsync(id, ct);
        if (!actor.CanSee(serial)) return NotFound("Serial number");
        if (serial!.SerialStatus is SerialStatuses.Issued or SerialStatuses.Installed || serial.LinkedTo is not null)
        {
            return Problem(409, $"{serial.SerialNumber} has been {(serial.LinkedTo is null ? serial.SerialStatus.ToLowerInvariant() : $"linked to {serial.LinkedTo}")} and is kept for traceability. Set it Scrapped instead.");
        }

        await serials.DeleteAsync(id, ct);
        await log.LogAsync("InventorySerial", id, serial.SerialNumber, EventAction.Deleted, ct);
        return Results.NoContent();
    }

    // ================================================================ traceability

    public static async Task<IResult> TraceabilitySummaryAsync(string? itemId, string? batchId, IItemBatchRepository batches, IItemSerialRepository serials,
        IStockTransactionRepository transactions, InventoryActor actor, CancellationToken ct)
    {
        ItemBatch? batch = Text.Clean(batchId) is { } bid ? await batches.GetByIdAsync(bid, ct) : null;
        if (Text.Clean(batchId) is not null && !actor.CanSee(batch)) return NotFound("Batch");
        if ((batch?.ItemId ?? Text.Clean(itemId)) is not { } item) return Invalid(new() { ["ItemId"] = ["Give an item or a batch."] });

        var filter = actor.Filter<StockTransaction>() & Builders<StockTransaction>.Filter.Eq(x => x.ItemId, item)
            & Builders<StockTransaction>.Filter.Ne(x => x.Status, StockTransactionStatuses.Reversed);
        var serialFilter = actor.Filter<ItemSerial>() & Builders<ItemSerial>.Filter.Eq(x => x.ItemId, item)
            & Builders<ItemSerial>.Filter.Eq(x => x.SerialStatus, SerialStatuses.Installed);
        if (batch is not null)
        {
            filter &= Builders<StockTransaction>.Filter.Eq(x => x.BatchNo, batch.BatchNo);
            serialFilter &= Builders<ItemSerial>.Filter.Eq(x => x.BatchId, batch.Id);
        }

        var moves = await transactions.FindAsync(filter, cancellationToken: ct);
        var issues = moves.Where(t => t.TransactionType is StockTransactionTypes.Issue or StockTransactionTypes.Consumption).ToList();

        // A Stock Issue document writes who it was issued to as its reason ("Work Order: WO-001"); other modules set the reference.
        int IssuedTo(string kind, IEnumerable<string?> others) => issues
            .Select(t => t.Reason?.StartsWith($"{kind}: ", StringComparison.OrdinalIgnoreCase) == true ? t.Reason[(kind.Length + 2)..]
                : Text.Is(t.ReferenceType, kind) || (kind == "Work Order" && IntegrationSources.Of(t.ReferenceType, t.SourceModule, t.ReferenceNumber) == IntegrationSources.WorkOrder)
                    ? t.ReferenceNumber ?? t.ReferenceId : null)
            .Concat(others).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Count();

        var installed = (await serials.FindAsync(serialFilter, cancellationToken: ct)).Select(s => s.LinkedTo);
        return Results.Ok(new TraceabilitySummary(moves.Count(t => t.TransactionType == StockTransactionTypes.Receipt), issues.Count, IssuedTo("Work Order", []),
            IssuedTo("Asset", installed)));
    }

    /// <summary>
    /// History &amp; Traceability: stock movements of the item's batches (or one batch), batch records, and the history
    /// of the serial numbers (or one serial), newest first.
    /// </summary>
    public static async Task<IResult> TraceabilityAsync(string? itemId, string? batchId, string? serialId, int? limit, IItemBatchRepository batches,
        IItemSerialRepository serials, IStockTransactionRepository transactions, InventoryActor actor, CancellationToken ct)
    {
        ItemSerial? serial = Text.Clean(serialId) is { } sid ? await serials.GetByIdAsync(sid, ct) : null;
        if (serialId is not null && !actor.CanSee(serial)) return NotFound("Serial number");
        ItemBatch? batch = Text.Clean(batchId ?? serial?.BatchId) is { } bid ? await batches.GetByIdAsync(bid, ct) : null;
        if (Text.Clean(batchId) is not null && !actor.CanSee(batch)) return NotFound("Batch");
        var item = Text.Clean(itemId) ?? batch?.ItemId ?? serial?.ItemId;
        if (item is null) return Invalid(new() { ["ItemId"] = ["Give an item, batch or serial number."] });

        var events = new List<TraceEvent>();
        var batchRows = batch is not null ? [batch]
            : await batches.FindAsync(actor.Filter<ItemBatch>() & Builders<ItemBatch>.Filter.Eq(x => x.ItemId, item), cancellationToken: ct);
        foreach (var b in batchRows)
        {
            events.Add(new TraceEvent(b.CreatedAt ?? DateTime.MinValue, "Batch created", b.PoNo, b.BatchNo, null, b.ReceivedQty, null,
                $"Supplier {b.Supplier}; made {b.ManufacturingDate:dd MMM yyyy}, expires {b.ExpiryDate:dd MMM yyyy}", b.CreatedBy));
        }

        var txFilter = actor.Filter<StockTransaction>() & Builders<StockTransaction>.Filter.Eq(x => x.ItemId, item);
        if (batch is not null) txFilter &= Builders<StockTransaction>.Filter.Eq(x => x.BatchNo, batch.BatchNo);
        else txFilter &= Builders<StockTransaction>.Filter.Ne(x => x.BatchNo, null);
        foreach (var t in await transactions.FindAsync(txFilter, cancellationToken: ct))
        {
            var place = t.BinCode is null ? t.WarehouseCode : $"{t.WarehouseCode} / {t.BinCode}";
            if (t.ToWarehouseCode is not null) place += $" → {(t.ToBinCode is null ? t.ToWarehouseCode : $"{t.ToWarehouseCode} / {t.ToBinCode}")}";
            events.Add(new TraceEvent(t.TransactionDate, t.TransactionType, t.TransactionNumber, t.BatchNo, null, t.Quantity, place,
                string.Join(" · ", new[] { t.ReferenceNumber, t.Supplier, t.Reason, t.Status == StockTransactionStatuses.Reversed ? "reversed" : null }.OfType<string>()),
                t.CreatedBy));
        }

        var serialFilter = Builders<ItemSerial>.Filter.Eq(x => x.ItemId, item);
        if (serial is not null) serialFilter = Builders<ItemSerial>.Filter.Eq(x => x.Id, serial.Id);
        else if (batch is not null) serialFilter &= Builders<ItemSerial>.Filter.Eq(x => x.BatchId, batch.Id);
        foreach (var s in await serials.FindAsync(serialFilter, cancellationToken: ct))
        {
            // Generated serials share one "Generated" event per batch; show it once.
            events.AddRange(s.History.Where(e => serial is not null || e.Action != "Generated").Select(e =>
                new TraceEvent(e.At, $"Serial {e.Action}", e.LinkedTo, s.BatchNo, s.SerialNumber, 1, e.Location, e.Status, e.By)));
        }

        return Results.Ok(events.OrderByDescending(e => e.At).Take(Math.Clamp(limit ?? 200, 1, 1000)).ToList());
    }

    // ================================================================ helpers

    private static async Task<InventoryItem?> ItemAsync(string? id, IInventoryItemRepository items, InventoryActor actor, CancellationToken ct)
    {
        var item = Text.Clean(id) is { } key ? await items.GetByIdAsync(key, ct) : null;
        return actor.CanSee(item) && !item!.IsDeleted ? item : null;
    }

    private static DateTime? Day(DateTime? value) => value is { } v ? DateTime.SpecifyKind(v.Date, DateTimeKind.Utc) : null;

    private static void Apply(ItemBatch batch, SaveBatchRequest request)
    {
        batch.ManufacturingDate = Day(request.ManufacturingDate);
        batch.ExpiryDate = Day(request.ExpiryDate);
        batch.ReceivedQty = request.ReceivedQty!.Value;
        batch.AvailableQty = request.AvailableQty!.Value;
        batch.Supplier = Text.Clean(request.Supplier);
        batch.PoNo = Text.Clean(request.PoNo)?.ToUpperInvariant();
        batch.Remarks = Text.Clean(request.Remarks);
        batch.Status = BatchStatuses.Settable.FirstOrDefault(s => Text.Is(s, request.Status)) ?? batch.Status ?? BatchStatuses.Active;
    }

    private static async Task<IResult?> ApplyAsync(ItemSerial serial, SaveSerialRequest request, IWarehouseRepository warehouses, IStorageBinRepository bins,
        CancellationToken ct)
    {
        var status = SerialStatuses.Of(request.Status) ?? SerialStatuses.InStock;
        serial.SerialNumber = request.SerialNumber!.Trim().ToUpperInvariant();
        serial.SerialStatus = status;
        serial.LinkedTo = Text.Clean(request.LinkedTo)?.ToUpperInvariant();
        serial.WarrantyUntil = Day(request.WarrantyUntil);

        var (warehouse, bin, problem) = await PlaceAsync(request.WarehouseId, request.BinId, serial.ClientId, warehouses, bins, ct);
        if (problem is not null) return problem;
        (serial.WarehouseId, serial.WarehouseCode, serial.BinId, serial.BinCode) = (warehouse?.Id, warehouse?.Code, bin?.Id, bin?.Code);
        return null;
    }

    /// <summary>A warehouse and optional bin; the warehouse field may carry the form's "warehouseId|binId" location value.</summary>
    private static async Task<(Warehouse?, StorageBin?, IResult?)> PlaceAsync(string? warehouseId, string? binId, string? clientId, IWarehouseRepository warehouses,
        IStorageBinRepository bins, CancellationToken ct)
    {
        if (Text.Clean(warehouseId) is not { } raw) return (null, null, null);
        var parts = raw.Split('|', 2);
        var warehouse = await warehouses.GetByIdAsync(parts[0], ct);
        if (warehouse is null || warehouse.ClientId != clientId) return (null, null, Problem(400, "Warehouse not found."));

        var binKey = Text.Clean(binId) ?? (parts.Length == 2 ? Text.Clean(parts[1]) : null);
        if (binKey is null) return (warehouse, null, null);
        var bin = await bins.GetByIdAsync(binKey, ct);
        return bin is null || bin.WarehouseId != warehouse.Id ? (null, null, Problem(400, $"Bin not found in {warehouse.Code}.")) : (warehouse, bin, null);
    }

    private static string? Location(ItemSerial s) => s.WarehouseCode is null ? null : s.BinCode is null ? s.WarehouseCode : $"{s.WarehouseCode} / {s.BinCode}";

    /// <summary>The item's serial prefix: the one set in Settings, else its code without dashes.</summary>
    public static string PrefixOf(InventoryItem item) => item.SerialPrefix ?? item.ItemCode.Replace("-", string.Empty);

    /// <summary>PREFIX-BBB-UUUU: the batch number's last digits (LOT-2026-001 → 001) and the unit number.</summary>
    public static string SerialNumber(InventoryItem item, ItemBatch batch, int unit)
    {
        var digits = Regex.Match(batch.BatchNo, @"(\d+)$") is { Success: true } m ? m.Groups[1].Value : "1";
        var batchPart = digits.Length >= 3 ? digits[^3..] : digits.PadLeft(3, '0');
        return $"{PrefixOf(item)}-{batchPart}-{unit:D4}";
    }

    private static int UnitOf(string serialNumber) => Regex.Match(serialNumber, @"(\d+)$") is { Success: true } m && int.TryParse(m.Groups[1].Value, out var n) ? n : 0;

    /// <summary>LOT-{year}-NNN, one more than the highest this year.</summary>
    public static string NextBatchNo(IEnumerable<ItemBatch> existing)
    {
        var year = DateTime.UtcNow.Year;
        var pattern = new Regex($"^LOT-{year}-(\\d+)$", RegexOptions.IgnoreCase);
        var max = existing.Select(b => pattern.Match(b.BatchNo)).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value)).DefaultIfEmpty(0).Max();
        return $"LOT-{year}-{max + 1:D3}";
    }

    private static async Task<bool> InLedgerAsync(string itemId, string batchNo, IStockBalanceRepository balances, IStockTransactionRepository transactions,
        CancellationToken ct) =>
        await balances.CountAsync(Builders<StockBalance>.Filter.Eq(x => x.ItemId, itemId) & Builders<StockBalance>.Filter.Eq(x => x.BatchNo, batchNo), ct) > 0
        || await transactions.CountAsync(Builders<StockTransaction>.Filter.Eq(x => x.ItemId, itemId) & Builders<StockTransaction>.Filter.Eq(x => x.BatchNo, batchNo), ct) > 0;

    /// <summary>The Settings' near-expiry window.</summary>
    private static async Task<int> MonthsAsync(InventoryPreferences preferences, InventoryActor actor, CancellationToken ct) =>
        (await preferences.GetAsync(actor.ClientId, ct)).BatchSerial.NearExpiryMonths;

    private static async Task<List<BatchResponse>> BatchViewsAsync(IItemBatchRepository batches, IItemSerialRepository serials, IStockBalanceRepository balances,
        IStockTransactionRepository transactions, int nearMonths, InventoryActor actor, string? itemId, CancellationToken ct)
    {
        var filter = actor.Filter<ItemBatch>();
        if (Text.Clean(itemId) is { } id) filter &= Builders<ItemBatch>.Filter.Eq(x => x.ItemId, id);
        var rows = await batches.FindAsync(filter, Builders<ItemBatch>.Sort.Ascending(x => x.ItemCode).Ascending(x => x.BatchNo), cancellationToken: ct);
        if (rows.Count == 0) return [];

        var itemIds = rows.Select(b => b.ItemId).Distinct().ToList();
        var stock = await balances.FindAsync(Builders<StockBalance>.Filter.In(x => x.ItemId, itemIds), cancellationToken: ct);
        var moves = await transactions.FindAsync(Builders<StockTransaction>.Filter.In(x => x.ItemId, itemIds) & Builders<StockTransaction>.Filter.Ne(x => x.BatchNo, null),
            cancellationToken: ct);
        var units = await serials.FindAsync(Builders<ItemSerial>.Filter.In(x => x.BatchId, rows.Select(b => b.Id)), cancellationToken: ct);
        return rows.Select(b => View(b, stock, moves, units, nearMonths)).ToList();
    }

    private static async Task<BatchResponse> ViewAsync(ItemBatch batch, IItemSerialRepository serials, IStockBalanceRepository balances,
        IStockTransactionRepository transactions, int nearMonths, CancellationToken ct)
    {
        var stock = await balances.FindAsync(Builders<StockBalance>.Filter.Eq(x => x.ItemId, batch.ItemId) & Builders<StockBalance>.Filter.Eq(x => x.BatchNo, batch.BatchNo),
            cancellationToken: ct);
        var moves = await transactions.FindAsync(Builders<StockTransaction>.Filter.Eq(x => x.ItemId, batch.ItemId)
            & Builders<StockTransaction>.Filter.Eq(x => x.BatchNo, batch.BatchNo), cancellationToken: ct);
        var units = await serials.FindAsync(Builders<ItemSerial>.Filter.Eq(x => x.BatchId, batch.Id), cancellationToken: ct);
        return View(batch, stock, moves, units, nearMonths);
    }

    /// <summary>A batch with the ledger's quantities when the ledger knows it, and its expiry and stock status.</summary>
    private static BatchResponse View(ItemBatch b, IReadOnlyList<StockBalance> stock, IReadOnlyList<StockTransaction> moves, IReadOnlyList<ItemSerial> units,
        int nearMonths)
    {
        var here = stock.Where(x => x.ItemId == b.ItemId && x.BatchNo == b.BatchNo).ToList();
        var entries = moves.Where(x => x.ItemId == b.ItemId && x.BatchNo == b.BatchNo).ToList();
        var fromLedger = here.Count > 0 || entries.Count > 0;
        var received = fromLedger
            ? entries.Where(x => Inbound.Contains(x.TransactionType) && x.Status != StockTransactionStatuses.Reversed).Sum(x => x.Quantity)
            : b.ReceivedQty;
        var available = fromLedger ? here.Sum(x => x.QuantityAvailable) : b.AvailableQty;

        var today = DateTime.UtcNow.Date;
        int? days = b.ExpiryDate is { } expiry ? (int)(expiry.Date - today).TotalDays : null;
        var expiryState = days is null ? "No Expiry" : days < 0 ? "Expired" : b.ExpiryDate!.Value.Date <= today.AddMonths(nearMonths) ? "Expiring Soon" : "Valid";
        var status = expiryState == "Expired" ? BatchStatuses.Expired
            : available <= 1e-9 && received > 0 ? BatchStatuses.Consumed
            : b.Status ?? BatchStatuses.Active;
        var mine = units.Where(u => u.BatchId == b.Id).ToList();

        return new BatchResponse(b.Id, b.ItemId, b.ItemCode, b.ItemName, b.BatchNo, b.ManufacturingDate, b.ExpiryDate, received, available,
            fromLedger ? here.Sum(x => x.QuantityOnHand) : b.AvailableQty, here.Sum(x => x.QuantityReserved), b.Supplier, b.PoNo, status, expiryState, days, fromLedger,
            mine.Count, mine.Count(u => u.SerialStatus == SerialStatuses.InStock), b.Remarks, b.CreatedBy, b.CreatedAt, b.UpdatedBy, b.UpdatedAt);
    }
}
