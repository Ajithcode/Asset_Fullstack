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

    /// <summary>A device observation, applied only when newer than the stored one; never touches verified fields.</summary>
    Task<bool> TryApplyObservationAsync(AssetCurrentLocation observed, CancellationToken cancellationToken = default);

    /// <summary>Sets (or with null clears) what a person verified; never touches the tracked fields.</summary>
    Task SetVerificationAsync(string assetId, AssetCurrentLocation? verified, string? clientId, CancellationToken cancellationToken = default);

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

    /// <summary>
    /// Writes a device observation: only the tracked fields, and only when <paramref name="observed"/> is newer than
    /// what is stored. A duplicate or late (older) reading changes nothing, and fields set by a person (verified
    /// location) are never touched. Returns false when the observation was older or equal.
    /// </summary>
    public async Task<bool> TryApplyObservationAsync(AssetCurrentLocation observed, CancellationToken cancellationToken = default)
    {
        if (observed.LastSeenAt is not { } seenAt)
        {
            return false;
        }

        var filter = Builders<AssetCurrentLocation>.Filter;
        var update = Builders<AssetCurrentLocation>.Update
            .Set(x => x.TagId, observed.TagId)
            .Set(x => x.Technology, observed.Technology)
            .Set(x => x.GatewayId, observed.GatewayId)
            .Set(x => x.GatewayName, observed.GatewayName)
            .Set(x => x.FloorPlanId, observed.FloorPlanId)
            .Set(x => x.FloorName, observed.FloorName)
            .Set(x => x.ZoneId, observed.ZoneId)
            .Set(x => x.ZoneName, observed.ZoneName)
            .Set(x => x.LocationPath, observed.LocationPath)
            .Set(x => x.X, observed.X)
            .Set(x => x.Y, observed.Y)
            .Set(x => x.Rssi, observed.Rssi)
            .Set(x => x.Battery, observed.Battery)
            .Set(x => x.DeviceStatus, observed.DeviceStatus)
            .Set(x => x.Source, observed.Source)
            .Set(x => x.Latitude, observed.Latitude)
            .Set(x => x.Longitude, observed.Longitude)
            .Set(x => x.FixAt, observed.FixAt)
            .Set(x => x.SpeedKmh, observed.SpeedKmh)
            .Set(x => x.PlaceKey, observed.PlaceKey)
            .Set(x => x.PlaceSince, observed.PlaceSince)
            .Set(x => x.PreviousLocationPath, observed.PreviousLocationPath)
            .Set(x => x.PreviousLeftAt, observed.PreviousLeftAt)
            .Set(x => x.FirstSeenAt, observed.FirstSeenAt ?? seenAt)
            .Set(x => x.LastSeenAt, seenAt)
            .Set(x => x.ClientId, observed.ClientId)
            .Set(x => x.UpdatedAt, DateTime.UtcNow);

        try
        {
            var result = await _collection.UpdateOneAsync(
                filter.Eq(x => x.AssetId, observed.AssetId)
                & filter.Or(filter.Eq(x => x.LastSeenAt, null), filter.Lt(x => x.LastSeenAt, seenAt)),
                update, new UpdateOptions { IsUpsert = true }, cancellationToken);
            return result.ModifiedCount > 0 || result.UpsertedId is not null;
        }
        catch (MongoWriteException exception) when (exception.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            return false; // a newer observation is already stored
        }
    }

    public Task SetVerificationAsync(string assetId, AssetCurrentLocation? verified, string? clientId, CancellationToken cancellationToken = default)
    {
        var update = Builders<AssetCurrentLocation>.Update
            .Set(x => x.VerifiedLocation, verified?.VerifiedLocation)
            .Set(x => x.VerifiedLocationId, verified?.VerifiedLocationId)
            .Set(x => x.VerificationMethod, verified?.VerificationMethod)
            .Set(x => x.VerifiedBy, verified?.VerifiedBy)
            .Set(x => x.VerifiedAt, verified?.VerifiedAt)
            .Set(x => x.VerificationRemarks, verified?.VerificationRemarks)
            .Set(x => x.UpdatedAt, DateTime.UtcNow);
        if (clientId is not null)
        {
            update = update.SetOnInsert(x => x.ClientId, clientId);
        }

        return _collection.UpdateOneAsync(x => x.AssetId == assetId, update, new UpdateOptions { IsUpsert = verified is not null }, cancellationToken);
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
