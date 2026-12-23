using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.NumberingEngine.AutoNumbering;

public sealed class NumberPrefixRepository(IMongoDatabase database)
    : MongoRepository<NumberPrefix>(database.GetCollection<NumberPrefix>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_numbering_prefixes";

    private static FilterDefinitionBuilder<NumberPrefix> F => Builders<NumberPrefix>.Filter;

    private static FilterDefinition<NumberPrefix> Of(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<NumberPrefix>> ListAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Of(clientId)).SortBy(x => x.Module).ThenBy(x => x.Prefix).ToListAsync(cancellationToken);

    public async Task<NumberPrefix?> GetAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Of(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<NumberPrefix>(Builders<NumberPrefix>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Module),
                new CreateIndexOptions { Name = "ix_platform_numbering_prefix_client" }),
            cancellationToken: cancellationToken);
}

public sealed class NumberingSettingsRepository(IMongoDatabase database)
    : MongoRepository<NumberingSettings>(database.GetCollection<NumberingSettings>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_numbering_settings";

    /// <summary>The client's saved settings; null until they are first saved.</summary>
    public async Task<NumberingSettings?> GetForAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Builders<NumberingSettings>.Filter.Eq(x => x.ClientId, clientId)).FirstOrDefaultAsync(cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<NumberingSettings>(Builders<NumberingSettings>.IndexKeys.Ascending(x => x.ClientId),
                new CreateIndexOptions { Name = "ux_platform_numbering_settings_client", Unique = true }),
            cancellationToken: cancellationToken);
}

public sealed class NumberingAuditRepository(IMongoDatabase database)
    : MongoRepository<NumberingAuditEntry>(database.GetCollection<NumberingAuditEntry>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_numbering_audit";

    /// <summary>The client's latest entries, newest first.</summary>
    public async Task<IReadOnlyList<NumberingAuditEntry>> LatestAsync(string? clientId, int limit, CancellationToken cancellationToken = default)
    {
        var f = Builders<NumberingAuditEntry>.Filter;
        return await Find(string.IsNullOrWhiteSpace(clientId) ? f.Empty : f.Eq(x => x.ClientId, clientId))
            .SortByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Limit(limit).ToListAsync(cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<NumberingAuditEntry>(Builders<NumberingAuditEntry>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.CreatedAt),
                new CreateIndexOptions { Name = "ix_platform_numbering_audit_client" }),
            cancellationToken: cancellationToken);
}
