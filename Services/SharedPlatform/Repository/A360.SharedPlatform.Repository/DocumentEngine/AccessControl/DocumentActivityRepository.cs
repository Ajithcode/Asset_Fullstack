using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.DocumentEngine.AccessControl;

public sealed class DocumentActivityRepository(IMongoDatabase database)
    : MongoRepository<DocumentActivity>(database.GetCollection<DocumentActivity>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_document_activity";

    private static FilterDefinitionBuilder<DocumentActivity> F => Builders<DocumentActivity>.Filter;

    public async Task<IReadOnlyList<DocumentActivity>> ForDocumentAsync(string documentId, string? action, int limit, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.DocumentId, documentId);
        if (!string.IsNullOrWhiteSpace(action)) filter &= F.Eq(x => x.Action, action.Trim());
        return await Find(filter).SortByDescending(x => x.At).Limit(Math.Clamp(limit, 1, 1000)).ToListAsync(cancellationToken);
    }

    /// <summary>What happened to these documents, newest first.</summary>
    public async Task<IReadOnlyList<DocumentActivity>> ForDocumentsAsync(IReadOnlyCollection<string> documentIds, int limit, CancellationToken cancellationToken = default) =>
        documentIds.Count == 0
            ? []
            : await Find(F.In(x => x.DocumentId, documentIds)).SortByDescending(x => x.At).Limit(Math.Clamp(limit, 1, 1000)).ToListAsync(cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<DocumentActivity>(Builders<DocumentActivity>.IndexKeys.Ascending(x => x.DocumentId).Descending(x => x.At),
                new CreateIndexOptions { Name = "ix_platform_document_activity" }),
            cancellationToken: cancellationToken);
}
