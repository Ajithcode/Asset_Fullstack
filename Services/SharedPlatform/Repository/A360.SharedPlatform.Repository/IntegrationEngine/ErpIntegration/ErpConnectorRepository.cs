using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.IntegrationEngine.ErpIntegration;

public sealed class ErpConnectorRepository(IMongoDatabase database)
    : MongoRepository<ErpConnector>(database.GetCollection<ErpConnector>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_integration_erp_connectors";

    private static FilterDefinitionBuilder<ErpConnector> F => Builders<ErpConnector>.Filter;

    public static FilterDefinition<ErpConnector> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<ErpConnector>> SearchAsync(string? clientId, string? status, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Code, pattern) | F.Regex(x => x.Name, pattern) | F.Regex(x => x.ErpType, pattern);
        }

        return await Find(query).SortBy(x => x.Code).ToListAsync(cancellationToken);
    }

    public async Task<ErpConnector?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>By id or code.</summary>
    public async Task<ErpConnector?> FindAsync(string idOrCode, string? clientId, CancellationToken cancellationToken = default) =>
        await GetVisibleAsync(idOrCode, clientId, cancellationToken)
        ?? await Find(Visible(clientId) & F.Regex(x => x.Code, MongoText.Exactly(idOrCode))).FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> CodeTakenAsync(string code, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Code, MongoText.Exactly(code));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    public Task<long> CountForSystemAsync(string systemId, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.SystemId, systemId), cancellationToken: cancellationToken);

    public Task<long> CountUsingEndpointAsync(string endpointCode, string? clientId, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(Visible(clientId) & F.ElemMatch(x => x.Documents, Builders<ErpDocumentMapping>.Filter.Regex(d => d.EndpointCode, MongoText.Exactly(endpointCode))),
            cancellationToken: cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<ErpConnector>(
            Builders<ErpConnector>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
            new CreateIndexOptions<ErpConnector>
            {
                Name = "ux_platform_integration_erp_connector_code", Unique = true, Collation = new Collation("en", strength: CollationStrength.Secondary),
                PartialFilterExpression = new BsonDocument("is_deleted", false)
            }), cancellationToken: cancellationToken);
}
