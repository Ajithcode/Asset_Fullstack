using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.IotEngine.EventManagement;

public sealed class IotEventRuleRepository(IMongoDatabase database)
    : MongoRepository<IotEventRule>(database.GetCollection<IotEventRule>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_iot_event_rules";

    private static FilterDefinitionBuilder<IotEventRule> F => Builders<IotEventRule>.Filter;

    /// <summary>The client's rules and the shared ones (no client).</summary>
    public static FilterDefinition<IotEventRule> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & (F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null));
    }

    public async Task<IReadOnlyList<IotEventRule>> SearchAsync(
        string? clientId, string? kind, string? status, string? metricKey, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(kind)) query &= F.Regex(x => x.Kind, MongoText.Exactly(kind));
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(metricKey)) query &= F.Regex(x => x.MetricKey, MongoText.Exactly(metricKey));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Code, pattern) | F.Regex(x => x.Name, pattern) | F.Regex(x => x.MetricKey, pattern);
        }

        return await Find(query).SortBy(x => x.Code).ToListAsync(cancellationToken);
    }

    public async Task<IotEventRule?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>Active rules of a kind that a device of this client may fall under (scope is checked by the caller).</summary>
    public async Task<IReadOnlyList<IotEventRule>> ActiveAsync(string? clientId, string kind, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId) & F.Eq(x => x.Status, IotEventRuleStatus.Active) & F.Eq(x => x.Kind, kind)).ToListAsync(cancellationToken);

    public async Task<bool> CodeTakenAsync(string code, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Code, MongoText.Exactly(code));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<IotEventRule>(
                Builders<IotEventRule>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
                new CreateIndexOptions<IotEventRule>
                {
                    Name = "ux_platform_iot_rule_code",
                    Unique = true,
                    Collation = new Collation("en", strength: CollationStrength.Secondary),
                    PartialFilterExpression = new BsonDocument("is_deleted", false)
                }),
            new CreateIndexModel<IotEventRule>(
                Builders<IotEventRule>.IndexKeys.Ascending(x => x.Kind).Ascending(x => x.Status),
                new CreateIndexOptions { Name = "ix_platform_iot_rule_kind" })
        ], cancellationToken);
}

/// <summary>Per rule and device: readings in a row that broke the threshold.</summary>
public sealed class IotRuleStateRepository(IMongoDatabase database) : IMongoIndexConfigurator
{
    public const string CollectionName = "platform_iot_rule_states";

    private IMongoCollection<IotRuleState> Collection { get; } = database.GetCollection<IotRuleState>(CollectionName);

    private static FilterDefinitionBuilder<IotRuleState> F => Builders<IotRuleState>.Filter;

    /// <summary>One more reading broke the threshold: the count of readings in a row so far.</summary>
    public async Task<int> HitAsync(string ruleId, string deviceId, DateTime at, CancellationToken cancellationToken = default)
    {
        var state = await Collection.FindOneAndUpdateAsync(
            F.Eq(x => x.RuleId, ruleId) & F.Eq(x => x.DeviceId, deviceId),
            Builders<IotRuleState>.Update.Inc(x => x.Hits, 1).Set(x => x.UpdatedAt, at)
                .SetOnInsert(x => x.Id, MongoObjectId.Create()),
            new FindOneAndUpdateOptions<IotRuleState> { IsUpsert = true, ReturnDocument = ReturnDocument.After }, cancellationToken);
        return state.Hits;
    }

    /// <summary>A reading within the threshold breaks the run.</summary>
    public Task ResetAsync(string ruleId, string deviceId, DateTime at, CancellationToken cancellationToken = default) =>
        Collection.UpdateOneAsync(F.Eq(x => x.RuleId, ruleId) & F.Eq(x => x.DeviceId, deviceId) & F.Gt(x => x.Hits, 0),
            Builders<IotRuleState>.Update.Set(x => x.Hits, 0).Set(x => x.UpdatedAt, at), cancellationToken: cancellationToken);

    public Task DeleteForRuleAsync(string ruleId, CancellationToken cancellationToken = default) =>
        Collection.DeleteManyAsync(F.Eq(x => x.RuleId, ruleId), cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<IotRuleState>(
            Builders<IotRuleState>.IndexKeys.Ascending(x => x.RuleId).Ascending(x => x.DeviceId),
            new CreateIndexOptions { Name = "ux_platform_iot_rule_state", Unique = true }), cancellationToken: cancellationToken);
}
