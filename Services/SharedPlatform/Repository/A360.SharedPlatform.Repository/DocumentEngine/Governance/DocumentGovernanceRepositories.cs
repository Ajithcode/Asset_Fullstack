using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.DocumentEngine.Governance;

public sealed class DocumentMetadataFieldRepository(IMongoDatabase database)
    : MongoRepository<DocumentMetadataField>(database.GetCollection<DocumentMetadataField>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_document_metadata_fields";

    private static FilterDefinitionBuilder<DocumentMetadataField> F => Builders<DocumentMetadataField>.Filter;

    public async Task<IReadOnlyList<DocumentMetadataField>> ListAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId)).SortBy(x => x.CreatedAt).Limit(500).ToListAsync(cancellationToken);

    public async Task<DocumentMetadataField?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id)
            ? await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>When the fields were last added, changed or removed (removed ones count).</summary>
    public async Task<DateTime?> ChangedAtAsync(string? clientId, CancellationToken cancellationToken = default) =>
        (await Find(F.Eq(x => x.ClientId, clientId)).SortByDescending(x => x.UpdatedAt).FirstOrDefaultAsync(cancellationToken))?.UpdatedAt;

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<DocumentMetadataField>(
            Builders<DocumentMetadataField>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Name),
            new CreateIndexOptions<DocumentMetadataField>
            {
                Name = "ux_platform_document_metadata_field", Unique = true, Collation = new Collation("en", strength: CollationStrength.Secondary),
                PartialFilterExpression = new BsonDocument("is_deleted", false)
            }), cancellationToken: cancellationToken);
}

public sealed class DocumentRetentionRepository(IMongoDatabase database)
    : MongoRepository<DocumentRetentionPolicy>(database.GetCollection<DocumentRetentionPolicy>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_document_retention";

    private static FilterDefinitionBuilder<DocumentRetentionPolicy> F => Builders<DocumentRetentionPolicy>.Filter;

    public async Task<IReadOnlyList<DocumentRetentionPolicy>> ListAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId)).SortBy(x => x.CreatedAt).Limit(500).ToListAsync(cancellationToken);

    public async Task<DocumentRetentionPolicy?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id)
            ? await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<DocumentRetentionPolicy>(
            Builders<DocumentRetentionPolicy>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Name),
            new CreateIndexOptions<DocumentRetentionPolicy>
            {
                Name = "ux_platform_document_retention", Unique = true, Collation = new Collation("en", strength: CollationStrength.Secondary),
                PartialFilterExpression = new BsonDocument("is_deleted", false)
            }), cancellationToken: cancellationToken);
}

public sealed class DocumentOptionsRepository(IMongoDatabase database)
    : MongoRepository<DocumentEngineOptions>(database.GetCollection<DocumentEngineOptions>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_document_settings";

    public async Task<DocumentEngineOptions?> GetAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Builders<DocumentEngineOptions>.Filter.Eq(x => x.ClientId, clientId)).FirstOrDefaultAsync(cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<DocumentEngineOptions>(
            Builders<DocumentEngineOptions>.IndexKeys.Ascending(x => x.ClientId), new CreateIndexOptions { Name = "ux_platform_document_settings", Unique = true }),
            cancellationToken: cancellationToken);
}
