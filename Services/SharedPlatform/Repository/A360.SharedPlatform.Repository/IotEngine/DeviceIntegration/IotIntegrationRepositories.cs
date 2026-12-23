using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using A360.SharedPlatform.Repository.IotEngine.DataProcessing;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.IotEngine.DeviceIntegration;

public sealed record IotLogQuery(
    string? ClientId, string? ConnectionId = null, string? DeviceId = null, string? Kind = null, string? Level = null, DateTime? From = null, DateTime? To = null,
    string? Search = null);

/// <summary>Integration Logs; entries expire <c>retentionDays</c> after they were written (TTL).</summary>
public sealed class IotIntegrationLogRepository(IMongoDatabase database, int retentionDays = 30) : IMongoIndexConfigurator
{
    public const string CollectionName = "platform_iot_integration_logs";

    private IMongoCollection<IotIntegrationLog> Collection { get; } = database.GetCollection<IotIntegrationLog>(CollectionName);

    private static FilterDefinitionBuilder<IotIntegrationLog> F => Builders<IotIntegrationLog>.Filter;

    public Task AddAsync(IotIntegrationLog entry, CancellationToken cancellationToken = default)
    {
        entry.Id ??= MongoObjectId.Create();
        return Collection.InsertOneAsync(entry, cancellationToken: cancellationToken);
    }

    private static FilterDefinition<IotIntegrationLog> Filter(IotLogQuery query)
    {
        var filter = F.Empty;
        if (!string.IsNullOrWhiteSpace(query.ClientId)) filter &= F.Eq(x => x.ClientId, query.ClientId);
        if (!string.IsNullOrWhiteSpace(query.ConnectionId)) filter &= F.Eq(x => x.ConnectionId, query.ConnectionId);
        if (!string.IsNullOrWhiteSpace(query.DeviceId)) filter &= F.Eq(x => x.DeviceId, query.DeviceId);
        if (!string.IsNullOrWhiteSpace(query.Kind)) filter &= F.Regex(x => x.Kind, MongoText.Exactly(query.Kind));
        if (!string.IsNullOrWhiteSpace(query.Level)) filter &= F.Regex(x => x.Level, MongoText.Exactly(query.Level));
        if (query.From is { } from) filter &= F.Gte(x => x.At, from);
        if (query.To is { } to) filter &= F.Lt(x => x.At, to);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = MongoText.Containing(query.Search);
            filter &= F.Regex(x => x.Message, pattern) | F.Regex(x => x.ConnectionCode, pattern) | F.Regex(x => x.DeviceNumber, pattern) | F.Regex(x => x.Actor, pattern);
        }

        return filter;
    }

    /// <summary>Newest first, a page at a time, with the total.</summary>
    public async Task<(IReadOnlyList<IotIntegrationLog> Items, long Total)> SearchAsync(IotLogQuery query, int skip, int take, CancellationToken cancellationToken = default)
    {
        var filter = Filter(query);
        var items = await Collection.Find(filter).SortByDescending(x => x.At).ThenByDescending(x => x.Id).Skip(Math.Max(0, skip)).Limit(Math.Clamp(take, 1, 500))
            .ToListAsync(cancellationToken);
        return (items, await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken));
    }

    public async Task<Dictionary<string, long>> CountByLevelAsync(string? clientId, DateTime from, CancellationToken cancellationToken = default)
    {
        var filter = F.Gte(x => x.At, from);
        if (!string.IsNullOrWhiteSpace(clientId)) filter &= F.Eq(x => x.ClientId, clientId);
        var rows = await Collection.Aggregate().Match(filter).Group(x => x.Level, g => new { Level = g.Key, Count = g.LongCount() }).ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.Level, r => r.Count);
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        await Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<IotIntegrationLog>(Builders<IotIntegrationLog>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.At),
                new CreateIndexOptions { Name = "ix_platform_iot_log_client_at" }),
            new CreateIndexModel<IotIntegrationLog>(Builders<IotIntegrationLog>.IndexKeys.Ascending(x => x.ConnectionId).Descending(x => x.At),
                new CreateIndexOptions { Name = "ix_platform_iot_log_connection_at" })
        ], cancellationToken);
        await IotTtl.EnsureAsync<IotIntegrationLog>(database, CollectionName, "ttl_platform_iot_log_at", "at", retentionDays, cancellationToken);
    }
}

/// <summary>IoT Engine › Settings, one document per client.</summary>
public sealed class IotClientSettingsRepository(IMongoDatabase database)
    : MongoRepository<IotClientSettings>(database.GetCollection<IotClientSettings>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_iot_settings";

    private static FilterDefinitionBuilder<IotClientSettings> F => Builders<IotClientSettings>.Filter;

    private static FilterDefinition<IotClientSettings> Of(string? clientId) =>
        F.Eq(x => x.IsDeleted, false) & (string.IsNullOrWhiteSpace(clientId) ? F.Eq(x => x.ClientId, null) : F.Eq(x => x.ClientId, clientId));

    public async Task<IotClientSettings?> GetAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Of(clientId)).FirstOrDefaultAsync(cancellationToken);

    /// <summary>Every client that saved settings.</summary>
    public async Task<IReadOnlyList<IotClientSettings>> AllAsync(CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false)).ToListAsync(cancellationToken);

    /// <summary>Saves the client's settings (one document per client).</summary>
    public async Task<IotClientSettings> SaveAsync(IotClientSettings settings, CancellationToken cancellationToken = default)
    {
        settings.Id ??= MongoObjectId.Create();
        await Collection.ReplaceOneAsync(Of(settings.ClientId), settings, new ReplaceOptions { IsUpsert = true }, cancellationToken);
        return settings;
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<IotClientSettings>(Builders<IotClientSettings>.IndexKeys.Ascending(x => x.ClientId),
            new CreateIndexOptions<IotClientSettings>
            {
                Name = "ux_platform_iot_settings_client", Unique = true, PartialFilterExpression = new BsonDocument("is_deleted", false)
            }), cancellationToken: cancellationToken);
}
