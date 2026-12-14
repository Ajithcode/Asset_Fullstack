using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.DocumentEngine.DocumentStorage;

/// <summary>
/// Which documents to list. <c>AccessKeys</c> null: every document of the client (full access); otherwise documents
/// with one of these keys (owner / grant), plus Everyone documents when <c>IncludeEveryone</c>.
/// </summary>
public sealed record DocumentQuery(
    string? ClientId,
    IReadOnlyList<string>? AccessKeys,
    bool IncludeEveryone,
    string? Search = null,
    string? Category = null,
    string? Tag = null,
    string? Status = null,
    DateTime? ExpiresBefore = null,
    IReadOnlyList<string>? OwnerKeys = null,
    IReadOnlyCollection<string>? Ids = null,
    int Limit = 200);

public sealed class PlatformDocumentRepository(IMongoDatabase database)
    : MongoRepository<PlatformDocument>(database.GetCollection<PlatformDocument>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_documents";

    private static readonly Collation IgnoreCase = new("en", strength: CollationStrength.Secondary);

    private static FilterDefinitionBuilder<PlatformDocument> F => Builders<PlatformDocument>.Filter;

    public static FilterDefinition<PlatformDocument> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<PlatformDocument>> SearchAsync(DocumentQuery query, CancellationToken cancellationToken = default)
    {
        var filter = Visible(query.ClientId);
        if (query.AccessKeys is { } keys)
        {
            var allowed = F.AnyIn(x => x.AccessKeys, keys);
            filter &= query.IncludeEveryone ? allowed | F.Eq(x => x.Visibility, DocumentVisibility.Everyone) : allowed;
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = MongoText.Containing(query.Search);
            filter &= F.Regex(x => x.Title, pattern) | F.Regex(x => x.Code, pattern) | F.Regex(x => x.FileName, pattern)
                      | F.Regex(x => x.Description, pattern) | F.Regex("tags", pattern);
        }

        if (!string.IsNullOrWhiteSpace(query.Category)) filter &= F.Regex(x => x.Category, MongoText.Exactly(query.Category));
        if (!string.IsNullOrWhiteSpace(query.Tag)) filter &= F.Regex("tags", MongoText.Exactly(query.Tag));
        if (!string.IsNullOrWhiteSpace(query.Status)) filter &= F.Regex(x => x.Status, MongoText.Exactly(query.Status));
        if (query.ExpiresBefore is { } before) filter &= F.Ne(x => x.ExpiresOn, null) & F.Lt(x => x.ExpiresOn, before);
        if (query.OwnerKeys is { Count: > 0 } owner) filter &= F.AnyIn(x => x.OwnerKeys, owner);
        if (query.Ids is { } ids) filter &= F.In(x => x.Id, ids.Where(MongoObjectId.IsValid));

        var sort = query.ExpiresBefore is null
            ? Builders<PlatformDocument>.Sort.Descending(x => x.UpdatedAt)
            : Builders<PlatformDocument>.Sort.Ascending(x => x.ExpiresOn);
        return await Find(filter).Sort(sort).Limit(Math.Clamp(query.Limit, 1, 1000)).ToListAsync(cancellationToken);
    }

    public async Task<PlatformDocument?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>Categories in use by the client, for pickers.</summary>
    public async Task<IReadOnlyList<string>> CategoriesAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var values = await Collection.DistinctAsync(x => x.Category, Visible(clientId) & F.Ne(x => x.Category, null), cancellationToken: cancellationToken);
        return (await values.ToListAsync(cancellationToken)).Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c!)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<bool> ReplaceIfRevisionAsync(PlatformDocument document, long expectedRevision, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.Id, document.Id) & F.Eq(x => x.Revision, expectedRevision);
        var result = Session is { } session
            ? await Collection.ReplaceOneAsync(session, filter, document, cancellationToken: cancellationToken)
            : await Collection.ReplaceOneAsync(filter, document, cancellationToken: cancellationToken);
        return result.MatchedCount == 1;
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<PlatformDocument>(
                Builders<PlatformDocument>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
                new CreateIndexOptions<PlatformDocument>
                {
                    Name = "ux_platform_document_code", Unique = true, Collation = IgnoreCase,
                    PartialFilterExpression = new BsonDocument("is_deleted", false)
                }),
            new CreateIndexModel<PlatformDocument>(
                Builders<PlatformDocument>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.AccessKeys),
                new CreateIndexOptions { Name = "ix_platform_document_access" }),
            new CreateIndexModel<PlatformDocument>(
                Builders<PlatformDocument>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ExpiresOn),
                new CreateIndexOptions { Name = "ix_platform_document_expires" })
        ], cancellationToken);
}
