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

    /// <summary>Counts within the running transaction, so links just added or removed in it count.</summary>
    public Task<long> CountForDocumentAsync(string documentId, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.DocumentId, documentId);
        return Session is { } session
            ? Collection.CountDocumentsAsync(session, filter, cancellationToken: cancellationToken)
            : Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);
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
