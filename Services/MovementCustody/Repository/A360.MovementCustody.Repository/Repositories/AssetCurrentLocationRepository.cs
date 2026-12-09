using MongoDB.Bson;
using MongoDB.Driver;
using A360.MovementCustody.Domain.Entities;
using A360.Repository.Repositories;

namespace A360.MovementCustody.Repository.Repositories;

public interface IAssetCurrentLocationRepository
{
    Task<IReadOnlyList<AssetCurrentLocation>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<AssetCurrentLocation?> GetAsync(string assetId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AssetCurrentLocation>> GetManyAsync(IEnumerable<string> assetIds, CancellationToken cancellationToken = default);

    Task SaveAsync(AssetCurrentLocation location, CancellationToken cancellationToken = default);

    /// <summary>Readings up to this time have been applied by the worker; null before its first run.</summary>
    Task<DateTime?> GetProcessedUntilAsync(CancellationToken cancellationToken = default);

    Task SetProcessedUntilAsync(DateTime processedUntil, CancellationToken cancellationToken = default);
}

public sealed class AssetCurrentLocationRepository : IAssetCurrentLocationRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "asset_current_locations";
    private const string StateCollectionName = "movement_custody_worker_state";
    private const string WatermarkId = "current_location_worker";

    private readonly IMongoCollection<AssetCurrentLocation> _collection;
    private readonly IMongoCollection<BsonDocument> _state;

    public AssetCurrentLocationRepository(IMongoDatabase database)
    {
        _collection = database.GetCollection<AssetCurrentLocation>(CollectionName);
        _state = database.GetCollection<BsonDocument>(StateCollectionName);
    }

    public async Task<IReadOnlyList<AssetCurrentLocation>> GetAllAsync(CancellationToken cancellationToken = default) =>
        await _collection.Find(FilterDefinition<AssetCurrentLocation>.Empty).ToListAsync(cancellationToken);

    public async Task<AssetCurrentLocation?> GetAsync(string assetId, CancellationToken cancellationToken = default) =>
        await _collection.Find(x => x.AssetId == assetId).FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<AssetCurrentLocation>> GetManyAsync(IEnumerable<string> assetIds, CancellationToken cancellationToken = default)
    {
        var ids = assetIds.Distinct().ToList();
        return ids.Count == 0 ? [] : await _collection.Find(Builders<AssetCurrentLocation>.Filter.In(x => x.AssetId, ids)).ToListAsync(cancellationToken);
    }

    public Task SaveAsync(AssetCurrentLocation location, CancellationToken cancellationToken = default) =>
        _collection.ReplaceOneAsync(x => x.AssetId == location.AssetId, location, new ReplaceOptions { IsUpsert = true }, cancellationToken);

    public async Task<DateTime?> GetProcessedUntilAsync(CancellationToken cancellationToken = default)
    {
        var state = await _state.Find(new BsonDocument("_id", WatermarkId)).FirstOrDefaultAsync(cancellationToken);
        return state is not null && state.TryGetValue("processed_until", out var value) && value.IsValidDateTime
            ? value.ToUniversalTime()
            : null;
    }

    public Task SetProcessedUntilAsync(DateTime processedUntil, CancellationToken cancellationToken = default) =>
        _state.UpdateOneAsync(
            new BsonDocument("_id", WatermarkId),
            new BsonDocument("$set", new BsonDocument { { "processed_until", processedUntil }, { "updated_at", DateTime.UtcNow } }),
            new UpdateOptions { IsUpsert = true },
            cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        _collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<AssetCurrentLocation>(
                Builders<AssetCurrentLocation>.IndexKeys.Ascending(x => x.FloorPlanId),
                new CreateIndexOptions { Name = "ix_asset_current_location_floor_plan" })
        ], cancellationToken);
}
