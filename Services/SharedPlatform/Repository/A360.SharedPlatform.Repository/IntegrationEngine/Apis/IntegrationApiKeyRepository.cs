using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.IntegrationEngine.Apis;

public sealed class IntegrationApiKeyRepository(IMongoDatabase database)
    : MongoRepository<IntegrationApiKey>(database.GetCollection<IntegrationApiKey>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_integration_api_keys";

    private static FilterDefinitionBuilder<IntegrationApiKey> F => Builders<IntegrationApiKey>.Filter;

    public static FilterDefinition<IntegrationApiKey> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<IntegrationApiKey>> SearchAsync(string? clientId, string? status, string? systemId, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(systemId)) query &= F.Eq(x => x.SystemId, systemId);
        return await Find(query).SortByDescending(x => x.IssuedAt).ToListAsync(cancellationToken);
    }

    public async Task<IntegrationApiKey?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<IntegrationApiKey?> GetByHashAsync(string keyHash, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.KeyHash, keyHash)).FirstOrDefaultAsync(cancellationToken);

    public Task NoteUseAsync(string id, DateTime at, string? ip, CancellationToken cancellationToken = default) =>
        Collection.UpdateOneAsync(F.Eq(x => x.Id, id), Builders<IntegrationApiKey>.Update.Max(x => x.LastUsedAt, at).Set(x => x.LastUsedIp, ip).Inc(x => x.Uses, 1L),
            cancellationToken: cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<IntegrationApiKey>(
            Builders<IntegrationApiKey>.IndexKeys.Ascending(x => x.KeyHash), new CreateIndexOptions { Name = "ux_platform_integration_api_key", Unique = true }),
            cancellationToken: cancellationToken);
}
