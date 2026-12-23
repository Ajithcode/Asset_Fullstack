using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.SignatureEngine.DigitalSignature;

public sealed class ElectronicSignatureRepository(IMongoDatabase database)
    : MongoRepository<ElectronicSignature>(database.GetCollection<ElectronicSignature>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_signatures";

    private static FilterDefinitionBuilder<ElectronicSignature> F => Builders<ElectronicSignature>.Filter;

    public static FilterDefinition<ElectronicSignature> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<ElectronicSignature>> ForSubjectAsync(string? clientId, SubjectQuery subject, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId) & subject.Filter<ElectronicSignature>()).SortBy(x => x.SignedAt).Limit(1000).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ElectronicSignature>> BySignerAsync(string? clientId, IReadOnlyList<string> keys, int limit, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId) & F.AnyIn(x => x.SignerKeys, keys)).SortByDescending(x => x.SignedAt).Limit(Math.Clamp(limit, 1, 1000)).ToListAsync(cancellationToken);

    /// <summary>The signer's valid signature with this meaning on the same content (and request).</summary>
    public async Task<ElectronicSignature?> ExistingAsync(
        string subjectKey, string contentHash, IReadOnlyList<string> signerKeys, string meaning, string? requestId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq("subject.key", subjectKey) & F.Eq("subject.content_hash", contentHash)
                   & F.AnyIn(x => x.SignerKeys, signerKeys) & F.Eq(x => x.Meaning, meaning) & F.Eq(x => x.RequestId, requestId)
                   & F.Eq(x => x.Status, SignatureStatus.Valid)).FirstOrDefaultAsync(cancellationToken);

    public async Task<ElectronicSignature?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>Signatures made (revoked ones left out).</summary>
    public Task<long> CountAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var query = Builders<ElectronicSignature>.Filter.Eq(x => x.IsDeleted, false) & Builders<ElectronicSignature>.Filter.Ne(x => x.Status, SignatureStatus.Revoked);
        if (!string.IsNullOrWhiteSpace(clientId)) query &= Builders<ElectronicSignature>.Filter.Eq(x => x.ClientId, clientId);
        return Collection.CountDocumentsAsync(query, cancellationToken: cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<ElectronicSignature>(Builders<ElectronicSignature>.IndexKeys.Ascending(x => x.ClientId).Ascending("subject.key"),
                new CreateIndexOptions { Name = "ix_platform_signature_subject" }),
            new CreateIndexModel<ElectronicSignature>(Builders<ElectronicSignature>.IndexKeys.Ascending(x => x.ClientId).Ascending("subject.document_id"),
                new CreateIndexOptions { Name = "ix_platform_signature_document" }),
            new CreateIndexModel<ElectronicSignature>(Builders<ElectronicSignature>.IndexKeys.Ascending(x => x.SignerKeys).Descending(x => x.SignedAt),
                new CreateIndexOptions { Name = "ix_platform_signature_signer" })
        ], cancellationToken);
}

public sealed class SignatureProfileRepository(IMongoDatabase database)
    : MongoRepository<SignatureProfile>(database.GetCollection<SignatureProfile>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_signature_profiles";

    /// <summary>The profile of the person known by any of these "user:…" keys.</summary>
    public async Task<SignatureProfile?> ForAsync(IReadOnlyList<string> keys, CancellationToken cancellationToken = default) =>
        keys.Count == 0 ? null
            : await Find(Builders<SignatureProfile>.Filter.Eq(x => x.IsDeleted, false) & Builders<SignatureProfile>.Filter.AnyIn(x => x.UserKeys, keys))
                .FirstOrDefaultAsync(cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<SignatureProfile>(Builders<SignatureProfile>.IndexKeys.Ascending(x => x.UserKeys),
            new CreateIndexOptions { Name = "ix_platform_signature_profile_user" }), cancellationToken: cancellationToken);
}
