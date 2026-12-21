using MongoDB.Driver;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Ledger;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;
using static A360.Inventory.Api.Endpoints.EndpointSupport;

namespace A360.Inventory.Api.Endpoints;

/// <summary>KPI tiles and widgets for the Inventory landing screen.</summary>
public static class DashboardEndpoints
{
    public const string Route = "/api/inventory/dashboard";

    public static IEndpointRouteBuilder MapInventoryDashboardEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapGet(Route, GetAsync).WithTags("Inventory · Dashboard").WithName("InventoryDashboard");
        return routes;
    }

    public static async Task<IResult> GetAsync(
        IInventoryItemRepository items, IWarehouseRepository warehouses, IStockBalanceRepository balances, IStockTransactionRepository transactions,
        IStockReservationRepository reservations, InventoryActor actor, CancellationToken ct)
    {
        var itemRows = await items.FindAsync(ItemMasterEndpoints.ItemsOf(actor), cancellationToken: ct);
        var balanceRows = await balances.FindAsync(actor.Filter<StockBalance>(), cancellationToken: ct);
        var stock = balanceRows.GroupBy(b => b.ItemId).ToDictionary(g => g.Key,
            g => new ItemStock(g.Sum(b => b.QuantityOnHand), g.Sum(b => b.QuantityReserved), g.Sum(b => b.QuantityOnHand * b.AverageCost)));

        var levels = itemRows.Where(i => i.Status != RecordStatuses.Inactive)
            .Select(i => (Item: i, Stock: stock.GetValueOrDefault(i.Id) ?? ItemStock.None))
            .Select(x => (x.Item, x.Stock, Level: StockLevels.Of(x.Item, x.Stock.OnHand)))
            .ToList();

        var f = Builders<StockTransaction>.Filter;
        var today = DateTime.UtcNow.Date;
        var since = DateTime.UtcNow.AddDays(-30);
        var recentEntries = await transactions.FindAsync(actor.Filter<StockTransaction>() & f.Gte(x => x.TransactionDate, since), cancellationToken: ct);

        var topMoving = recentEntries
            .Where(x => x.Status != StockTransactionStatuses.Reversed
                        && x.TransactionType is StockTransactionTypes.Issue or StockTransactionTypes.Consumption or StockTransactionTypes.Scrap)
            .GroupBy(x => x.ItemId)
            .Select(g => new MovingItem(g.Key, g.First().ItemCode, g.First().ItemName, g.First().Uom, g.Sum(x => x.Quantity), g.Count()))
            .OrderByDescending(x => x.QuantityOut)
            .Take(5)
            .ToList();

        var categories = levels.GroupBy(x => x.Item.Category ?? "Uncategorised")
            .Select(g => new CategoryValue(g.Key, g.Count(), Math.Round(g.Sum(x => x.Stock.Value), 2)))
            .OrderByDescending(x => x.StockValue)
            .ToList();

        var byWarehouse = balanceRows.GroupBy(b => new { b.WarehouseId, b.WarehouseCode })
            .Select(g => new WarehouseValue(g.Key.WarehouseId, g.Key.WarehouseCode, g.Sum(b => b.QuantityOnHand), Math.Round(g.Sum(b => b.QuantityOnHand * b.AverageCost), 2)))
            .OrderByDescending(x => x.StockValue)
            .ToList();

        var latest = await transactions.FindAsync(actor.Filter<StockTransaction>(),
            Builders<StockTransaction>.Sort.Descending(x => x.TransactionDate).Descending(x => x.CreatedAt), limit: 10, cancellationToken: ct);

        var openReservations = await reservations.CountAsync(actor.Filter<StockReservation>()
            & Builders<StockReservation>.Filter.In(x => x.Status, [ReservationStatuses.Active, ReservationStatuses.PartiallyIssued]), ct);

        return Results.Ok(new DashboardResponse(
            itemRows.Count,
            Math.Round(stock.Values.Sum(s => s.Value), 2),
            levels.Count(x => x.Level == StockLevels.LowStock),
            levels.Count(x => x.Level == StockLevels.OutOfStock),
            (int)openReservations,
            recentEntries.Count(x => x.TransactionDate >= today),
            (int)await warehouses.CountAsync(actor.Filter<Warehouse>(), ct),
            byWarehouse,
            categories,
            topMoving,
            levels.Select(x => Reorder(x.Item, x.Stock)).OfType<ReorderSuggestion>()
                .OrderByDescending(r => r.IsCritical).ThenBy(r => r.QuantityAvailable).Take(10).ToList(),
            latest.Select(x => StockTransactionResponse.From(x)).ToList()));
    }
}
