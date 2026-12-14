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
