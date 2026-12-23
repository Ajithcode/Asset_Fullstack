using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.NotificationEngine.EventBased;

public sealed class NotificationRuleRepository(IMongoDatabase database)
    : MongoRepository<NotificationRule>(database.GetCollection<NotificationRule>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_notification_rules";

    private static FilterDefinitionBuilder<NotificationRule> F => Builders<NotificationRule>.Filter;

    public static FilterDefinition<NotificationRule> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & (F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null));
    }

    public async Task<IReadOnlyList<NotificationRule>> SearchAsync(
        string? clientId, string? eventType, string? sourceModule, string? status, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(eventType)) query &= F.Size(x => x.EventTypes, 0) | F.Regex("event_types", MongoText.Exactly(eventType));
        if (!string.IsNullOrWhiteSpace(sourceModule)) query &= F.Size(x => x.SourceModules, 0) | F.Regex("source_modules", MongoText.Exactly(sourceModule));
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(search)) query &= F.Regex(x => x.Name, MongoText.Containing(search));
        return await Find(query).SortBy(x => x.Name).ToListAsync(cancellationToken);
    }

    public async Task<NotificationRule?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>Active rules that may apply to an event of this type (the rest of the match is done in memory).</summary>
    public async Task<IReadOnlyList<NotificationRule>> CandidatesAsync(string? clientId, string eventType, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId) & F.Eq(x => x.Status, NotificationRuleStatus.Active)
                   & (F.Size(x => x.EventTypes, 0) | F.Regex("event_types", MongoText.Exactly(eventType))))
            .SortBy(x => x.Name).ToListAsync(cancellationToken);

    /// <summary>Notes that the rule fired (inside the event's transaction).</summary>
    public Task MarkExecutedAsync(string id, DateTime at, CancellationToken cancellationToken = default)
    {
        var update = Builders<NotificationRule>.Update.Max(x => x.LastExecutedAt, at).Inc(x => x.ExecutionCount, 1);
        return Session is { } session
            ? Collection.UpdateOneAsync(session, F.Eq(x => x.Id, id), update, cancellationToken: cancellationToken)
            : Collection.UpdateOneAsync(F.Eq(x => x.Id, id), update, cancellationToken: cancellationToken);
    }

    public async Task<IReadOnlyList<string>> NamesUsingTemplateAsync(string code, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Regex(x => x.TemplateCode, MongoText.Exactly(code))).Project(x => x.Name).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<string>> NamesUsingPolicyAsync(string code, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Regex(x => x.EscalationPolicyCode, MongoText.Exactly(code))).Project(x => x.Name).ToListAsync(cancellationToken);

    public async Task<bool> NameTakenAsync(string name, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Name, MongoText.Exactly(name));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<NotificationRule>(
                Builders<NotificationRule>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Status).Ascending(x => x.EventTypes),
                new CreateIndexOptions { Name = "ix_platform_notification_rule_lookup" }),
            cancellationToken: cancellationToken);
}

public sealed class NotificationEventRepository(IMongoDatabase database)
    : MongoRepository<NotificationEventRecord>(database.GetCollection<NotificationEventRecord>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_notification_events";

    private static FilterDefinitionBuilder<NotificationEventRecord> F => Builders<NotificationEventRecord>.Filter;

    public static FilterDefinition<NotificationEventRecord> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<NotificationEventRecord?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<NotificationEventRecord?> GetByEventIdAsync(string eventId, string? clientId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.ClientId, clientId) & F.Eq(x => x.EventId, eventId)).FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<NotificationEventRecord>> SearchAsync(
        string? clientId, string? eventType, string? sourceModule, string? status, string? search, DateTime? from, DateTime? to, int limit,
        CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(eventType)) query &= F.Regex(x => x.EventType, MongoText.Exactly(eventType));
        if (!string.IsNullOrWhiteSpace(sourceModule)) query &= F.Regex(x => x.SourceModule, MongoText.Exactly(sourceModule));
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (from is not null) query &= F.Gte(x => x.ReceivedAt, from);
        if (to is not null) query &= F.Lt(x => x.ReceivedAt, to);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Title, pattern) | F.Regex(x => x.Reference, pattern) | F.Regex(x => x.EventId, pattern);
        }

        return await Find(query).SortByDescending(x => x.ReceivedAt).Limit(Math.Clamp(limit, 1, 1000)).ToListAsync(cancellationToken);
    }

    /// <summary>How often each rule fired since <paramref name="since"/> (suppressed repeats left out).</summary>
    public async Task<Dictionary<string, int>> FiredByRuleAsync(string? clientId, DateTime since, CancellationToken cancellationToken = default)
    {
        var found = await Collection.Aggregate().Match(Visible(clientId) & F.Gte(x => x.ReceivedAt, since))
            .AppendStage<BsonDocument>(new BsonDocument("$unwind", "$matches"))
            .AppendStage<BsonDocument>(new BsonDocument("$match", new BsonDocument("matches.suppressed", new BsonDocument("$ne", true))))
            .AppendStage<BsonDocument>(new BsonDocument("$group", new BsonDocument { { "_id", "$matches.rule_id" }, { "n", new BsonDocument("$sum", 1) } }))
            .ToListAsync(cancellationToken);
        return found.ToDictionary(x => x["_id"].ToString()!, x => x["n"].ToInt32());
    }

    public async Task<long> CountSinceAsync(string? clientId, DateTime since, CancellationToken cancellationToken = default) =>
        await Collection.CountDocumentsAsync(Visible(clientId) & F.Gte(x => x.ReceivedAt, since), cancellationToken: cancellationToken);

    /// <summary>The latest events a rule (or an escalation policy's own trigger) fired for.</summary>
    public async Task<IReadOnlyList<NotificationEventRecord>> ForRuleAsync(string? clientId, string ruleId, int limit, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId) & F.ElemMatch(x => x.Matches, Builders<NotificationRuleMatch>.Filter.Eq(m => m.RuleId, ruleId)))
            .SortByDescending(x => x.ReceivedAt).Limit(Math.Clamp(limit, 1, 500)).ToListAsync(cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            // The same event published twice is handled once.
            new CreateIndexModel<NotificationEventRecord>(
                Builders<NotificationEventRecord>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.EventId),
                new CreateIndexOptions { Name = "ux_platform_notification_event_id", Unique = true }),
            new CreateIndexModel<NotificationEventRecord>(
                Builders<NotificationEventRecord>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.ReceivedAt),
                new CreateIndexOptions { Name = "ix_platform_notification_event_recent" })
        ], cancellationToken);
}
