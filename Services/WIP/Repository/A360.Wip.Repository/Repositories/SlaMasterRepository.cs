
using System.Text.RegularExpressions;
using SlaMasterEntity = A360.Wip.Domain.Entities.SlaMaster;
using A360.Wip.Domain.Entities;
using MongoDB.Bson;
using MongoDB.Driver;
using A360.Repository.Repositories;

namespace A360.Wip.Repository.Repositories;

public sealed class SlaMasterRepository : MongoRepository<SlaMasterEntity>,
    ISlaMasterRepository,
    IMongoIndexConfigurator
{
    public const string CollectionName = "sla_masters";

    private static readonly FilterDefinitionBuilder<SlaMasterEntity> Filter = Builders<SlaMasterEntity>.Filter;

    public SlaMasterRepository(IMongoDatabase database)
        : base(database.GetCollection<SlaMasterEntity>(CollectionName))
    {
    }

    public async Task<IReadOnlyCollection<SlaMasterEntity>> GetByAssetIdAsync(
        string assetId,
        CancellationToken cancellationToken = default)
    {
        return await Collection
            .Find(Filter.Eq(x => x.AssetId, assetId) & NotDeleted)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SlaMasterEntity>> GetAllForClientAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Collection.Find(ClientFilter(clientId) & NotDeleted).ToListAsync(cancellationToken);

    public async Task<bool> CodeExistsAsync(string? clientId, string code, string? excludeId, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter(clientId)
            & NotDeleted
            & Filter.Regex(x => x.SlaId, new BsonRegularExpression($"^{Regex.Escape(code.Trim())}$", "i"));

        if (!string.IsNullOrWhiteSpace(excludeId))
        {
            filter &= Filter.Ne(x => x.Id, excludeId);
        }

        return await Collection.Find(filter).Limit(1).AnyAsync(cancellationToken);
    }

    public async Task<string> GetNextCodeAsync(string? clientId, string abbreviation, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter(clientId)
            & Filter.Regex(x => x.SlaId, new BsonRegularExpression($"^{Regex.Escape(SlaDefaults.Prefix)}[A-Z]+-\\d+$", "i"));

        var codes = await Collection.Find(filter).Project(x => x.SlaId).ToListAsync(cancellationToken);

        var highest = codes
            .Select(code => int.TryParse(code[(code.LastIndexOf('-') + 1)..], out var n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max();

        return $"{SlaDefaults.Prefix}{abbreviation}-{highest + 1:D3}";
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

    private static FilterDefinition<SlaMasterEntity> NotDeleted => Filter.Ne(x => x.IsDeleted, true);

    private static FilterDefinition<SlaMasterEntity> ClientFilter(string? clientId) =>
        string.IsNullOrWhiteSpace(clientId) ? Filter.Empty : Filter.Eq(x => x.ClientId, clientId);

    private static UpdateDefinition<SlaMasterEntity> DeleteUpdate(string? deletedBy) =>
        Builders<SlaMasterEntity>.Update
            .Set(x => x.IsDeleted, true)
            .Set(x => x.DeletedAt, DateTime.UtcNow)
            .Set(x => x.UpdatedAt, DateTime.UtcNow)
            .Set(x => x.UpdatedBy, deletedBy);

    public async Task CreateIndexesAsync(
        CancellationToken cancellationToken = default)
    {
        var indexes = new[]
        {
            new CreateIndexModel<SlaMasterEntity>(
                Builders<SlaMasterEntity>.IndexKeys
                    .Ascending(x => x.ClientId)
                    .Ascending(x => x.SlaId),
                new CreateIndexOptions
                {
                    Name = "ix_sla_master_client_reference"
                }),

            new CreateIndexModel<SlaMasterEntity>(
                Builders<SlaMasterEntity>.IndexKeys
                    .Ascending(x => x.AssetId),
                new CreateIndexOptions
                {
                    Name = "ix_sla_master_asset"
                }),

            new CreateIndexModel<SlaMasterEntity>(
                Builders<SlaMasterEntity>.IndexKeys
                    .Ascending(x => x.WorkType)
                    .Ascending(x => x.Priority),
                new CreateIndexOptions
                {
                    Name = "ix_sla_master_work_type_priority"
                })
        };

        await Collection.Indexes.CreateManyAsync(
            indexes,
            cancellationToken);
    }
}
