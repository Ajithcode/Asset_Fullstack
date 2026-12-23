using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.DocumentEngine.LinkToRecords;

public sealed class DocumentLinkRepository(IMongoDatabase database)
    : MongoRepository<DocumentLink>(database.GetCollection<DocumentLink>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_document_links";

    private static readonly Collation IgnoreCase = new("en", strength: CollationStrength.Secondary);

    private static FilterDefinitionBuilder<DocumentLink> F => Builders<DocumentLink>.Filter;

    private static FilterDefinition<DocumentLink> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    /// <summary>Links of a record (record id optional: every record of the type).</summary>
    public async Task<IReadOnlyList<DocumentLink>> ForRecordAsync(
        string? clientId, string module, string recordType, string? recordId, CancellationToken cancellationToken = default)
    {
        var filter = Visible(clientId) & F.Regex(x => x.Module, MongoText.Exactly(module)) & F.Regex(x => x.RecordType, MongoText.Exactly(recordType));
        if (!string.IsNullOrWhiteSpace(recordId)) filter &= F.Eq(x => x.RecordId, recordId.Trim());
        return await Find(filter).SortByDescending(x => x.LinkedAt).Limit(2000).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<DocumentLink>> ForDocumentAsync(string documentId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.DocumentId, documentId)).SortBy(x => x.Module).ThenBy(x => x.RecordType)
            .ToListAsync(cancellationToken);

    public async Task<DocumentLink?> FindAsync(string documentId, string module, string recordType, string recordId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.DocumentId, documentId) & F.Regex(x => x.Module, MongoText.Exactly(module))
                   & F.Regex(x => x.RecordType, MongoText.Exactly(recordType)) & F.Eq(x => x.RecordId, recordId)).FirstOrDefaultAsync(cancellationToken);

    public async Task<DocumentLink?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<IReadOnlyList<DocumentLink>> ForDocumentsAsync(IReadOnlyCollection<string> documentIds, CancellationToken cancellationToken = default) =>
        documentIds.Count == 0 ? [] : await Find(F.Eq(x => x.IsDeleted, false) & F.In(x => x.DocumentId, documentIds)).Limit(5000).ToListAsync(cancellationToken);

    /// <summary>Ids of documents linked to records of these modules (for module-scoped access).</summary>
    public async Task<IReadOnlyList<string>> DocumentIdsOfModulesAsync(string? clientId, IReadOnlyCollection<string> modules, CancellationToken cancellationToken = default)
    {
        if (modules.Count == 0) return [];
        var filter = Visible(clientId) & F.Or(modules.Select(m => F.Regex(x => x.Module, MongoText.Exactly(m))));
        return await (await Collection.DistinctAsync(x => x.DocumentId, filter, cancellationToken: cancellationToken)).ToListAsync(cancellationToken);
    }

    /// <summary>All of the client's links (for the Link to Records cards and the record picker), newest first.</summary>
    public async Task<IReadOnlyList<DocumentLink>> AllAsync(string? clientId, string? module, string? search, int limit, CancellationToken cancellationToken = default)
    {
        var filter = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(module)) filter &= F.Regex(x => x.Module, MongoText.Exactly(module));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            filter &= F.Regex(x => x.Reference, pattern) | F.Regex(x => x.Title, pattern) | F.Regex(x => x.RecordId, pattern);
        }

        return await Find(filter).SortByDescending(x => x.LinkedAt).Limit(Math.Clamp(limit, 1, 100_000)).ToListAsync(cancellationToken);
    }

    /// <summary>Counts within the running transaction, so links just added or removed in it count.</summary>
    public Task<long> CountForDocumentAsync(string documentId, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.DocumentId, documentId);
        return Session is { } session
            ? Collection.CountDocumentsAsync(session, filter, cancellationToken: cancellationToken)
            : Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);
    }

    public Task SetStatusAsync(string id, string status, string by, CancellationToken cancellationToken = default)
    {
        var update = Builders<DocumentLink>.Update.Set(x => x.Status, status).Set(x => x.UpdatedAt, DateTime.UtcNow).Set(x => x.UpdatedBy, by);
        return Session is { } session
            ? Collection.UpdateOneAsync(session, F.Eq(x => x.Id, id), update, cancellationToken: cancellationToken)
            : Collection.UpdateOneAsync(F.Eq(x => x.Id, id), update, cancellationToken: cancellationToken);
    }

    /// <summary>Removes the link for good (who unlinked it stays in the document's activity).</summary>
    public Task RemoveAsync(string id, CancellationToken cancellationToken = default) =>
        Session is { } session
            ? Collection.DeleteOneAsync(session, F.Eq(x => x.Id, id), cancellationToken: cancellationToken)
            : Collection.DeleteOneAsync(F.Eq(x => x.Id, id), cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<DocumentLink>(
                Builders<DocumentLink>.IndexKeys.Ascending(x => x.DocumentId).Ascending(x => x.Module).Ascending(x => x.RecordType).Ascending(x => x.RecordId),
                new CreateIndexOptions<DocumentLink>
                {
                    Name = "ux_platform_document_link", Unique = true, Collation = IgnoreCase,
                    PartialFilterExpression = new BsonDocument("is_deleted", false)
                }),
            new CreateIndexModel<DocumentLink>(
                Builders<DocumentLink>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Module).Ascending(x => x.RecordType).Ascending(x => x.RecordId),
                new CreateIndexOptions { Name = "ix_platform_document_link_record", Collation = IgnoreCase })
        ], cancellationToken);
}
