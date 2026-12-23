using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.IntegrationEngine.Apis;

public sealed class IntegrationEndpointRepository(IMongoDatabase database)
    : MongoRepository<IntegrationEndpoint>(database.GetCollection<IntegrationEndpoint>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_integration_endpoints";

    private static FilterDefinitionBuilder<IntegrationEndpoint> F => Builders<IntegrationEndpoint>.Filter;

    public static FilterDefinition<IntegrationEndpoint> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<IntegrationEndpoint>> SearchAsync(
        string? clientId, string? systemId, string? status, string? method, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(systemId)) query &= F.Eq(x => x.SystemId, systemId);
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(method)) query &= F.Regex(x => x.Method, MongoText.Exactly(method));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Code, pattern) | F.Regex(x => x.Name, pattern) | F.Regex(x => x.Path, pattern);
        }

        return await Find(query).SortBy(x => x.SystemCode).ThenBy(x => x.Code).ToListAsync(cancellationToken);
    }

    public async Task<IntegrationEndpoint?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<IntegrationEndpoint?> GetByCodeAsync(string code, string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId) & F.Regex(x => x.Code, MongoText.Exactly(code))).FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> CodeTakenAsync(string code, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Code, MongoText.Exactly(code));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    /// <summary>The system's API with this method and path, if there is one.</summary>
    public async Task<IntegrationEndpoint?> ByRouteAsync(string systemId, string method, string path, CancellationToken cancellationToken = default) =>
        await Find(Builders<IntegrationEndpoint>.Filter.Eq(x => x.IsDeleted, false) & Builders<IntegrationEndpoint>.Filter.Eq(x => x.SystemId, systemId)
                   & Builders<IntegrationEndpoint>.Filter.Eq(x => x.Method, method) & Builders<IntegrationEndpoint>.Filter.Eq(x => x.Path, path)).FirstOrDefaultAsync(cancellationToken);

    public Task<long> CountForSystemAsync(string systemId, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.SystemId, systemId), cancellationToken: cancellationToken);

    public Task RecordCallAsync(string id, DateTime at, int? statusCode, bool success, CancellationToken cancellationToken = default) =>
        Collection.UpdateOneAsync(F.Eq(x => x.Id, id), Builders<IntegrationEndpoint>.Update
            .Set(x => x.LastCalledAt, at).Set(x => x.LastStatusCode, statusCode).Inc(x => x.Calls, 1L).Inc(x => x.Failures, success ? 0L : 1L),
            cancellationToken: cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<IntegrationEndpoint>(
                Builders<IntegrationEndpoint>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
                new CreateIndexOptions<IntegrationEndpoint>
                {
                    Name = "ux_platform_integration_endpoint_code", Unique = true, Collation = new Collation("en", strength: CollationStrength.Secondary),
                    PartialFilterExpression = new BsonDocument("is_deleted", false)
                }),
            new CreateIndexModel<IntegrationEndpoint>(Builders<IntegrationEndpoint>.IndexKeys.Ascending(x => x.SystemId), new CreateIndexOptions { Name = "ix_platform_integration_endpoint_system" })
        ], cancellationToken);
}
