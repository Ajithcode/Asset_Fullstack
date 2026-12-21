using MongoDB.Bson;
using MongoDB.Driver;
using A360.Inventory.Domain.Entities;
using A360.Repository.Repositories;

namespace A360.Inventory.Repository.Repositories;

/// <summary>Identifies one balance: item × warehouse × bin × batch, within a client.</summary>
public sealed record BalanceKey(string? ClientId, string ItemId, string WarehouseId, string? BinId, string? BatchNo)
{
    public string Bin => BinId?.Trim() ?? string.Empty;

    public string Batch => BatchNo?.Trim() ?? string.Empty;
}

/// <summary>Display values copied onto a balance so stock lists need no joins.</summary>
public sealed record BalanceLabels(string? ItemCode, string? ItemName, string? Uom, string? WarehouseCode, string? BinCode, string? TenantId);

/// <summary>
/// Stock balances. Every change is one atomic update that checks the quantity it needs in its own filter, so two
/// issues racing for the last units can never both succeed, with or without a transaction.
/// </summary>
public interface IStockBalanceRepository : IInventoryRepository<StockBalance>
{
    /// <summary>Adds stock (creating the balance if needed) and folds <paramref name="unitCost"/> into the moving average cost.</summary>
    Task<StockBalance> AddAsync(BalanceKey key, BalanceLabels labels, double quantity, double unitCost, DateTime at, CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes stock out. <paramref name="fromReserved"/> of the quantity comes out of the balance's reservations (an issue
    /// against a reservation); the rest must be free stock. Null when there is not enough.
    /// </summary>
    Task<StockBalance?> TakeAsync(BalanceKey key, double quantity, double fromReserved, DateTime at, CancellationToken cancellationToken = default);

    /// <summary>Reserves free stock. Null when there is not enough available.</summary>
    Task<StockBalance?> ReserveAsync(BalanceKey key, double quantity, CancellationToken cancellationToken = default);

    /// <summary>Gives reserved stock back to free stock.</summary>
    Task<StockBalance?> UnreserveAsync(BalanceKey key, double quantity, CancellationToken cancellationToken = default);

    Task<StockBalance?> GetAsync(BalanceKey key, CancellationToken cancellationToken = default);
}

public sealed class StockBalanceRepository(IMongoDatabase database)
    : InventoryRepository<StockBalance>(database.GetCollection<StockBalance>(CollectionName)), IStockBalanceRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "inventory_stock_balances";

    // Guards against floating point leftovers (0.1 + 0.2 …) when comparing quantities.
    private const double Epsilon = 1e-9;

