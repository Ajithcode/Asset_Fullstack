using A360.Repository.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.DocumentEngine.VersionControl;

public sealed class DocumentVersionRepository(IMongoDatabase database)
    : MongoRepository<DocumentVersion>(database.GetCollection<DocumentVersion>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_document_versions";

    private static FilterDefinitionBuilder<DocumentVersion> F => Builders<DocumentVersion>.Filter;

    /// <summary>The document's versions, newest first.</summary>
    public async Task<IReadOnlyList<DocumentVersion>> ForDocumentAsync(string documentId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.DocumentId, documentId) & F.Eq(x => x.IsDeleted, false)).SortByDescending(x => x.Number).ToListAsync(cancellationToken);

    public async Task<DocumentVersion?> GetAsync(string documentId, int number, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.DocumentId, documentId) & F.Eq(x => x.Number, number) & F.Eq(x => x.IsDeleted, false)).FirstOrDefaultAsync(cancellationToken);

    /// <summary>The newest version (highest number), current or not. The next number and label follow the newest one, deleted or not.</summary>
    public async Task<DocumentVersion?> LatestAsync(string documentId, CancellationToken cancellationToken = default, bool deletedToo = false) =>
        await Find(deletedToo ? F.Eq(x => x.DocumentId, documentId) : F.Eq(x => x.DocumentId, documentId) & F.Eq(x => x.IsDeleted, false))
            .SortByDescending(x => x.Number).FirstOrDefaultAsync(cancellationToken);

    /// <summary>The version saved last by the client.</summary>
    public async Task<DocumentVersion?> NewestAsync(string? clientId, IReadOnlyCollection<string> without, CancellationToken cancellationToken = default) =>
        await Find(Mine(clientId, without)).SortByDescending(x => x.UploadedAt).FirstOrDefaultAsync(cancellationToken);

    private static FilterDefinition<DocumentVersion> Mine(string? clientId, IReadOnlyCollection<string>? without)
    {
        var filter = F.Eq(x => x.IsDeleted, false);
        if (!string.IsNullOrWhiteSpace(clientId)) filter &= F.Eq(x => x.ClientId, clientId);
        return without is { Count: > 0 } ? filter & F.Nin(x => x.DocumentId, without) : filter;
    }

    /// <summary>True when the version was signed, or someone is asked to sign it (Signature Engine).</summary>
    public async Task<bool> SignedAsync(string documentId, int number, CancellationToken cancellationToken = default)
    {
        var f = Builders<BsonDocument>.Filter;
        var subject = f.Eq("subject.document_id", documentId) & f.Eq("subject.document_version", number) & f.Ne("is_deleted", true);
        return await database.GetCollection<BsonDocument>("platform_signatures").Find(subject).AnyAsync(cancellationToken)
               || await database.GetCollection<BsonDocument>("platform_signature_requests")
                   .Find(subject & f.In("status", new[] { "Pending", "InProgress" })).AnyAsync(cancellationToken);
    }

    /// <summary>Puts a version away, takes it back, or deletes it.</summary>
    public Task SetPlaceAsync(DocumentVersion version, CancellationToken cancellationToken = default)
    {
        var update = Builders<DocumentVersion>.Update.Set(x => x.Archived, version.Archived).Set(x => x.IsDeleted, version.IsDeleted)
            .Set(x => x.UpdatedAt, version.UpdatedAt).Set(x => x.UpdatedBy, version.UpdatedBy);
        return Session is { } session
            ? Collection.UpdateOneAsync(session, F.Eq(x => x.Id, version.Id), update, cancellationToken: cancellationToken)
            : Collection.UpdateOneAsync(F.Eq(x => x.Id, version.Id), update, cancellationToken: cancellationToken);
    }

    /// <summary>Versions in all, documents with more than one version, versions waiting for approval; not of the documents <paramref name="without"/>.</summary>
    public async Task<(long Versions, long DocumentsWithVersions, long Pending)> FiguresAsync(
        string? clientId, CancellationToken cancellationToken = default, IReadOnlyCollection<string>? without = null)
    {
        var mine = Mine(clientId, without);
        var total = await Collection.CountDocumentsAsync(mine, cancellationToken: cancellationToken);
        var pending = await Collection.CountDocumentsAsync(mine & F.Eq(x => x.ApprovalStatus, DocumentApprovalStatus.Pending), cancellationToken: cancellationToken);
        var many = await Collection.Aggregate().Match(mine).Group(x => x.DocumentId, g => new { Id = g.Key, Count = g.Count() })
            .Match(x => x.Count > 1).Count().FirstOrDefaultAsync(cancellationToken);
        return (total, many?.Count ?? 0, pending);
    }

    /// <summary>Versions waiting for approval, oldest first.</summary>
    public async Task<IReadOnlyList<DocumentVersion>> PendingAsync(string? clientId, int limit, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.ApprovalStatus, DocumentApprovalStatus.Pending) & F.Eq(x => x.IsDeleted, false);
        if (!string.IsNullOrWhiteSpace(clientId)) filter &= F.Eq(x => x.ClientId, clientId);
        return await Find(filter).SortBy(x => x.UploadedAt).Limit(Math.Clamp(limit, 1, 1000)).ToListAsync(cancellationToken);
    }

    /// <summary>Saves a version's approval (versions are otherwise never changed).</summary>
    public Task SetApprovalAsync(DocumentVersion version, CancellationToken cancellationToken = default)
    {
        var update = Builders<DocumentVersion>.Update.Set(x => x.ApprovalStatus, version.ApprovalStatus).Set(x => x.DecidedBy, version.DecidedBy)
            .Set(x => x.DecidedAt, version.DecidedAt).Set(x => x.DecisionComment, version.DecisionComment).Set(x => x.Status, version.Status)
            .Set(x => x.Archived, version.Archived);
        return Session is { } session
            ? Collection.UpdateOneAsync(session, F.Eq(x => x.Id, version.Id), update, cancellationToken: cancellationToken)
            : Collection.UpdateOneAsync(F.Eq(x => x.Id, version.Id), update, cancellationToken: cancellationToken);
    }

    /// <summary>Marks every other version of the document Superseded, and puts them away when <paramref name="archive"/>.</summary>
    public Task SupersedeOthersAsync(string documentId, string currentId, CancellationToken cancellationToken = default, bool archive = false)
    {
        var filter = F.Eq(x => x.DocumentId, documentId) & F.Ne(x => x.Id, currentId) & F.Eq(x => x.Status, DocumentVersionStatus.Current);
        var update = Builders<DocumentVersion>.Update.Set(x => x.Status, DocumentVersionStatus.Superseded);
        if (archive) update = update.Set(x => x.Archived, true);
        return Session is { } session
            ? Collection.UpdateManyAsync(session, filter, update, cancellationToken: cancellationToken)
            : Collection.UpdateManyAsync(filter, update, cancellationToken: cancellationToken);
    }

    /// <summary>True while another version still uses the file (restored versions share it).</summary>
    public async Task<bool> FileInUseAsync(string fileId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.FileId, fileId)).AnyAsync(cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<DocumentVersion>(
                Builders<DocumentVersion>.IndexKeys.Ascending(x => x.DocumentId).Ascending(x => x.Number),
                new CreateIndexOptions { Name = "ux_platform_document_version_number", Unique = true }),
            new CreateIndexModel<DocumentVersion>(
                Builders<DocumentVersion>.IndexKeys.Ascending(x => x.FileId),
                new CreateIndexOptions { Name = "ix_platform_document_version_file" })
        ], cancellationToken);
}
