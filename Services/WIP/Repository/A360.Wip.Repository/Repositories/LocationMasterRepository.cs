using System.Text.RegularExpressions;
using A360.Repository.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;
using LocationMasterEntity = A360.Wip.Domain.Entities.LocationMaster;

namespace A360.Wip.Repository.Repositories;

public sealed class LocationMasterRepository : MongoRepository<LocationMasterEntity>,
    ILocationMasterRepository,
    IMongoIndexConfigurator
{
    public const string CollectionName = "location_masters";

    private static readonly FilterDefinitionBuilder<LocationMasterEntity> Filter = Builders<LocationMasterEntity>.Filter;

    public LocationMasterRepository(IMongoDatabase database)
        : base(database.GetCollection<LocationMasterEntity>(CollectionName))
    {
    }

    public async Task<IReadOnlyCollection<LocationMasterEntity>> GetByAssetIdAsync(
        string assetId,
        CancellationToken cancellationToken = default)
    {
        return await Collection
            .Find(NotDeleted & (Filter.Eq(x => x.AssetId, assetId) | Filter.AnyEq(x => x.AssetIds, assetId)))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<LocationMasterEntity>> GetAllForClientAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Collection.Find(ClientFilter(clientId) & NotDeleted).ToListAsync(cancellationToken);

    public async Task<bool> CodeExistsAsync(string? clientId, string code, string? excludeId, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter(clientId)
            & NotDeleted
            & Filter.Regex(x => x.LocationId, new BsonRegularExpression($"^{Regex.Escape(code.Trim())}$", "i"));

        if (!string.IsNullOrWhiteSpace(excludeId))
        {
            filter &= Filter.Ne(x => x.Id, excludeId);
        }

        return await Collection.Find(filter).Limit(1).AnyAsync(cancellationToken);
    }

    public async Task<string> GetNextCodeAsync(string? clientId, string prefix, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter(clientId)
            & Filter.Regex(x => x.LocationId, new BsonRegularExpression($"^{Regex.Escape(prefix)}\\d+$", "i"));

        var codes = await Collection.Find(filter).Project(x => x.LocationId).ToListAsync(cancellationToken);

        var highest = codes
            .Select(code => int.TryParse(code[prefix.Length..], out var n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max();

        return $"{prefix}{highest + 1:D2}";
    }

    public async Task<bool> SoftDeleteAsync(string id, string? deletedBy, CancellationToken cancellationToken = default)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return false;
        }

        var result = await Collection.UpdateOneAsync(Filter.Eq(x => x.Id, id) & NotDeleted, DeleteUpdate(deletedBy), cancellationToken: cancellationToken);
        return result.IsAcknowledged && result.ModifiedCount > 0;
    }

    public async Task<long> SoftDeleteManyAsync(IReadOnlyCollection<string> ids, string? clientId, string? deletedBy, CancellationToken cancellationToken = default)
    {
        var validIds = ids.Where(MongoObjectId.IsValid).Distinct().ToList();

        if (validIds.Count == 0)
        {
            return 0;
        }

        var result = await Collection.UpdateManyAsync(
            Filter.In(x => x.Id, validIds) & ClientFilter(clientId) & NotDeleted,
            DeleteUpdate(deletedBy),
            cancellationToken: cancellationToken);

        return result.IsAcknowledged ? result.ModifiedCount : 0;
    }

    public async Task CreateIndexesAsync(
        CancellationToken cancellationToken = default)
    {
        // Codes are kept unique in code rather than by a unique index: older rows may already share one.
        var indexes = new[]
        {
            new CreateIndexModel<LocationMasterEntity>(
                Builders<LocationMasterEntity>.IndexKeys
                    .Ascending(x => x.ClientId)
                    .Ascending(x => x.LocationId),
                new CreateIndexOptions
                {
                    Name = "ix_location_master_client_reference"
                }),

            new CreateIndexModel<LocationMasterEntity>(
                Builders<LocationMasterEntity>.IndexKeys
                    .Ascending(x => x.AssetId),
                new CreateIndexOptions
                {
                    Name = "ix_location_master_asset"
                }),

            new CreateIndexModel<LocationMasterEntity>(
                Builders<LocationMasterEntity>.IndexKeys
                    .Ascending(x => x.ParentLocation),
                new CreateIndexOptions
                {
                    Name = "ix_location_master_parent"
                }),

            new CreateIndexModel<LocationMasterEntity>(
                Builders<LocationMasterEntity>.IndexKeys
                    .Ascending(x => x.ParentId),
                new CreateIndexOptions
                {
                    Name = "ix_location_master_parent_id"
                }),

            new CreateIndexModel<LocationMasterEntity>(
                Builders<LocationMasterEntity>.IndexKeys
                    .Ascending(x => x.AssetIds),
                new CreateIndexOptions
                {
                    Name = "ix_location_master_asset_ids"
                })
        };

        await Collection.Indexes.CreateManyAsync(
            indexes,
            cancellationToken);
    }

    private static FilterDefinition<LocationMasterEntity> NotDeleted => Filter.Ne(x => x.IsDeleted, true);

    private static FilterDefinition<LocationMasterEntity> ClientFilter(string? clientId) =>
        string.IsNullOrWhiteSpace(clientId) ? Filter.Empty : Filter.Eq(x => x.ClientId, clientId);

    private static UpdateDefinition<LocationMasterEntity> DeleteUpdate(string? deletedBy) =>
        Builders<LocationMasterEntity>.Update
            .Set(x => x.IsDeleted, true)
            .Set(x => x.DeletedAt, DateTime.UtcNow)
            .Set(x => x.UpdatedAt, DateTime.UtcNow)
            .Set(x => x.UpdatedBy, deletedBy);
}