    private static readonly FindOneAndUpdateOptions<StockBalance> After = new() { ReturnDocument = ReturnDocument.After };

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            Index("ux_inventory_balance_key", Builders<StockBalance>.IndexKeys
                .Ascending(x => x.ClientId).Ascending(x => x.ItemId).Ascending(x => x.WarehouseId).Ascending(x => x.BinId).Ascending(x => x.BatchNo), unique: true),
            Index("ix_inventory_balance_warehouse", Builders<StockBalance>.IndexKeys.Ascending(x => x.WarehouseId)),
            Index("ix_inventory_balance_bin", Builders<StockBalance>.IndexKeys.Ascending(x => x.BinId)),
        ], cancellationToken);

    public Task<StockBalance?> GetAsync(BalanceKey key, CancellationToken cancellationToken = default) => FindOneAsync(KeyFilter(key), cancellationToken);

    public async Task<StockBalance> AddAsync(BalanceKey key, BalanceLabels labels, double quantity, double unitCost, DateTime at,
        CancellationToken cancellationToken = default)
    {
        var onHand = new BsonDocument("$ifNull", new BsonArray { "$quantity_on_hand", 0 });
        var average = new BsonDocument("$ifNull", new BsonArray { "$average_cost", 0 });
        var newOnHand = new BsonDocument("$add", new BsonArray { onHand, quantity });

        // Moving average: (old qty × old cost + new qty × new cost) / total; the new cost alone when nothing was left.
        var movingAverage = new BsonDocument("$cond", new BsonArray
        {
            new BsonDocument("$lte", new BsonArray { onHand, 0 }),
            unitCost,
            new BsonDocument("$divide", new BsonArray
            {
                new BsonDocument("$add", new BsonArray { new BsonDocument("$multiply", new BsonArray { onHand, average }), quantity * unitCost }),
                newOnHand
            })
        });

        var set = new BsonDocument
        {
            { "average_cost", movingAverage },
            { "quantity_on_hand", newOnHand },
            { "quantity_reserved", new BsonDocument("$ifNull", new BsonArray { "$quantity_reserved", 0 }) },
            { "item_code", Value(labels.ItemCode) },
            { "item_name", Value(labels.ItemName) },
            { "uom", Value(labels.Uom) },
            { "warehouse_code", Value(labels.WarehouseCode) },
            { "bin_code", Value(labels.BinCode) },
            { "tenant_id", new BsonDocument("$ifNull", new BsonArray { "$tenant_id", Value(labels.TenantId) }) },
            { "status", "Active" },
            { "is_deleted", false },
            { "created_at", new BsonDocument("$ifNull", new BsonArray { "$created_at", at }) },
            { "updated_at", at },
            { "last_movement_at", at },
        };

        var update = Builders<StockBalance>.Update.Pipeline(new EmptyPipelineDefinition<StockBalance>()
            .AppendStage<StockBalance, StockBalance, StockBalance>(new BsonDocument("$set", set)));
        var options = new FindOneAndUpdateOptions<StockBalance> { ReturnDocument = ReturnDocument.After, IsUpsert = true };

        try
        {
            return await FindOneAndUpdateAsync(KeyFilter(key), update, options, cancellationToken);
        }
        catch (MongoCommandException exception) when (exception.Code == 11000)
        {
            // Two first receipts raced to create the balance: the loser's upsert hit the unique key, the row exists now.
            return await FindOneAndUpdateAsync(KeyFilter(key), update, options, cancellationToken);
        }
    }

    public async Task<StockBalance?> TakeAsync(BalanceKey key, double quantity, double fromReserved, DateTime at,
        CancellationToken cancellationToken = default)
    {
        // on hand − reserved + fromReserved ≥ quantity, and reserved ≥ fromReserved
        var enough = new BsonDocument("$expr", new BsonDocument("$and", new BsonArray
        {
            new BsonDocument("$gte", new BsonArray
            {
                new BsonDocument("$add", new BsonArray
                {
                    new BsonDocument("$subtract", new BsonArray { "$quantity_on_hand", "$quantity_reserved" }), fromReserved + Epsilon
                }),
                quantity
            }),
            new BsonDocument("$gte", new BsonArray { new BsonDocument("$add", new BsonArray { "$quantity_reserved", Epsilon }), fromReserved }),
        }));

        var filter = KeyFilter(key) & new BsonDocumentFilterDefinition<StockBalance>(enough);
        var update = Builders<StockBalance>.Update
            .Inc(x => x.QuantityOnHand, -quantity)
            .Inc(x => x.QuantityReserved, -fromReserved)
            .Set(x => x.LastMovementAt, at)
            .Set(x => x.UpdatedAt, at);

        return await FindOneAndUpdateOrNullAsync(filter, update, cancellationToken);
    }

    public Task<StockBalance?> ReserveAsync(BalanceKey key, double quantity, CancellationToken cancellationToken = default)
    {
        var enough = new BsonDocument("$expr", new BsonDocument("$gte", new BsonArray
        {
            new BsonDocument("$add", new BsonArray { new BsonDocument("$subtract", new BsonArray { "$quantity_on_hand", "$quantity_reserved" }), Epsilon }),
            quantity
        }));

        var filter = KeyFilter(key) & new BsonDocumentFilterDefinition<StockBalance>(enough);
        return FindOneAndUpdateOrNullAsync(filter, Builders<StockBalance>.Update.Inc(x => x.QuantityReserved, quantity).Set(x => x.UpdatedAt, DateTime.UtcNow),
            cancellationToken);
    }

    public Task<StockBalance?> UnreserveAsync(BalanceKey key, double quantity, CancellationToken cancellationToken = default)
    {
        var filter = KeyFilter(key) & Builders<StockBalance>.Filter.Gte(x => x.QuantityReserved, quantity - Epsilon);
        return FindOneAndUpdateOrNullAsync(filter, Builders<StockBalance>.Update.Inc(x => x.QuantityReserved, -quantity).Set(x => x.UpdatedAt, DateTime.UtcNow),
            cancellationToken);
    }

    private static FilterDefinition<StockBalance> KeyFilter(BalanceKey key)
    {
        var f = Builders<StockBalance>.Filter;
        return f.Eq(x => x.ClientId, key.ClientId)
               & f.Eq(x => x.ItemId, key.ItemId)
               & f.Eq(x => x.WarehouseId, key.WarehouseId)
               & f.Eq(x => x.BinId, key.Bin)
               & f.Eq(x => x.BatchNo, key.Batch);
    }

    private static BsonValue Value(string? text) => text is null ? BsonNull.Value : new BsonString(text);

    private async Task<StockBalance> FindOneAndUpdateAsync(FilterDefinition<StockBalance> filter, UpdateDefinition<StockBalance> update,
        FindOneAndUpdateOptions<StockBalance> options, CancellationToken cancellationToken) =>
        Session is { } session
            ? await Collection.FindOneAndUpdateAsync(session, filter, update, options, cancellationToken)
            : await Collection.FindOneAndUpdateAsync(filter, update, options, cancellationToken);

    private async Task<StockBalance?> FindOneAndUpdateOrNullAsync(FilterDefinition<StockBalance> filter, UpdateDefinition<StockBalance> update,
        CancellationToken cancellationToken) =>
        await FindOneAndUpdateAsync(filter, update, After, cancellationToken);
}
