using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using A360.MovementCustody.Domain.Entities;
using A360.Repository.Repositories;

namespace A360.MovementCustody.Repository.Repositories;

public sealed record AssetMovementFilter(
    string? Search,
    string? Status,
    string? MovementType,
    string? AssetId,
    string? ClientId,
    DateTime? From,
    DateTime? To);

public interface IAssetMovementRepository : IMongoRepository<AssetMovement>
{
    /// <summary>Not deleted movements in one of the statuses, any client.</summary>
    Task<IReadOnlyCollection<AssetMovement>> GetByStatusesAsync(IReadOnlyCollection<string> statuses, CancellationToken cancellationToken = default);

    Task<IReadOnlyCollection<AssetMovement>> SearchAsync(AssetMovementFilter filter, CancellationToken cancellationToken = default);

    /// <summary>Open movements (Requested, Approved or In Transit) that include any of the given assets.</summary>
    Task<IReadOnlyCollection<AssetMovement>> GetOpenForAssetsAsync(IEnumerable<string> assetIds, string? excludeId, CancellationToken cancellationToken = default);

    /// <summary>The movements with these ids (deleted ones included), for records that link to them.</summary>
    Task<IReadOnlyCollection<AssetMovement>> GetManyAsync(IEnumerable<string> ids, CancellationToken cancellationToken = default);
}

public sealed class AssetMovementRepository : MongoRepository<AssetMovement>,
    IAssetMovementRepository,
    IMongoIndexConfigurator
{
    public const string CollectionName = "asset_movements";

    private static readonly string[] OpenStatuses =
        [AssetMovementStatus.Requested, AssetMovementStatus.Approved, AssetMovementStatus.InTransit];

    public AssetMovementRepository(IMongoDatabase database)
        : base(database.GetCollection<AssetMovement>(CollectionName))
    {
    }

    public async Task<IReadOnlyCollection<AssetMovement>> SearchAsync(
        AssetMovementFilter filter,
        CancellationToken cancellationToken = default)
    {
        var builder = Builders<AssetMovement>.Filter;
        var conditions = new List<FilterDefinition<AssetMovement>> { builder.Eq(x => x.IsDeleted, false) };

        if (!string.IsNullOrWhiteSpace(filter.ClientId))
        {
            conditions.Add(builder.Eq(x => x.ClientId, filter.ClientId));
        }

        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            conditions.Add(builder.Eq(x => x.Status, filter.Status));
        }

        if (!string.IsNullOrWhiteSpace(filter.MovementType))
        {
            conditions.Add(builder.Eq(x => x.MovementType, filter.MovementType));
        }

        if (!string.IsNullOrWhiteSpace(filter.AssetId))
        {
            conditions.Add(builder.ElemMatch(x => x.Assets, asset => asset.AssetId == filter.AssetId));
        }

        if (filter.From is not null)
        {
            conditions.Add(builder.Gte(x => x.RequestedAt, filter.From));
        }

        if (filter.To is not null)
        {
            conditions.Add(builder.Lte(x => x.RequestedAt, filter.To));
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(filter.Search.Trim()), "i");
            conditions.Add(builder.Or(
                builder.Regex(x => x.MovementNumber, pattern),
                builder.Regex("assets.asset_tag", pattern),
                builder.Regex("assets.asset_name", pattern),
                builder.Regex("from_location.location_path", pattern),
                builder.Regex("to_location.location_path", pattern),
                builder.Regex(x => x.RequestedBy, pattern)));
        }

        return await Find(builder.And(conditions))
            .SortByDescending(x => x.RequestedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<AssetMovement>> GetManyAsync(IEnumerable<string> ids, CancellationToken cancellationToken = default)
    {
        var valid = ids.Where(id => MongoDB.Bson.ObjectId.TryParse(id, out _)).Distinct().ToList();
        return valid.Count == 0
            ? []
            : await Find(Builders<AssetMovement>.Filter.In(x => x.Id, valid)).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<AssetMovement>> GetByStatusesAsync(
        IReadOnlyCollection<string> statuses, CancellationToken cancellationToken = default)
    {
        var builder = Builders<AssetMovement>.Filter;
        return await Find(builder.Eq(x => x.IsDeleted, false) & builder.In(x => x.Status, statuses)).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<AssetMovement>> GetOpenForAssetsAsync(
        IEnumerable<string> assetIds,
        string? excludeId,
        CancellationToken cancellationToken = default)
    {
        var ids = assetIds.ToList();
        var builder = Builders<AssetMovement>.Filter;
        var filter = builder.And(
            builder.Eq(x => x.IsDeleted, false),
            builder.In(x => x.Status, OpenStatuses),
            builder.ElemMatch(x => x.Assets, asset => ids.Contains(asset.AssetId)));

        if (!string.IsNullOrWhiteSpace(excludeId))
        {
            filter &= builder.Ne(x => x.Id, excludeId);
        }

        return await Find(filter).ToListAsync(cancellationToken);
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        var keys = Builders<AssetMovement>.IndexKeys;
        var indexes = new[]
        {
            new CreateIndexModel<AssetMovement>(
                keys.Ascending(x => x.ClientId).Descending(x => x.RequestedAt),
                new CreateIndexOptions { Name = "ix_asset_movement_client_requested_at" }),
            new CreateIndexModel<AssetMovement>(
                keys.Ascending(x => x.MovementNumber),
                new CreateIndexOptions { Name = "ix_asset_movement_number" }),
            new CreateIndexModel<AssetMovement>(
                keys.Ascending("assets.asset_id").Ascending(x => x.Status),
                new CreateIndexOptions { Name = "ix_asset_movement_asset_status" })
        };

        await Collection.Indexes.CreateManyAsync(indexes, cancellationToken);
    }
}
