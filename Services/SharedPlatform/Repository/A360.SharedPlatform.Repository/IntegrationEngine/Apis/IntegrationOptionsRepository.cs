using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.IntegrationEngine.Apis;

/// <summary>Engine settings, one record per client.</summary>
public sealed class IntegrationOptionsRepository(IMongoDatabase database)
    : MongoRepository<IntegrationOptions>(database.GetCollection<IntegrationOptions>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_integration_options";

    private static FilterDefinitionBuilder<IntegrationOptions> F => Builders<IntegrationOptions>.Filter;

    public async Task<IntegrationOptions?> SavedAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.ClientId, clientId)).FirstOrDefaultAsync(cancellationToken);

    /// <summary>The client's settings, or the defaults.</summary>
    public async Task<IntegrationOptions> InForceAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await SavedAsync(clientId, cancellationToken) ?? new IntegrationOptions { ClientId = clientId };

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<IntegrationOptions>(Builders<IntegrationOptions>.IndexKeys.Ascending(x => x.ClientId),
            new CreateIndexOptions { Name = "ux_platform_integration_options_client", Unique = true }), cancellationToken: cancellationToken);
}
