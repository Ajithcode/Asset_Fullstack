using MongoDB.Driver;
using A360.MovementCustody.Domain.Entities;
using A360.Repository.Repositories;

namespace A360.MovementCustody.Repository.Repositories;

public interface IAssetCheckOutRepository : IMongoRepository<AssetCheckOut>
{
    /// <summary>Every not deleted transaction, newest first; only the client's when clientId is given.</summary>
    Task<IReadOnlyCollection<AssetCheckOut>> GetAllAsync(string? clientId, CancellationToken cancellationToken = default);

    /// <summary>The asset's transactions, oldest first.</summary>
    Task<IReadOnlyCollection<AssetCheckOut>> GetHistoryForAssetAsync(string assetId, CancellationToken cancellationToken = default);

    /// <summary>The asset's open (Checked-Out) transaction, if any.</summary>
    Task<AssetCheckOut?> GetOpenForAssetAsync(string assetId, CancellationToken cancellationToken = default);

    /// <summary>The open (Checked-Out) transactions of any of the assets.</summary>
    Task<IReadOnlyCollection<AssetCheckOut>> GetOpenForAssetsAsync(IReadOnlyCollection<string> assetIds, CancellationToken cancellationToken = default);
}

public sealed class AssetCheckOutRepository : MongoRepository<AssetCheckOut>,
    IAssetCheckOutRepository,
    IMongoIndexConfigurator
{
    public const string CollectionName = "asset_check_outs";

    /// <summary>Name of the unique index that allows one open check-out per asset.</summary>
    public const string OneOpenPerAssetIndex = "ux_asset_check_out_open_asset";

    public AssetCheckOutRepository(IMongoDatabase database)
        : base(database.GetCollection<AssetCheckOut>(CollectionName))
    {
    }

    public async Task<IReadOnlyCollection<AssetCheckOut>> GetAllAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var builder = Builders<AssetCheckOut>.Filter;
        var filter = builder.Eq(x => x.IsDeleted, false);

        if (!string.IsNullOrWhiteSpace(clientId))
        {
            filter &= builder.Eq(x => x.ClientId, clientId);
        }

        return await Find(filter)
            .SortByDescending(x => x.CheckedOutAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<AssetCheckOut>> GetHistoryForAssetAsync(string assetId, CancellationToken cancellationToken = default)
    {
        return await Find(x => x.AssetId == assetId && !x.IsDeleted)
            .SortBy(x => x.CheckedOutAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<AssetCheckOut?> GetOpenForAssetAsync(string assetId, CancellationToken cancellationToken = default)
    {
        return await Find(x => x.AssetId == assetId && !x.IsDeleted && x.Status == CheckOutStatus.CheckedOut)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<AssetCheckOut>> GetOpenForAssetsAsync(
        IReadOnlyCollection<string> assetIds, CancellationToken cancellationToken = default)
    {
        if (assetIds.Count == 0)
        {
            return [];
        }

        var filter = Builders<AssetCheckOut>.Filter;
        return await Find(filter.In(x => x.AssetId, assetIds) & filter.Eq(x => x.IsDeleted, false) & filter.Eq(x => x.Status, CheckOutStatus.CheckedOut))
            .ToListAsync(cancellationToken);
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        var keys = Builders<AssetCheckOut>.IndexKeys;
        var filter = Builders<AssetCheckOut>.Filter;
        var indexes = new[]
        {
            // Two people checking out the same asset at the same moment: the second insert fails.
            new CreateIndexModel<AssetCheckOut>(
                keys.Ascending(x => x.AssetId),
                new CreateIndexOptions<AssetCheckOut>
                {
                    Name = OneOpenPerAssetIndex,
                    Unique = true,
                    PartialFilterExpression = filter.Eq(x => x.Status, CheckOutStatus.CheckedOut) & filter.Eq(x => x.IsDeleted, false)
                }),
            new CreateIndexModel<AssetCheckOut>(
                keys.Ascending(x => x.AssetId).Ascending(x => x.CheckedOutAt),
                new CreateIndexOptions { Name = "ix_asset_check_out_asset_checked_out_at" }),
            new CreateIndexModel<AssetCheckOut>(
                keys.Ascending(x => x.ClientId).Ascending(x => x.Status).Ascending(x => x.ExpectedReturnAt),
                new CreateIndexOptions { Name = "ix_asset_check_out_client_status_due" }),
            new CreateIndexModel<AssetCheckOut>(
                keys.Ascending(x => x.TransactionNumber),
                new CreateIndexOptions { Name = "ix_asset_check_out_number" })
        };

        await Collection.Indexes.CreateManyAsync(indexes, cancellationToken);
    }
}
