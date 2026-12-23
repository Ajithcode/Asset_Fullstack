using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.SignatureEngine.Compliance;

public sealed class SignerContactRepository(IMongoDatabase database)
    : MongoRepository<SignerContact>(database.GetCollection<SignerContact>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_signer_contacts";

    private static FilterDefinitionBuilder<SignerContact> F => Builders<SignerContact>.Filter;

    private static FilterDefinition<SignerContact> Own(string? clientId) => F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId);

    public async Task<IReadOnlyList<SignerContact>> ListAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Own(clientId)).SortBy(x => x.Name).Limit(2000).ToListAsync(cancellationToken);

    public async Task<SignerContact?> ByEmailAsync(string? clientId, string email, CancellationToken cancellationToken = default) =>
        await Find(Own(clientId) & F.Eq(x => x.Email, email.Trim().ToLowerInvariant())).FirstOrDefaultAsync(cancellationToken);

    public async Task<SignerContact?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Own(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<SignerContact>(
            Builders<SignerContact>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Email),
            new CreateIndexOptions<SignerContact>
            {
                Name = "ux_platform_signer_contact_email", Unique = true, PartialFilterExpression = new BsonDocument("is_deleted", false)
            }), cancellationToken: cancellationToken);
}

public sealed class SignatureOptionsRepository(IMongoDatabase database)
    : MongoRepository<SignatureOptions>(database.GetCollection<SignatureOptions>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_signature_settings";

    public async Task<SignatureOptions?> GetAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Builders<SignatureOptions>.Filter.Eq(x => x.ClientId, clientId)).FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<SignatureOptions>> EveryAsync(CancellationToken cancellationToken = default) =>
        await Find(Builders<SignatureOptions>.Filter.Empty).ToListAsync(cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<SignatureOptions>(
            Builders<SignatureOptions>.IndexKeys.Ascending(x => x.ClientId), new CreateIndexOptions { Name = "ux_platform_signature_settings", Unique = true }),
            cancellationToken: cancellationToken);
}
