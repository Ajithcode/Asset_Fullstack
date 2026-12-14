using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.IotEngine.DeviceIntegration;

public sealed record IotDeviceQuery(
    string? ClientId,
    string? Status = null,
    string? Connectivity = null,
    string? DeviceType = null,
    string? ConnectionId = null,
    string? AssetId = null,
    string? SiteId = null,
    string? SourceModule = null,
    string? RecordId = null,
    string? Search = null,
    int Limit = 500);

public sealed record IotDeviceCounts(long Total, long Active, long Pending, long Online, long Offline, long Never);

/// <summary>What a batch of messages did to a device: one atomic update.</summary>
public sealed record IotDeviceTraffic(string DeviceId, DateTime SeenAt, DateTime OfflineDueAt, long Messages, IReadOnlyDictionary<string, IotLatestValue> NewValues);

public sealed class IotDeviceRepository(IMongoDatabase database)
    : MongoRepository<IotDevice>(database.GetCollection<IotDevice>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_iot_devices";

    private static readonly Collation IgnoreCase = new("en", strength: CollationStrength.Secondary);

    private static FilterDefinitionBuilder<IotDevice> F => Builders<IotDevice>.Filter;

    public static FilterDefinition<IotDevice> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    private static FilterDefinition<IotDevice> Filter(IotDeviceQuery query)
    {
        var filter = Visible(query.ClientId);
        if (!string.IsNullOrWhiteSpace(query.Status)) filter &= F.Regex(x => x.Status, MongoText.Exactly(query.Status));
        if (!string.IsNullOrWhiteSpace(query.Connectivity)) filter &= F.Regex(x => x.Connectivity, MongoText.Exactly(query.Connectivity));
        if (!string.IsNullOrWhiteSpace(query.DeviceType)) filter &= F.Regex(x => x.DeviceType, MongoText.Exactly(query.DeviceType));
        if (!string.IsNullOrWhiteSpace(query.ConnectionId)) filter &= F.Eq(x => x.ConnectionId, query.ConnectionId);
        if (!string.IsNullOrWhiteSpace(query.AssetId)) filter &= F.Eq(x => x.AssetId, query.AssetId.Trim());
        if (!string.IsNullOrWhiteSpace(query.SiteId)) filter &= F.Eq(x => x.SiteId, query.SiteId.Trim());
        if (!string.IsNullOrWhiteSpace(query.SourceModule)) filter &= F.Regex(x => x.SourceModule, MongoText.Exactly(query.SourceModule));
        if (!string.IsNullOrWhiteSpace(query.RecordId)) filter &= F.Eq(x => x.RecordId, query.RecordId.Trim());
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = MongoText.Containing(query.Search);
            filter &= F.Regex(x => x.Number, pattern) | F.Regex(x => x.DeviceKey, pattern) | F.Regex(x => x.Name, pattern)
                      | F.Regex(x => x.AssetCode, pattern) | F.Regex(x => x.SerialNumber, pattern) | F.Regex(x => x.TrackingDeviceId, pattern);
        }

        return filter;
    }

    public async Task<IReadOnlyList<IotDevice>> SearchAsync(IotDeviceQuery query, CancellationToken cancellationToken = default) =>
        await Find(Filter(query)).SortBy(x => x.Number).Limit(Math.Clamp(query.Limit, 1, 2000)).ToListAsync(cancellationToken);

    public async Task<IotDevice?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>The devices of a connection known by these keys (ignoring case), by lower-case key.</summary>
    public async Task<Dictionary<string, IotDevice>> GetByKeysAsync(string connectionId, IEnumerable<string> deviceKeys, CancellationToken cancellationToken = default)
    {
        var keys = deviceKeys.Select(k => k.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var devices = await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ConnectionId, connectionId) & F.In(x => x.DeviceKey, keys),
            new FindOptions { Collation = IgnoreCase }).ToListAsync(cancellationToken);
        return devices.GroupBy(d => d.DeviceKey.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());
    }

    public async Task<bool> KeyTakenAsync(string connectionId, string deviceKey, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ConnectionId, connectionId) & F.Eq(x => x.DeviceKey, deviceKey.Trim());
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query, new FindOptions { Collation = IgnoreCase }).AnyAsync(cancellationToken);
    }

    public Task<long> CountForConnectionAsync(string connectionId, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ConnectionId, connectionId), cancellationToken: cancellationToken);

    public async Task<IotDeviceCounts> CountsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var visible = Visible(clientId);
        Task<long> Count(FilterDefinition<IotDevice> filter) => Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);
        var active = visible & F.Eq(x => x.Status, IotDeviceStatus.Active);
        return new IotDeviceCounts(
            await Count(visible), await Count(active), await Count(visible & F.Eq(x => x.Status, IotDeviceStatus.Pending)),
            await Count(active & F.Eq(x => x.Connectivity, IotConnectivity.Online)), await Count(active & F.Eq(x => x.Connectivity, IotConnectivity.Offline)),
            await Count(active & F.Eq(x => x.Connectivity, IotConnectivity.Never)));
    }

    /// <summary>
    /// Records a batch's traffic: seen now, online, more messages, newer latest values. Returns the device as it was before,
    /// so the caller knows whether it just came back online.
    /// </summary>
    public Task<IotDevice?> RecordTrafficAsync(IotDeviceTraffic traffic, CancellationToken cancellationToken = default)
    {
        var update = Builders<IotDevice>.Update
            .Max(x => x.LastSeenAt, traffic.SeenAt)
            .Max(x => x.OfflineDueAt, traffic.OfflineDueAt)
            .Inc(x => x.MessagesReceived, traffic.Messages)
            .Set(x => x.Connectivity, IotConnectivity.Online)
            .Set(x => x.WentOfflineAt, null);
        foreach (var (key, value) in traffic.NewValues)
        {
            update = update.Set($"last_values.{key}", value);
        }

        return Collection.FindOneAndUpdateAsync<IotDevice?>(F.Eq(x => x.Id, traffic.DeviceId), update,
            new FindOneAndUpdateOptions<IotDevice, IotDevice?> { ReturnDocument = ReturnDocument.Before }, cancellationToken);
    }

    /// <summary>A device that isn't processed (pending / inactive) was still heard from.</summary>
    public Task TouchAsync(string deviceId, DateTime seenAt, CancellationToken cancellationToken = default) =>
        Collection.UpdateOneAsync(F.Eq(x => x.Id, deviceId), Builders<IotDevice>.Update.Max(x => x.LastSeenAt, seenAt), cancellationToken: cancellationToken);

    /// <summary>Active online devices whose silence has lasted past their limit, longest first.</summary>
    public async Task<IReadOnlyList<IotDevice>> OverdueOnlineAsync(DateTime now, int limit, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.Status, IotDeviceStatus.Active) & F.Eq(x => x.Connectivity, IotConnectivity.Online)
                   & F.Lte(x => x.OfflineDueAt, now))
            .SortBy(x => x.OfflineDueAt).Limit(limit).ToListAsync(cancellationToken);

    /// <summary>Marks the device Offline unless a message arrived since it was read.</summary>
    public async Task<bool> MarkOfflineAsync(string deviceId, DateTime? offlineDueAt, DateTime at, CancellationToken cancellationToken = default)
    {
        var result = await Collection.UpdateOneAsync(
            F.Eq(x => x.Id, deviceId) & F.Eq(x => x.Connectivity, IotConnectivity.Online) & F.Eq(x => x.OfflineDueAt, offlineDueAt),
            Builders<IotDevice>.Update.Set(x => x.Connectivity, IotConnectivity.Offline).Set(x => x.WentOfflineAt, at), cancellationToken: cancellationToken);
        return result.ModifiedCount == 1;
    }

    public async Task<IReadOnlyList<string>> DeviceTypesAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        using var cursor = await Collection.DistinctAsync(x => x.DeviceType, Visible(clientId), cancellationToken: cancellationToken);
        return (await cursor.ToListAsync(cancellationToken))
            .Where(t => !string.IsNullOrWhiteSpace(t)).OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<IotDevice>(
                Builders<IotDevice>.IndexKeys.Ascending(x => x.ConnectionId).Ascending(x => x.DeviceKey),
                new CreateIndexOptions<IotDevice>
                {
                    Name = "ux_platform_iot_device_key",
                    Unique = true,
                    Collation = IgnoreCase,
                    PartialFilterExpression = new BsonDocument("is_deleted", false)
                }),
            new CreateIndexModel<IotDevice>(
                Builders<IotDevice>.IndexKeys.Ascending(x => x.Status).Ascending(x => x.Connectivity).Ascending(x => x.OfflineDueAt),
                new CreateIndexOptions { Name = "ix_platform_iot_device_connectivity" }),
            new CreateIndexModel<IotDevice>(
                Builders<IotDevice>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Number),
                new CreateIndexOptions { Name = "ix_platform_iot_device_number" }),
            new CreateIndexModel<IotDevice>(
                Builders<IotDevice>.IndexKeys.Ascending(x => x.AssetId),
                new CreateIndexOptions { Name = "ix_platform_iot_device_asset" })
        ], cancellationToken);
}
