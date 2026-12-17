using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.IntegrationEngine.ThirdPartySystems;

public sealed class IntegrationSystemRepository(IMongoDatabase database)
    : MongoRepository<IntegrationSystem>(database.GetCollection<IntegrationSystem>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_integration_systems";

    private static FilterDefinitionBuilder<IntegrationSystem> F => Builders<IntegrationSystem>.Filter;

    public static FilterDefinition<IntegrationSystem> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<IntegrationSystem>> SearchAsync(
        string? clientId, string? status, string? category, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(category)) query &= F.Regex(x => x.Category, MongoText.Exactly(category));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Code, pattern) | F.Regex(x => x.Name, pattern) | F.Regex(x => x.Vendor, pattern);
        }

        return await Find(query).SortBy(x => x.Code).ToListAsync(cancellationToken);
    }

    public async Task<IntegrationSystem?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>By id or code.</summary>
    public async Task<IntegrationSystem?> FindAsync(string idOrCode, string? clientId, CancellationToken cancellationToken = default) =>
        await GetVisibleAsync(idOrCode, clientId, cancellationToken)
        ?? await Find(Visible(clientId) & F.Regex(x => x.Code, MongoText.Exactly(idOrCode))).FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> CodeTakenAsync(string code, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Code, MongoText.Exactly(code));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    /// <summary>Active systems with a health path not checked since <paramref name="checkedBefore"/>.</summary>
    public async Task<IReadOnlyList<IntegrationSystem>> DueForCheckAsync(DateTime checkedBefore, int limit, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.Status, IntegrationSystemStatus.Active) & F.Ne(x => x.HealthPath, null) & F.Ne(x => x.BaseUrl, null)
                   & (F.Eq(x => x.LastCheckAt, null) | F.Lt(x => x.LastCheckAt, checkedBefore)))
            .SortBy(x => x.LastCheckAt).Limit(limit).ToListAsync(cancellationToken);

    /// <summary>Writes only the health fields (an edit at the same time isn't overwritten).</summary>
    public Task SaveHealthAsync(IntegrationSystem system, CancellationToken cancellationToken = default) =>
        Collection.UpdateOneAsync(F.Eq(x => x.Id, system.Id), Builders<IntegrationSystem>.Update
            .Set(x => x.LastCheckAt, system.LastCheckAt).Set(x => x.LastCheckOk, system.LastCheckOk).Set(x => x.LastCheckMessage, system.LastCheckMessage)
            .Set(x => x.LastLatencyMs, system.LastLatencyMs).Set(x => x.ConsecutiveFailures, system.ConsecutiveFailures).Set(x => x.DownSince, system.DownSince),
            cancellationToken: cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<IntegrationSystem>(
            Builders<IntegrationSystem>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
            new CreateIndexOptions<IntegrationSystem>
            {
                Name = "ux_platform_integration_system_code", Unique = true, Collation = new Collation("en", strength: CollationStrength.Secondary),
                PartialFilterExpression = new BsonDocument("is_deleted", false)
            }), cancellationToken: cancellationToken);
}
