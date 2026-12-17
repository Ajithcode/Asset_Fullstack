using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.IotEngine.EventManagement;

public sealed record IotEventQuery(
    string? ClientId,
    string? Status = null,
    string? Kind = null,
    string? Severity = null,
    string? DeviceId = null,
    string? AssetId = null,
    string? RuleId = null,
    string? Search = null,
    DateTime? From = null,
    DateTime? To = null,
    IReadOnlyCollection<string>? RecipientKeys = null,
    bool UnresolvedOnly = false,
    int Limit = 200);

public sealed class IotEventRepository(IMongoDatabase database)
    : MongoRepository<IotEvent>(database.GetCollection<IotEvent>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_iot_events";

    private static FilterDefinitionBuilder<IotEvent> F => Builders<IotEvent>.Filter;

    public static FilterDefinition<IotEvent> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IotEvent?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    private static FilterDefinition<IotEvent> Filter(IotEventQuery query)
    {
        var filter = Visible(query.ClientId);
        if (!string.IsNullOrWhiteSpace(query.Status)) filter &= F.Regex(x => x.Status, MongoText.Exactly(query.Status));
        if (!string.IsNullOrWhiteSpace(query.Kind)) filter &= F.Regex(x => x.Kind, MongoText.Exactly(query.Kind));
        if (!string.IsNullOrWhiteSpace(query.Severity)) filter &= F.Regex(x => x.Severity, MongoText.Exactly(query.Severity));
        if (!string.IsNullOrWhiteSpace(query.DeviceId)) filter &= F.Eq(x => x.DeviceId, query.DeviceId);
        if (!string.IsNullOrWhiteSpace(query.AssetId)) filter &= F.Eq(x => x.AssetId, query.AssetId);
        if (!string.IsNullOrWhiteSpace(query.RuleId)) filter &= F.Eq(x => x.RuleId, query.RuleId);
        if (query.From is { } from) filter &= F.Gte(x => x.RaisedAt, from);
        if (query.To is { } to) filter &= F.Lt(x => x.RaisedAt, to);
        if (query.RecipientKeys is not null) filter &= F.AnyIn(x => x.RecipientKeys, query.RecipientKeys);
        if (query.UnresolvedOnly) filter &= F.In(x => x.Status, IotEventStatus.Unresolved);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = MongoText.Containing(query.Search);
            filter &= F.Regex(x => x.Number, pattern) | F.Regex(x => x.Title, pattern) | F.Regex(x => x.DeviceNumber, pattern)
                      | F.Regex(x => x.DeviceKey, pattern) | F.Regex(x => x.AssetCode, pattern);
        }

        return filter;
    }

    public async Task<IReadOnlyList<IotEvent>> SearchAsync(IotEventQuery query, CancellationToken cancellationToken = default) =>
        await Find(Filter(query)).SortByDescending(x => x.LastOccurredAt).Limit(Math.Clamp(query.Limit, 1, 1000)).ToListAsync(cancellationToken);

    public async Task<Dictionary<string, long>> CountBySeverityAsync(string? clientId, IReadOnlyCollection<string>? recipientKeys, CancellationToken cancellationToken = default)
    {
        var filter = Visible(clientId) & F.In(x => x.Status, IotEventStatus.Unresolved);
        if (recipientKeys is not null) filter &= F.AnyIn(x => x.RecipientKeys, recipientKeys);
        var rows = await Collection.Aggregate().Match(filter).Group(x => x.Severity, g => new { Severity = g.Key, Count = g.LongCount() }).ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.Severity, r => r.Count);
    }

    public async Task<long> CountAsync(string? clientId, string status, IReadOnlyCollection<string>? recipientKeys, CancellationToken cancellationToken = default)
    {
        var filter = Visible(clientId) & F.Eq(x => x.Status, status);
        if (recipientKeys is not null) filter &= F.AnyIn(x => x.RecipientKeys, recipientKeys);
        return await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);
    }

    /// <summary>The rule's unresolved event for this device, if any.</summary>
    /// <summary>Devices with an unresolved event (open or acknowledged), with how many: the "devices with issues".</summary>
    public async Task<Dictionary<string, long>> UnresolvedByDeviceAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var rows = await Collection.Aggregate().Match(Visible(clientId) & F.In(x => x.Status, IotEventStatus.Unresolved) & F.Ne(x => x.DeviceId, null))
            .Group(x => x.DeviceId, g => new { DeviceId = g.Key, Count = g.LongCount() }).ToListAsync(cancellationToken);
        return rows.Where(r => r.DeviceId is not null).ToDictionary(r => r.DeviceId!, r => r.Count);
    }

    public async Task<IotEvent?> GetOpenAsync(string ruleId, string deviceId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.OpenKey, OpenKeyOf(ruleId, deviceId))).FirstOrDefaultAsync(cancellationToken);

    /// <summary>The unresolved events of a device that close by themselves, of one kind.</summary>
    public async Task<IReadOnlyList<IotEvent>> OpenAutoResolvingAsync(string deviceId, string kind, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.DeviceId, deviceId) & F.Eq(x => x.Kind, kind) & F.Eq(x => x.AutoResolve, true) & F.In(x => x.Status, IotEventStatus.Unresolved))
            .ToListAsync(cancellationToken);

    public Task<long> CountOpenForRuleAsync(string ruleId, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(F.Eq(x => x.RuleId, ruleId) & F.In(x => x.Status, IotEventStatus.Unresolved), cancellationToken: cancellationToken);

    /// <summary>Counts another occurrence on an open event (atomic; no revision change, so people acting on it aren't disturbed).</summary>
    public async Task<bool> AddOccurrenceAsync(string id, string? value, DateTime at, CancellationToken cancellationToken = default)
    {
        var result = await Collection.UpdateOneAsync(F.Eq(x => x.Id, id) & F.In(x => x.Status, IotEventStatus.Unresolved),
            Builders<IotEvent>.Update.Inc(x => x.Occurrences, 1).Max(x => x.LastOccurredAt, at).Set(x => x.LastValue, value), cancellationToken: cancellationToken);
        return result.MatchedCount == 1;
    }

    /// <summary>Saves the event only if nobody saved it since it was read.</summary>
    public async Task<bool> ReplaceIfRevisionAsync(IotEvent iotEvent, long expectedRevision, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.Id, iotEvent.Id) & F.Eq(x => x.Revision, expectedRevision);
        var result = Session is { } session
            ? await Collection.ReplaceOneAsync(session, filter, iotEvent, cancellationToken: cancellationToken)
            : await Collection.ReplaceOneAsync(filter, iotEvent, cancellationToken: cancellationToken);
        return result.MatchedCount == 1;
    }

    public static string OpenKeyOf(string ruleId, string deviceId) => $"{ruleId}:{deviceId}";

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            // One unresolved event per rule and device.
            new CreateIndexModel<IotEvent>(
                Builders<IotEvent>.IndexKeys.Ascending(x => x.OpenKey),
                new CreateIndexOptions<IotEvent>
                {
                    Name = "ux_platform_iot_event_open",
                    Unique = true,
                    PartialFilterExpression = Builders<IotEvent>.Filter.Type(x => x.OpenKey, BsonType.String)
                }),
            new CreateIndexModel<IotEvent>(
                Builders<IotEvent>.IndexKeys.Ascending(x => x.DeviceId).Ascending(x => x.Status),
                new CreateIndexOptions { Name = "ix_platform_iot_event_device" }),
            new CreateIndexModel<IotEvent>(
                Builders<IotEvent>.IndexKeys.Ascending(x => x.RecipientKeys).Ascending(x => x.Status),
                new CreateIndexOptions { Name = "ix_platform_iot_event_recipient" }),
            new CreateIndexModel<IotEvent>(
                Builders<IotEvent>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.LastOccurredAt),
                new CreateIndexOptions { Name = "ix_platform_iot_event_recent" })
        ], cancellationToken);
}
