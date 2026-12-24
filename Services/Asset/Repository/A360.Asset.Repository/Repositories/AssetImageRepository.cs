using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using A360.Asset.Domain.Entities;
using A360.Repository.Repositories;

namespace A360.Asset.Repository.Repositories;

public sealed class AssetImageRepository
    : MongoRepository<AssetImage>, IAssetImageRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "AssetImage";

    public const int DefaultPageSize = 10;
    public const int MaxPageSize = 200;

    public AssetImageRepository(IMongoDatabase database)
        : base(database.GetCollection<AssetImage>(CollectionName))
    {
    }

    public async Task<AssetImageQueryResult> QueryAsync(AssetImageQuery query, CancellationToken cancellationToken = default)
    {
        var filters = new List<FilterDefinition<AssetImage>>
        {
            Builders<AssetImage>.Filter.Eq(image => image.IsDeleted, false)
        };

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(query.Search.Trim()), "i");
            filters.Add(Builders<AssetImage>.Filter.Or(
                Builders<AssetImage>.Filter.Regex(image => image.ImageName, pattern),
                Builders<AssetImage>.Filter.Regex(image => image.FileName, pattern),
                Builders<AssetImage>.Filter.Regex(image => image.AssetName, pattern),
                Builders<AssetImage>.Filter.Regex(image => image.AssetTag, pattern),
                Builders<AssetImage>.Filter.Regex(image => image.AssetRegistrationId, pattern),
                Builders<AssetImage>.Filter.Regex(image => image.Location, pattern),
                Builders<AssetImage>.Filter.Regex("tags", pattern)));
        }

        AddEquals(filters, image => image.AssetRegistrationId, query.AssetRegistrationId);
        AddEquals(filters, image => image.ImageType, query.ImageType);
        AddEquals(filters, image => image.CreatedBy, query.UploadedBy);
        AddEquals(filters, image => image.Source, query.Source);

        // "asset" means asset-level images only (no component).
        if (string.Equals(query.Component?.Trim(), "asset", StringComparison.OrdinalIgnoreCase))
        {
            filters.Add(Builders<AssetImage>.Filter.Or(
                Builders<AssetImage>.Filter.Eq(image => image.Component, null),
                Builders<AssetImage>.Filter.Eq(image => image.Component, string.Empty)));
        }
        else
        {
            AddEquals(filters, image => image.Component, query.Component);
        }

        if (!string.IsNullOrWhiteSpace(query.Tag))
        {
            filters.Add(Builders<AssetImage>.Filter.Regex("tags", new BsonRegularExpression($"^{Regex.Escape(query.Tag.Trim())}$", "i")));
        }

        if (query.UploadedFrom is not null)
        {
            filters.Add(Builders<AssetImage>.Filter.Gte(image => image.CreatedAt, query.UploadedFrom.Value));
        }

        // A date without a time includes that whole day.
        if (query.UploadedTo is not null)
        {
            var until = query.UploadedTo.Value.TimeOfDay == TimeSpan.Zero ? query.UploadedTo.Value.AddDays(1) : query.UploadedTo.Value;
            filters.Add(Builders<AssetImage>.Filter.Lt(image => image.CreatedAt, until));
        }

        var filter = Builders<AssetImage>.Filter.And(filters);

        var page = query.Page < 1 ? 1 : query.Page;
        var pageSize = query.PageSize is < 1 or > MaxPageSize ? DefaultPageSize : query.PageSize;

        var items = await Collection
            .Find(filter)
            .Sort(Builders<AssetImage>.Sort.Descending(image => image.CreatedAt).Ascending(image => image.Id))
            .Skip((page - 1) * pageSize)
            .Limit(pageSize)
            .ToListAsync(cancellationToken);

        var totalCount = await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);

        return new AssetImageQueryResult(items, totalCount);
    }

    public async Task<IReadOnlyCollection<AssetImage>> GetFilterFieldsAsync(string? assetRegistrationId, CancellationToken cancellationToken = default)
    {
        var filter = Builders<AssetImage>.Filter.Eq(image => image.IsDeleted, false);
        if (!string.IsNullOrWhiteSpace(assetRegistrationId))
        {
            filter &= Builders<AssetImage>.Filter.Eq(image => image.AssetRegistrationId, assetRegistrationId.Trim());
        }

        return await Collection
            .Find(filter)
            .Project<AssetImage>(Builders<AssetImage>.Projection
                .Include(image => image.ImageType)
                .Include(image => image.Tags)
                .Include(image => image.CreatedBy)
                .Include(image => image.Source)
                .Include(image => image.Component))
            .ToListAsync(cancellationToken);
    }

    public async Task SetPrimaryAsync(string assetRegistrationId, string imageId, string? updatedBy, CancellationToken cancellationToken = default)
    {
        var builder = Builders<AssetImage>.Filter;
        var now = DateTime.UtcNow;
        await Collection.UpdateManyAsync(
            builder.And(
                builder.Eq(image => image.AssetRegistrationId, assetRegistrationId.Trim()),
                builder.Eq(image => image.IsPrimary, true),
                builder.Ne(image => image.Id, imageId)),
            Builders<AssetImage>.Update.Set(image => image.IsPrimary, false),
            cancellationToken: cancellationToken);
        await Collection.UpdateOneAsync(
            builder.Eq(image => image.Id, imageId),
            Builders<AssetImage>.Update
                .Set(image => image.IsPrimary, true)
                .Set(image => image.UpdatedBy, updatedBy)
                .Set(image => image.UpdatedAt, now),
            cancellationToken: cancellationToken);
    }

    public async Task<IReadOnlyCollection<AssetImage>> GetByAssetRegistrationIdAsync(string assetRegistrationId, CancellationToken cancellationToken = default)
    {
        var filter = Builders<AssetImage>.Filter.And(
            Builders<AssetImage>.Filter.Eq(image => image.AssetRegistrationId, assetRegistrationId.Trim()),
            Builders<AssetImage>.Filter.Eq(image => image.IsDeleted, false));

        return await Collection
            .Find(filter)
            .Sort(Builders<AssetImage>.Sort.Descending(image => image.CreatedAt).Ascending(image => image.Id))
            .ToListAsync(cancellationToken);
    }

    private static void AddEquals(
        List<FilterDefinition<AssetImage>> filters,
        System.Linq.Expressions.Expression<Func<AssetImage, string?>> field,
        string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            filters.Add(Builders<AssetImage>.Filter.Eq(field, value.Trim()));
        }
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        var indexes = new[]
        {
            new CreateIndexModel<AssetImage>(
                Builders<AssetImage>.IndexKeys
                    .Ascending(image => image.AssetRegistrationId)
                    .Descending(image => image.CreatedAt),
                new CreateIndexOptions { Name = "ix_asset_image_asset_registration_id_created_at" }),
            new CreateIndexModel<AssetImage>(
                Builders<AssetImage>.IndexKeys.Descending(image => image.CreatedAt),
                new CreateIndexOptions { Name = "ix_asset_image_created_at" })
        };

        await Collection.Indexes.CreateManyAsync(indexes, cancellationToken);
    }
}
