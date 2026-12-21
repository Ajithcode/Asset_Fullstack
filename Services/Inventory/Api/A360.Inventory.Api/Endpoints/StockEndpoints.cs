using MongoDB.Driver;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Ledger;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;
using static A360.Inventory.Api.Endpoints.EndpointSupport;

namespace A360.Inventory.Api.Endpoints;

/// <summary>Stock on hand (read only: balances change only by posting transactions) and reorder suggestions.</summary>
public static class StockEndpoints
{
    public const string Route = "/api/inventory/stock";

    public static RouteGroupBuilder MapStockEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup(Route).WithTags("Inventory · Stock");

        group.MapGet("", ListAsync).WithName("ListInventoryStock");
        group.MapGet("/availability", AvailabilityAsync).WithName("InventoryStockAvailability");
        group.MapGet("/reorder-suggestions", ReorderSuggestionsAsync).WithName("InventoryReorderSuggestions");

        return group;
    }

    public static async Task<IResult> ListAsync(
        string? itemId, string? warehouseId, string? binId, string? batchNo, string? search, bool? includeZero, int? page, int? pageSize,
        IStockBalanceRepository balances, InventoryActor actor, CancellationToken ct)
    {
        var f = Builders<StockBalance>.Filter;
        var filter = actor.Filter<StockBalance>();
        if (Text.Clean(itemId) is { } i) filter &= f.Eq(x => x.ItemId, i);
        if (Text.Clean(warehouseId) is { } w) filter &= f.Eq(x => x.WarehouseId, w);
        if (Text.Clean(binId) is { } b) filter &= f.Eq(x => x.BinId, b);
        if (Text.Clean(batchNo) is { } batch) filter &= f.Eq(x => x.BatchNo, batch);
        if (includeZero != true) filter &= f.Gt(x => x.QuantityOnHand, 0) | f.Gt(x => x.QuantityReserved, 0);

        var search_ = Text.Search(search);
        var rows = (await balances.FindAsync(filter, Builders<StockBalance>.Sort.Ascending(x => x.ItemCode).Ascending(x => x.WarehouseCode).Ascending(x => x.BinCode),
                cancellationToken: ct))
            .Where(x => Text.Matches(search_, x.ItemCode, x.ItemName, x.WarehouseCode, x.BinCode, x.BatchNo))
            .Select(StockBalanceResponse.From)
            .ToList();

        return Results.Ok(Paging.Slice(rows, page, pageSize));
    }

    /// <summary>How much of an item is on hand / reserved / free, in total and per warehouse; for issue and reservation forms.</summary>
    public static async Task<IResult> AvailabilityAsync(
        string? itemId, string? itemCode, string? warehouseId,
        IInventoryItemRepository items, IStockBalanceRepository balances, InventoryActor actor, CancellationToken ct)
    {
        InventoryItem? item = null;
        if (Text.Clean(itemId) is { } id) item = await items.GetByIdAsync(id, ct);
        else if (Text.Clean(itemCode) is { } code)
            item = await items.FindOneAsync(actor.Filter<InventoryItem>() & Builders<InventoryItem>.Filter.Eq(x => x.ItemCode, code.ToUpperInvariant()), ct);
        if (!actor.CanSee(item)) return NotFound("Item");

        var filter = Builders<StockBalance>.Filter.Eq(x => x.ItemId, item!.Id);
        if (Text.Clean(warehouseId) is { } w) filter &= Builders<StockBalance>.Filter.Eq(x => x.WarehouseId, w);
        var rows = await balances.FindAsync(filter, cancellationToken: ct);

        return Results.Ok(new
        {
            itemId = item.Id,
            itemCode = item.ItemCode,
            itemName = item.ItemName,
            uom = item.Uom,
            quantityOnHand = rows.Sum(b => b.QuantityOnHand),
            quantityReserved = rows.Sum(b => b.QuantityReserved),
            quantityAvailable = rows.Sum(b => b.QuantityAvailable),
            byWarehouse = rows.GroupBy(b => new { b.WarehouseId, b.WarehouseCode })
                .Select(g => new
                {
                    g.Key.WarehouseId,
                    g.Key.WarehouseCode,
                    quantityOnHand = g.Sum(b => b.QuantityOnHand),
                    quantityReserved = g.Sum(b => b.QuantityReserved),
                    quantityAvailable = g.Sum(b => b.QuantityAvailable),
                })
                .Where(x => x.quantityOnHand != 0 || x.quantityReserved != 0)
                .OrderBy(x => x.WarehouseCode)
                .ToList(),
            balances = rows.Where(b => b.QuantityOnHand != 0 || b.QuantityReserved != 0).Select(StockBalanceResponse.From).ToList(),
        });
    }

    public static async Task<IResult> ReorderSuggestionsAsync(
        string? category, bool? critical, IInventoryItemRepository items, IStockBalanceRepository balances, InventoryActor actor, CancellationToken ct)
    {
        var filter = ItemMasterEndpoints.ItemsOf(actor) & Builders<InventoryItem>.Filter.Ne(x => x.Status, RecordStatuses.Inactive);
        if (Text.Clean(category) is { } c) filter &= Builders<InventoryItem>.Filter.Eq(x => x.Category, c);
        if (critical is { } isCritical) filter &= Builders<InventoryItem>.Filter.Eq(x => x.IsCritical, isCritical);

        var stock = await StockByItemAsync(balances, actor, null, ct);
        var rows = (await items.FindAsync(filter, cancellationToken: ct))
            .Select(i => Reorder(i, stock.GetValueOrDefault(i.Id) ?? ItemStock.None))
            .OfType<ReorderSuggestion>()
            .OrderByDescending(r => r.IsCritical)
            .ThenBy(r => r.StockLevel == StockLevels.OutOfStock ? 0 : 1)
            .ThenBy(r => r.ItemCode)
            .ToList();
        return Results.Ok(rows);
    }
}
