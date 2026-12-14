using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.IotEngine.DeviceIntegration;

public sealed class IotConnectionRepository(IMongoDatabase database)
    : MongoRepository<IotConnection>(database.GetCollection<IotConnection>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_iot_connections";

    private static FilterDefinitionBuilder<IotConnection> F => Builders<IotConnection>.Filter;

    public static FilterDefinition<IotConnection> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<IotConnection>> SearchAsync(string? clientId, string? status, string? protocol, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(protocol)) query &= F.Regex(x => x.Protocol, MongoText.Exactly(protocol));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Code, pattern) | F.Regex(x => x.Name, pattern);
        }

        return await Find(query).SortBy(x => x.Code).ToListAsync(cancellationToken);
    }

    public async Task<IotConnection?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>The (not deleted) connection whose key hashes to this.</summary>
    public async Task<IotConnection?> GetByKeyHashAsync(string keyHash, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.KeyHash, keyHash)).FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> CodeTakenAsync(string code, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Code, MongoText.Exactly(code));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    /// <summary>Counts a batch of messages (no read-modify-write, so concurrent batches add up).</summary>
    public Task RecordTrafficAsync(string id, int accepted, int rejected, DateTime at, CancellationToken cancellationToken = default) =>
        Collection.UpdateOneAsync(F.Eq(x => x.Id, id), Builders<IotConnection>.Update
            .Inc(x => x.MessagesAccepted, accepted).Inc(x => x.MessagesRejected, rejected).Max(x => x.LastMessageAt, at), cancellationToken: cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<IotConnection>(
                Builders<IotConnection>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
                new CreateIndexOptions<IotConnection>
                {
                    Name = "ux_platform_iot_connection_code",
                    Unique = true,
                    Collation = new Collation("en", strength: CollationStrength.Secondary),
                    PartialFilterExpression = new BsonDocument("is_deleted", false)
                }),
            new CreateIndexModel<IotConnection>(
                Builders<IotConnection>.IndexKeys.Ascending(x => x.KeyHash),
                new CreateIndexOptions { Name = "ux_platform_iot_connection_key", Unique = true })
        ], cancellationToken);
}
