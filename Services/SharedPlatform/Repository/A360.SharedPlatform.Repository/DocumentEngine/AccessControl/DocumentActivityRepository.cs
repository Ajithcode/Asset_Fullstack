using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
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

    /// <summary>Links made to a record, changed and removed, newest first (see <see cref="DocumentActivity.RecordKey"/>).</summary>
    public async Task<IReadOnlyList<DocumentActivity>> ForRecordAsync(string? clientId, string recordKey, int limit, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.Record, recordKey);
        if (!string.IsNullOrWhiteSpace(clientId)) filter &= F.Eq(x => x.ClientId, clientId);
        return await Find(filter).SortByDescending(x => x.At).Limit(Math.Clamp(limit, 1, 1000)).ToListAsync(cancellationToken);
    }

    /// <summary>The client's audit trail, newest first: everything done to documents and to the engine's own set-up.</summary>
    public async Task<IReadOnlyList<DocumentActivity>> TrailAsync(
        string? clientId, string? action, string? search, DateTime? from, DateTime? to, int limit, CancellationToken cancellationToken = default)
    {
        var filter = string.IsNullOrWhiteSpace(clientId) ? F.Empty : F.Eq(x => x.ClientId, clientId);
        if (!string.IsNullOrWhiteSpace(action)) filter &= F.Eq(x => x.Action, action.Trim());
        if (from is { } since) filter &= F.Gte(x => x.At, since);
        if (to is { } until) filter &= F.Lt(x => x.At, until);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            filter &= F.Regex(x => x.By, pattern) | F.Regex(x => x.Subject, pattern) | F.Regex(x => x.DocumentCode, pattern) | F.Regex(x => x.Detail, pattern);
        }

        return await Find(filter).SortByDescending(x => x.At).Limit(Math.Clamp(limit, 1, 10_000)).ToListAsync(cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<DocumentActivity>(Builders<DocumentActivity>.IndexKeys.Ascending(x => x.DocumentId).Descending(x => x.At),
                new CreateIndexOptions { Name = "ix_platform_document_activity" }),
            new CreateIndexModel<DocumentActivity>(Builders<DocumentActivity>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.At),
                new CreateIndexOptions { Name = "ix_platform_document_activity_client" }),
            new CreateIndexModel<DocumentActivity>(Builders<DocumentActivity>.IndexKeys.Ascending(x => x.Record).Descending(x => x.At),
                new CreateIndexOptions { Name = "ix_platform_document_activity_record", Sparse = true })
        ], cancellationToken);
}
