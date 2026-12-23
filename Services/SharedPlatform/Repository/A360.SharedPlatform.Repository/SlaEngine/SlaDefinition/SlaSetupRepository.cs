using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.SlaEngine.SlaDefinition;

public sealed class SlaSetupRepository(IMongoDatabase database)
    : MongoRepository<SlaSetup>(database.GetCollection<SlaSetup>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_sla_setup";

    /// <summary>The client's own setup; null until it is first saved.</summary>
    public async Task<SlaSetup?> GetForAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Builders<SlaSetup>.Filter.Eq(x => x.ClientId, clientId)).FirstOrDefaultAsync(cancellationToken);

    /// <summary>The setup in force: the client's own, else the shared one (no client).</summary>
    public async Task<SlaSetup?> InForceAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await GetForAsync(clientId, cancellationToken) ?? (clientId is null ? null : await GetForAsync(null, cancellationToken));

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<SlaSetup>(Builders<SlaSetup>.IndexKeys.Ascending(x => x.ClientId),
                new CreateIndexOptions { Name = "ux_platform_sla_setup_client", Unique = true }),
            cancellationToken: cancellationToken);
}
