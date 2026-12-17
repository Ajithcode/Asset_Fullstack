using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.DocumentEngine.DocumentStorage;

public sealed class DocumentFolderRepository(IMongoDatabase database)
    : MongoRepository<DocumentFolder>(database.GetCollection<DocumentFolder>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_document_folders";

    private static readonly Collation IgnoreCase = new("en", strength: CollationStrength.Secondary);

    private static FilterDefinitionBuilder<DocumentFolder> F => Builders<DocumentFolder>.Filter;

    /// <summary>The client's folders and the shared ones.</summary>
    public static FilterDefinition<DocumentFolder> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & (F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null));
    }

    public async Task<IReadOnlyList<DocumentFolder>> ListAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId)).SortBy(x => x.SortOrder).ThenBy(x => x.Name).Limit(5000).ToListAsync(cancellationToken);

    public async Task<DocumentFolder?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>Another folder of the same name under the same parent that the client sees.</summary>
    public async Task<bool> NameTakenAsync(string? clientId, string? parentId, string name, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId) & F.Eq(x => x.ParentId, parentId) & F.Regex(x => x.Name, MongoText.Exactly(name));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    public async Task<bool> HasChildrenAsync(string id, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ParentId, id)).AnyAsync(cancellationToken);

    /// <summary>The folder and every folder below it.</summary>
    public async Task<IReadOnlyList<DocumentFolder>> SubtreeAsync(string id, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & (F.Eq(x => x.Id, id) | F.AnyEq(x => x.AncestorIds, id))).ToListAsync(cancellationToken);

    public async Task<DocumentFolder?> SeededAsync(string seedKey, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.ClientId, null) & F.Eq(x => x.SeedKey, seedKey)).FirstOrDefaultAsync(cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<DocumentFolder>(
                Builders<DocumentFolder>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ParentId).Ascending(x => x.Name),
                new CreateIndexOptions<DocumentFolder>
                {
                    Name = "ux_platform_document_folder_name", Unique = true, Collation = IgnoreCase,
                    PartialFilterExpression = new BsonDocument("is_deleted", false)
                }),
            new CreateIndexModel<DocumentFolder>(Builders<DocumentFolder>.IndexKeys.Ascending(x => x.AncestorIds),
                new CreateIndexOptions { Name = "ix_platform_document_folder_ancestors" })
        ], cancellationToken);
}
