using MongoDB.Driver;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;

namespace A360.Inventory.Api.Ledger;

/// <summary>The outcome of an item write: the item and its stock, or the response that refused it.</summary>
public sealed record ItemWrite(InventoryItem? Item, ItemStock Stock, IResult? Problem)
{
    public static ItemWrite Refused(IResult problem) => new(null, ItemStock.None, problem);
}

/// <summary>
/// Creates, updates and deletes stock items for every screen that edits them (Item Master, Spare Parts &amp;
/// Consumables), with one set of rules: list values are checked, codes are unique, "current stock" is posted to the
/// ledger, and code / unit / batch tracking are pinned once an item has stock history.
/// </summary>
public sealed class ItemCatalog(
    IInventoryItemRepository items,
    IWarehouseRepository warehouses,
    IStockBalanceRepository balances,
    IStockTransactionRepository transactions,
    IStockReservationRepository reservations,
    StockLedger ledger,
    ItemMasterLists lists,
    InventoryNumbers numbers,
    InventoryPreferences preferences)
{
    private static IResult Problem(int status, string message, object? detail = null) =>
        Results.Json(detail is null ? new { message } : new { message, detail }, statusCode: status);

    /// <summary>A live item the caller can see, or null.</summary>
    public async Task<InventoryItem?> FindAsync(string id, InventoryActor actor, CancellationToken ct)
    {
        var item = await items.GetByIdAsync(id, ct);
        return actor.CanSee(item) && !item!.IsDeleted ? item : null;
    }

    public async Task<ItemStock> TotalsAsync(string itemId, CancellationToken ct)
    {
        var rows = await balances.FindAsync(Builders<StockBalance>.Filter.Eq(x => x.ItemId, itemId), cancellationToken: ct);
        return new ItemStock(rows.Sum(b => b.QuantityOnHand), rows.Sum(b => b.QuantityReserved), rows.Sum(b => b.QuantityOnHand * b.AverageCost));
    }

    /// <param name="newCode">Makes the code when the form leaves it blank (default ITM-000001 …).</param>
    public async Task<ItemWrite> CreateAsync(SaveItemMasterRequest request, InventoryActor actor, Func<string?, CancellationToken, Task<string>>? newCode,
        CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return ItemWrite.Refused(Results.ValidationProblem(errors));

        var clientId = actor.ClientFor(request.ClientId);
        var item = new InventoryItem { ClientId = clientId, TenantId = actor.TenantId, CreatedBy = actor.UserName, CreatedAt = DateTime.UtcNow };
        request.ApplyTo(item, isNew: true);
        item.ValuationMethod = (await preferences.GetAsync(clientId, ct)).UnitCost.DefaultValuationMethod;

        errors = await lists.CheckItemAsync(item, null, ct);
        if (errors.Count > 0) return ItemWrite.Refused(Results.ValidationProblem(errors));
        item.ItemType ??= SparePartTypes.Infer(item.Category);

        if (await CheckWarehouseAsync(request.WarehouseId, clientId, ct) is { } badWarehouse) return ItemWrite.Refused(badWarehouse);

        if (Text.Clean(request.ItemCode) is { } code)
        {
            item.ItemCode = code.ToUpperInvariant();
            if (await CodeTakenAsync(clientId, item.ItemCode, null, ct)) return ItemWrite.Refused(Problem(409, $"Item code {item.ItemCode} is already used."));
        }
        else
        {
            newCode ??= numbers.ItemCodeAsync;
            // Skip numbers taken by hand-typed codes.
            do item.ItemCode = await newCode(clientId, ct);
            while (await CodeTakenAsync(clientId, item.ItemCode, null, ct));
        }

        if (request.CurrentStock is > 0 && item.BatchTracked)
        {
            return ItemWrite.Refused(Problem(400, "A batch-tracked item's opening stock must be received with a batch number: post a receipt in Stock Management."));
        }

        try
        {
            await items.CreateAsync(item, ct);
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return ItemWrite.Refused(Problem(409, $"Item code {item.ItemCode} is already used."));
        }

        var stock = ItemStock.None;
        if (request.CurrentStock is > 0)
        {
            var (problem, result) = await SetStockAsync(item, request.CurrentStock.Value, request.WarehouseId, "Opening Stock", actor, ct);
            if (problem is not null)
            {
                await items.DeleteAsync(item.Id, ct);  // nothing was posted: leave no half-made item behind
                return ItemWrite.Refused(problem);
            }

            stock = result;
        }

        return new ItemWrite(item, stock, null);
    }

    /// <param name="accept">Refuses (404) items the screen does not show, e.g. a tool on the Spare Parts screen.</param>
    public async Task<ItemWrite> UpdateAsync(string id, SaveItemMasterRequest request, InventoryActor actor, CancellationToken ct,
        Func<InventoryItem, bool>? accept = null)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return ItemWrite.Refused(Results.ValidationProblem(errors));

        var item = await FindAsync(id, actor, ct);
        if (item is null || accept?.Invoke(item) == false) return ItemWrite.Refused(Problem(404, "Item not found."));
        if (await CheckWarehouseAsync(request.WarehouseId, item.ClientId, ct) is { } badWarehouse) return ItemWrite.Refused(badWarehouse);

        var (oldCode, oldUom, oldBatch) = (item.ItemCode, item.Uom, item.BatchTracked);
        var before = new InventoryItem { Category = item.Category, Uom = item.Uom, ItemGroup = item.ItemGroup };
        request.ApplyTo(item, isNew: false);
        if (Text.Clean(request.ItemCode) is { } code) item.ItemCode = code.ToUpperInvariant();

        errors = await lists.CheckItemAsync(item, before, ct);
        if (errors.Count > 0) return ItemWrite.Refused(Results.ValidationProblem(errors));

        var hasHistory = await transactions.CountAsync(Builders<StockTransaction>.Filter.Eq(x => x.ItemId, id), ct) > 0
                         || await balances.CountAsync(Builders<StockBalance>.Filter.Eq(x => x.ItemId, id), ct) > 0;
        if (hasHistory)
        {
            // Copied onto balances and ledger entries, or changes how existing stock is keyed.
            if (oldCode != item.ItemCode) return ItemWrite.Refused(Problem(409, $"Item {oldCode} has stock history; its code cannot change."));
            if (!Text.Is(oldUom, item.Uom)) return ItemWrite.Refused(Problem(409, $"Item {oldCode} has stock history; its unit of measure cannot change."));
            if (oldBatch != item.BatchTracked) return ItemWrite.Refused(Problem(409, $"Item {oldCode} has stock history; batch tracking cannot be switched."));
        }

        if (await CodeTakenAsync(item.ClientId, item.ItemCode, item.Id, ct)) return ItemWrite.Refused(Problem(409, $"Item code {item.ItemCode} is already used."));

        // Post the stock change first: if it is refused, nothing is saved.
        if (request.CurrentStock is { } target)
        {
            if (item.BatchTracked && Math.Abs(target - (await TotalsAsync(item.Id, ct)).OnHand) > 1e-9)
            {
                return ItemWrite.Refused(Problem(400, "A batch-tracked item's stock is changed per batch: use Stock Management (receipt / adjustment with a batch number)."));
            }

            var (problem, _) = await SetStockAsync(item, target, request.WarehouseId, "Item stock correction", actor, ct);
            if (problem is not null) return ItemWrite.Refused(problem);
        }

        item.UpdatedBy = actor.UserName;
        item.UpdatedAt = DateTime.UtcNow;
        await items.UpdateAsync(item.Id, item, ct);

        // Keep the name shown on stock lists in step.
        foreach (var balance in await balances.FindAsync(Builders<StockBalance>.Filter.Eq(x => x.ItemId, id) & Builders<StockBalance>.Filter.Ne(x => x.ItemName, item.ItemName),
                     cancellationToken: ct))
        {
            balance.ItemName = item.ItemName;
            await balances.UpdateAsync(balance.Id, balance, ct);
        }

        return new ItemWrite(item, await TotalsAsync(item.Id, ct), null);
    }

    /// <summary>
    /// Deletes an item. One that still has stock or open reservations is refused; one with only past movements is
    /// archived (hidden, marked Inactive) so the ledger keeps its history; one never used is removed.
    /// </summary>
    public async Task<ItemWrite> DeleteAsync(string id, InventoryActor actor, CancellationToken ct, Func<InventoryItem, bool>? accept = null)
    {
        var item = await FindAsync(id, actor, ct);
        if (item is null || accept?.Invoke(item) == false) return ItemWrite.Refused(Problem(404, "Item not found."));

        var stock = await TotalsAsync(id, ct);
        if (stock.OnHand > 1e-9 || stock.Reserved > 1e-9)
        {
            return ItemWrite.Refused(Problem(409, $"Item {item.ItemCode} still has {stock.OnHand} {item.Uom} in stock. Issue or adjust it out first, or set the item Inactive."));
        }

        var openReservations = await reservations.CountAsync(Builders<StockReservation>.Filter.Eq(x => x.ItemId, id)
            & Builders<StockReservation>.Filter.In(x => x.Status, [ReservationStatuses.Active, ReservationStatuses.PartiallyIssued]), ct);
        if (openReservations > 0) return ItemWrite.Refused(Problem(409, $"Item {item.ItemCode} has open reservations. Release them first."));

        var hasHistory = await transactions.CountAsync(Builders<StockTransaction>.Filter.Eq(x => x.ItemId, id), ct) > 0
                         || await reservations.CountAsync(Builders<StockReservation>.Filter.Eq(x => x.ItemId, id), ct) > 0;
        if (hasHistory)
        {
            item.IsDeleted = true;
            item.Status = RecordStatuses.Inactive;
            item.UpdatedBy = actor.UserName;
            item.UpdatedAt = DateTime.UtcNow;
            await items.UpdateAsync(id, item, ct);
        }
        else
        {
            await items.DeleteAsync(id, ct);
        }

        return new ItemWrite(item, ItemStock.None, null);
    }

    /// <summary>
    /// Brings the item's total on hand to <paramref name="target"/> with one Adjustment In / Out. Stock is added to the
    /// chosen warehouse (request → item default → first active; a "MAIN" store is created when there is none) and
    /// taken from that warehouse, else from the place holding the most.
    /// </summary>
    private async Task<(IResult? Problem, ItemStock Stock)> SetStockAsync(InventoryItem item, double target, string? warehouseId, string reason,
        InventoryActor actor, CancellationToken ct)
    {
        var rows = await balances.FindAsync(Builders<StockBalance>.Filter.Eq(x => x.ItemId, item.Id), cancellationToken: ct);
        var delta = target - rows.Sum(b => b.QuantityOnHand);
        if (Math.Abs(delta) < 1e-9) return (null, await TotalsAsync(item.Id, ct));

        string? place = Text.Clean(warehouseId) ?? item.DefaultWarehouseId;
        string? bin = null;
        if (delta < 0 && place is null)
        {
            var fullest = rows.Where(b => b.QuantityAvailable > 0).MaxBy(b => b.QuantityAvailable);
            (place, bin) = (fullest?.WarehouseId, Text.Clean(fullest?.BinId));
        }

        if (place is null)
        {
            var first = (await warehouses.FindAsync(Builders<Warehouse>.Filter.Eq(x => x.ClientId, item.ClientId) & Builders<Warehouse>.Filter.Ne(x => x.Status, RecordStatuses.Inactive),
                Builders<Warehouse>.Sort.Ascending(x => x.Code), limit: 1, cancellationToken: ct)).FirstOrDefault();
            first ??= await CreateMainStoreAsync(item.ClientId, item.TenantId, actor, ct);
            place = first.Id;
        }

        var result = await ledger.PostAsync(new PostStockTransactionRequest(
            TransactionType: delta > 0 ? StockTransactionTypes.AdjustmentIn : StockTransactionTypes.AdjustmentOut,
            ItemId: item.Id, ItemCode: null, Quantity: Math.Abs(delta), UnitCost: delta > 0 ? item.UnitCost : null,
            WarehouseId: place, WarehouseCode: null, BinId: bin, BinCode: null,
            ToWarehouseId: null, ToWarehouseCode: null, ToBinId: null, ToBinCode: null, BatchNo: null,
            ReferenceType: "Item Master", ReferenceId: item.Id, ReferenceNumber: item.ItemCode,
            SourceModule: null, ExternalReference: null, ReservationId: null, Supplier: null,
            Reason: reason, Remarks: $"Current stock set to {target} {item.Uom}", TransactionDate: null, ClientId: item.ClientId), actor, ct);

        if (!result.Ok)
        {
            var message = delta < 0
                ? $"{result.Error} To reduce stock held in several warehouses, post adjustments per warehouse in Stock Management."
                : result.Error ?? "Stock could not be set.";
            return (Problem(result.StatusCode, message, result.Detail), ItemStock.None);
        }

        return (null, await TotalsAsync(item.Id, ct));
    }

    private async Task<Warehouse> CreateMainStoreAsync(string? clientId, string? tenantId, InventoryActor actor, CancellationToken ct)
    {
        var main = new Warehouse
        {
            Code = "MAIN", Name = "Main Store", WarehouseType = "Main Store", Status = RecordStatuses.Active,
            Description = "Created automatically for stock entered on an item form.",
            ClientId = clientId, TenantId = tenantId, CreatedBy = actor.UserName, CreatedAt = DateTime.UtcNow,
        };

        try
        {
            return await warehouses.CreateAsync(main, ct);
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            // An inactive MAIN already exists, or another request just made it.
            return (await warehouses.FindOneAsync(Builders<Warehouse>.Filter.Eq(x => x.ClientId, clientId) & Builders<Warehouse>.Filter.Eq(x => x.Code, "MAIN"), ct))!;
        }
    }

    private async Task<IResult?> CheckWarehouseAsync(string? warehouseId, string? clientId, CancellationToken ct)
    {
        if (Text.Clean(warehouseId) is not { } id) return null;
        var warehouse = await warehouses.GetByIdAsync(id, ct);
        return warehouse is null || warehouse.ClientId != clientId ? Problem(400, "Warehouse not found.") : null;
    }

    private async Task<bool> CodeTakenAsync(string? clientId, string code, string? exceptId, CancellationToken ct)
    {
        var filter = Builders<InventoryItem>.Filter.Eq(x => x.ClientId, clientId) & Builders<InventoryItem>.Filter.Eq(x => x.ItemCode, code);
        if (exceptId is not null) filter &= Builders<InventoryItem>.Filter.Ne(x => x.Id, exceptId);
        return await items.CountAsync(filter, ct) > 0;
    }
}
