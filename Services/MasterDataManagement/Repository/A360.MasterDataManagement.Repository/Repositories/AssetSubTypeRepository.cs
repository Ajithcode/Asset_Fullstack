using System.Text.RegularExpressions;
using AssetSubTypeEntity = A360.MasterDataManagement.Domain.Entities.AssetSubType;
using A360.MasterDataManagement.Domain.ValueObjects;
using MongoDB.Bson;
using MongoDB.Driver;
using A360.Repository.Repositories;

namespace A360.MasterDataManagement.Repository.Repositories;

public sealed class AssetSubTypeRepository : MongoRepository<AssetSubTypeEntity>,
    IAssetSubTypeRepository,
    IMongoIndexConfigurator
{
    public const string CollectionName = "master_asset_sub_types";

    private readonly IMongoDatabase _database;

    public AssetSubTypeRepository(IMongoDatabase database)
        : base(database.GetCollection<AssetSubTypeEntity>(CollectionName))
    {
        _database = database;
    }

    public async Task<IReadOnlyCollection<AssetSubTypeEntity>> SearchAsync(
        AssetSubTypeFilter filter,
        CancellationToken cancellationToken = default)
    {
        var builder = Builders<AssetSubTypeEntity>.Filter;
        var filters = new List<FilterDefinition<AssetSubTypeEntity>>();

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(filter.Search.Trim()), "i");
            filters.Add(builder.Or(
                builder.Regex(x => x.SubTypeName, pattern),
                builder.Regex(x => x.Code, pattern),
                builder.Regex(x => x.AssetType.Name, pattern),
                builder.Regex(x => x.Category!.Name, pattern),
                builder.Regex(x => x.Description, pattern)));
        }

        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            filters.Add(builder.Regex(x => x.Status, ExactIgnoreCase(filter.Status)));
        }

        if (!string.IsNullOrWhiteSpace(filter.AssetTypeId))
        {
            filters.Add(builder.Eq(x => x.AssetType.Id, filter.AssetTypeId));
        }

        if (!string.IsNullOrWhiteSpace(filter.CategoryId))
        {
            filters.Add(builder.Eq(x => x.Category!.Id, filter.CategoryId));
        }

        if (!string.IsNullOrWhiteSpace(filter.ClientId))
        {
            filters.Add(builder.Eq(x => x.ClientId, filter.ClientId));
        }

        var combined = filters.Count > 0 ? builder.And(filters) : builder.Empty;

        return await Collection
            .Find(combined)
            .SortBy(x => x.SubTypeName)
            .ToListAsync(cancellationToken);
    }

    public async Task<AssetSubTypeSummary> GetSummaryAsync(
        string? clientId,
        CancellationToken cancellationToken = default)
    {
        var filter = string.IsNullOrWhiteSpace(clientId)
            ? Builders<AssetSubTypeEntity>.Filter.Empty
            : Builders<AssetSubTypeEntity>.Filter.Eq(x => x.ClientId, clientId);

        var rows = await Collection
            .Find(filter)
            .Project(x => new { x.Status, AssetTypeId = x.AssetType.Id })
            .ToListAsync(cancellationToken);

        var active = rows.Count(row => string.Equals(row.Status?.Trim(), "Active", StringComparison.OrdinalIgnoreCase));
        var parents = rows
            .Select(row => row.AssetTypeId)
            .Where(id => !string.IsNullOrEmpty(id))
            .Distinct()
            .Count();

        return new AssetSubTypeSummary(rows.Count, active, rows.Count - active, parents);
    }

    public async Task<AssetSubTypeEntity?> GetByCodeAsync(
        string code,
        string? clientId,
        CancellationToken cancellationToken = default)
    {
        var builder = Builders<AssetSubTypeEntity>.Filter;
        var filter = builder.Regex(x => x.Code, ExactIgnoreCase(code))
            & builder.Eq(x => x.ClientId, clientId);

        return await Collection
            .Find(filter)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> NameExistsUnderAssetTypeAsync(
        string name,
        string assetTypeId,
        string? clientId,
        string? excludeId,
        CancellationToken cancellationToken = default)
    {
        var builder = Builders<AssetSubTypeEntity>.Filter;
        var filter = builder.Regex(x => x.SubTypeName, ExactIgnoreCase(name))
            & builder.Eq(x => x.AssetType.Id, assetTypeId)
            & builder.Eq(x => x.ClientId, clientId);

        if (!string.IsNullOrWhiteSpace(excludeId))
        {
            filter &= builder.Ne(x => x.Id, excludeId);
        }

        return await Collection
            .Find(filter)
            .AnyAsync(cancellationToken);
    }

    public async Task<bool> AnyWithAssetTypeAsync(
        string assetTypeId,
        CancellationToken cancellationToken = default)
    {
        return await Collection
            .Find(x => x.AssetType.Id == assetTypeId)
            .AnyAsync(cancellationToken);
    }

    public async Task UpdateAssetTypeAsync(
        string assetTypeId,
        string assetTypeName,
        MasterDataReference? category,
        CancellationToken cancellationToken = default)
    {
        var update = Builders<AssetSubTypeEntity>.Update
            .Set(x => x.AssetType.Name, assetTypeName)
            .Set(x => x.Category, category is null ? null : new MasterDataReference { Id = category.Id, Name = category.Name });

        // A sub-category of the old category no longer fits; keep it only while the category stays the same.
        var builder = Builders<AssetSubTypeEntity>.Filter;
        await Collection.UpdateManyAsync(
            builder.Eq(x => x.AssetType.Id, assetTypeId) & builder.Ne(x => x.Category!.Id, category?.Id),
            Builders<AssetSubTypeEntity>.Update.Set(x => x.SubCategory, null),
            cancellationToken: cancellationToken);

        await Collection.UpdateManyAsync(
            builder.Eq(x => x.AssetType.Id, assetTypeId),
            update,
            cancellationToken: cancellationToken);
    }

    public Task<IReadOnlyDictionary<string, long>> CountRegisteredAssetsAsync(
        CancellationToken cancellationToken = default)
    {
        return RegisteredAssetUsage.CountByAsync(_database, cancellationToken, RegisteredAssetUsage.SubTypeField);
    }

    public async Task CreateIndexesAsync(
        CancellationToken cancellationToken = default)
    {
        var indexes = new[]
        {
            new CreateIndexModel<AssetSubTypeEntity>(
                Builders<AssetSubTypeEntity>.IndexKeys
                    .Ascending(x => x.ClientId)
                    .Ascending(x => x.Code),
                new CreateIndexOptions
                {
                    Name = "ix_master_asset_sub_type_client_code"
                }),
            new CreateIndexModel<AssetSubTypeEntity>(
                Builders<AssetSubTypeEntity>.IndexKeys
                    .Ascending(x => x.AssetType.Id),
                new CreateIndexOptions
                {
                    Name = "ix_master_asset_sub_type_asset_type"
                }),
        };

        await Collection.Indexes.CreateManyAsync(
            indexes,
            cancellationToken);
    }

    private static BsonRegularExpression ExactIgnoreCase(string value)
    {
        return new BsonRegularExpression($"^{Regex.Escape(value.Trim())}$", "i");
    }
}
