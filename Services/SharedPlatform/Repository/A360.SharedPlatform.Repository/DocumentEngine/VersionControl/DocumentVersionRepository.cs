using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.DocumentEngine.VersionControl;

public sealed class DocumentVersionRepository(IMongoDatabase database)
    : MongoRepository<DocumentVersion>(database.GetCollection<DocumentVersion>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_document_versions";

    private static FilterDefinitionBuilder<DocumentVersion> F => Builders<DocumentVersion>.Filter;

    /// <summary>The document's versions, newest first.</summary>
    public async Task<IReadOnlyList<DocumentVersion>> ForDocumentAsync(string documentId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.DocumentId, documentId)).SortByDescending(x => x.Number).ToListAsync(cancellationToken);

    public async Task<DocumentVersion?> GetAsync(string documentId, int number, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.DocumentId, documentId) & F.Eq(x => x.Number, number)).FirstOrDefaultAsync(cancellationToken);

    /// <summary>The newest version (highest number), current or not.</summary>
    public async Task<DocumentVersion?> LatestAsync(string documentId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.DocumentId, documentId)).SortByDescending(x => x.Number).FirstOrDefaultAsync(cancellationToken);

    /// <summary>Versions in all, documents with more than one version, versions waiting for approval.</summary>
    public async Task<(long Versions, long DocumentsWithVersions, long Pending)> FiguresAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var mine = string.IsNullOrWhiteSpace(clientId) ? F.Empty : F.Eq(x => x.ClientId, clientId);
        var total = await Collection.CountDocumentsAsync(mine, cancellationToken: cancellationToken);
        var pending = await Collection.CountDocumentsAsync(mine & F.Eq(x => x.ApprovalStatus, DocumentApprovalStatus.Pending), cancellationToken: cancellationToken);
        var many = await Collection.Aggregate().Match(mine).Group(x => x.DocumentId, g => new { Id = g.Key, Count = g.Count() })
            .Match(x => x.Count > 1).Count().FirstOrDefaultAsync(cancellationToken);
        return (total, many?.Count ?? 0, pending);
    }

    /// <summary>Versions waiting for approval, oldest first.</summary>
    public async Task<IReadOnlyList<DocumentVersion>> PendingAsync(string? clientId, int limit, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.ApprovalStatus, DocumentApprovalStatus.Pending);
        if (!string.IsNullOrWhiteSpace(clientId)) filter &= F.Eq(x => x.ClientId, clientId);
        return await Find(filter).SortBy(x => x.UploadedAt).Limit(Math.Clamp(limit, 1, 1000)).ToListAsync(cancellationToken);
    }

    /// <summary>Saves a version's approval (versions are otherwise never changed).</summary>
    public Task SetApprovalAsync(DocumentVersion version, CancellationToken cancellationToken = default)
    {
        var update = Builders<DocumentVersion>.Update.Set(x => x.ApprovalStatus, version.ApprovalStatus).Set(x => x.DecidedBy, version.DecidedBy)
            .Set(x => x.DecidedAt, version.DecidedAt).Set(x => x.DecisionComment, version.DecisionComment).Set(x => x.Status, version.Status);
        return Session is { } session
            ? Collection.UpdateOneAsync(session, F.Eq(x => x.Id, version.Id), update, cancellationToken: cancellationToken)
            : Collection.UpdateOneAsync(F.Eq(x => x.Id, version.Id), update, cancellationToken: cancellationToken);
    }

    /// <summary>Marks every other version of the document Superseded.</summary>
    public Task SupersedeOthersAsync(string documentId, string currentId, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.DocumentId, documentId) & F.Ne(x => x.Id, currentId) & F.Eq(x => x.Status, DocumentVersionStatus.Current);
        var update = Builders<DocumentVersion>.Update.Set(x => x.Status, DocumentVersionStatus.Superseded);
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
