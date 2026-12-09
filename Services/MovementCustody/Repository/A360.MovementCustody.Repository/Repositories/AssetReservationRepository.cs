using MongoDB.Bson;
using MongoDB.Driver;
using A360.MovementCustody.Domain.Entities;
using A360.Repository.Repositories;

namespace A360.MovementCustody.Repository.Repositories;

public interface IAssetReservationRepository : IMongoRepository<AssetReservation>
{
    /// <summary>Not deleted reservations in one of the statuses, any client.</summary>
    Task<IReadOnlyCollection<AssetReservation>> GetByStatusesAsync(IReadOnlyCollection<string> statuses, CancellationToken cancellationToken = default);

    /// <summary>Every not deleted reservation, newest first; only the client's when clientId is given.</summary>
    Task<IReadOnlyCollection<AssetReservation>> GetAllAsync(string? clientId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Not deleted reservations in one of the statuses that reserve one of the assets (by any of its ids)
    /// at some time between fromUtc and toUtc.
    /// </summary>
    Task<IReadOnlyCollection<AssetReservation>> GetOverlappingAsync(
        IReadOnlyCollection<string> assetIds, DateTime fromUtc, DateTime toUtc, IReadOnlyCollection<string> statuses,
        CancellationToken cancellationToken = default);

    /// <summary>Not deleted reservations in one of the statuses that start by the given time: the worker's work.</summary>
    Task<IReadOnlyCollection<AssetReservation>> GetStartedAsync(
        DateTime untilUtc, IReadOnlyCollection<string> statuses, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves the reservation if nobody saved it since it was read (same revision), and raises its revision.
    /// False when it changed meanwhile: read it again and retry.
    /// </summary>
    Task<bool> SaveAsync(AssetReservation reservation, CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes a short lock on each asset so two reservations or check-outs of the same asset are not accepted at the
    /// same moment. False when another request holds one of them; the locks taken are released then.
    /// </summary>
    Task<bool> TryLockAssetsAsync(IReadOnlyCollection<string> assetIds, string owner, TimeSpan duration, CancellationToken cancellationToken = default);

    Task UnlockAssetsAsync(IReadOnlyCollection<string> assetIds, string owner);
}

public sealed class AssetReservationRepository : MongoRepository<AssetReservation>,
    IAssetReservationRepository,
    IMongoIndexConfigurator
{
    public const string CollectionName = "asset_reservations";
    private const string LockCollectionName = "reservation_asset_locks";

    private readonly IMongoCollection<BsonDocument> _locks;

    public AssetReservationRepository(IMongoDatabase database)
        : base(database.GetCollection<AssetReservation>(CollectionName))
    {
        _locks = database.GetCollection<BsonDocument>(LockCollectionName);
    }

    public async Task<IReadOnlyCollection<AssetReservation>> GetAllAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var builder = Builders<AssetReservation>.Filter;
        var filter = builder.Eq(x => x.IsDeleted, false);

        if (!string.IsNullOrWhiteSpace(clientId))
        {
            filter &= builder.Eq(x => x.ClientId, clientId);
        }

        return await Find(filter).SortByDescending(x => x.CreatedAt).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<AssetReservation>> GetOverlappingAsync(
        IReadOnlyCollection<string> assetIds, DateTime fromUtc, DateTime toUtc, IReadOnlyCollection<string> statuses,
        CancellationToken cancellationToken = default)
    {
        if (assetIds.Count == 0 || statuses.Count == 0)
        {
            return [];
        }

        var builder = Builders<AssetReservation>.Filter;
        var filter = builder.Eq(x => x.IsDeleted, false)
            & builder.In(x => x.Status, statuses)
            & builder.ElemMatch(x => x.Items, Builders<ReservationItem>.Filter.In(item => item.AssetId, assetIds))
            & builder.Lt(x => x.StartAt, toUtc)
            & builder.Gt(x => x.EndAt, fromUtc);

        return await Find(filter).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<AssetReservation>> GetStartedAsync(
        DateTime untilUtc, IReadOnlyCollection<string> statuses, CancellationToken cancellationToken = default)
    {
        var builder = Builders<AssetReservation>.Filter;
        var filter = builder.Eq(x => x.IsDeleted, false)
            & builder.In(x => x.Status, statuses)
            & builder.Lte(x => x.StartAt, untilUtc);

        return await Find(filter).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<AssetReservation>> GetByStatusesAsync(
        IReadOnlyCollection<string> statuses, CancellationToken cancellationToken = default)
    {
        var builder = Builders<AssetReservation>.Filter;
        return await Find(builder.Eq(x => x.IsDeleted, false) & builder.In(x => x.Status, statuses)).ToListAsync(cancellationToken);
    }

    public async Task<bool> SaveAsync(AssetReservation reservation, CancellationToken cancellationToken = default)
    {
        var expected = reservation.Revision;
        reservation.Revision = expected + 1;

        var result = Session is { } session
            ? await Collection.ReplaceOneAsync(session, x => x.Id == reservation.Id && x.Revision == expected, reservation, cancellationToken: cancellationToken)
            : await Collection.ReplaceOneAsync(x => x.Id == reservation.Id && x.Revision == expected, reservation, cancellationToken: cancellationToken);

        if (result.MatchedCount == 0)
        {
            reservation.Revision = expected;
            return false;
        }

        return true;
    }

    public async Task<bool> TryLockAssetsAsync(
        IReadOnlyCollection<string> assetIds, string owner, TimeSpan duration, CancellationToken cancellationToken = default)
    {
        var taken = new List<string>();

        // Same order everywhere, so two requests never wait on each other's locks.
        foreach (var assetId in assetIds.Distinct().Order(StringComparer.Ordinal))
        {
            var now = DateTime.UtcNow;
            var document = new BsonDocument { { "_id", assetId }, { "owner", owner }, { "expires_at", now.Add(duration) } };

            try
            {
                // Takes a free lock, or one whose holder stopped without releasing it.
                await _locks.ReplaceOneAsync(
                    new BsonDocument { { "_id", assetId }, { "expires_at", new BsonDocument("$lt", now) } },
                    document,
                    new ReplaceOptions { IsUpsert = true },
                    cancellationToken);
                taken.Add(assetId);
            }
            catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
            {
                await UnlockAssetsAsync(taken, owner);
                return false;
            }
        }

        return true;
    }

    public Task UnlockAssetsAsync(IReadOnlyCollection<string> assetIds, string owner) =>
        assetIds.Count == 0
            ? Task.CompletedTask
            : _locks.DeleteManyAsync(new BsonDocument
            {
                { "_id", new BsonDocument("$in", new BsonArray(assetIds)) },
                { "owner", owner }
            });

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        var keys = Builders<AssetReservation>.IndexKeys;
        await Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<AssetReservation>(
                keys.Ascending("items.asset_id").Ascending(x => x.StartAt).Ascending(x => x.EndAt),
                new CreateIndexOptions { Name = "ix_asset_reservation_asset_period" }),
            new CreateIndexModel<AssetReservation>(
                keys.Ascending(x => x.ClientId).Ascending(x => x.Status).Ascending(x => x.StartAt),
                new CreateIndexOptions { Name = "ix_asset_reservation_client_status_start" }),
            new CreateIndexModel<AssetReservation>(
                keys.Ascending(x => x.ReservationNumber),
                new CreateIndexOptions { Name = "ix_asset_reservation_number" })
        ], cancellationToken);

        // Locks left behind by a stopped process are removed by MongoDB as well.
        await _locks.Indexes.CreateOneAsync(
            new CreateIndexModel<BsonDocument>(
                Builders<BsonDocument>.IndexKeys.Ascending("expires_at"),
                new CreateIndexOptions { Name = "ttl_reservation_asset_lock", ExpireAfter = TimeSpan.Zero }),
            cancellationToken: cancellationToken);
    }
}
