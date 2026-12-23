using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.NotificationEngine.Escalation;

public sealed class EscalationPolicyRepository(IMongoDatabase database)
    : MongoRepository<EscalationPolicy>(database.GetCollection<EscalationPolicy>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_notification_escalation_policies";

    private static FilterDefinitionBuilder<EscalationPolicy> F => Builders<EscalationPolicy>.Filter;

    public static FilterDefinition<EscalationPolicy> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & (F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null));
    }

    public async Task<IReadOnlyList<EscalationPolicy>> SearchAsync(string? clientId, string? status, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(search)) query &= F.Regex(x => x.Code, MongoText.Containing(search)) | F.Regex(x => x.Name, MongoText.Containing(search));
        return await Find(query).SortBy(x => x.Code).ToListAsync(cancellationToken);
    }

    public async Task<EscalationPolicy?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<EscalationPolicy?> GetByCodeAsync(string code, string? clientId, CancellationToken cancellationToken = default) =>
        (await Find(Visible(clientId) & F.Regex(x => x.Code, MongoText.Exactly(code))).ToListAsync(cancellationToken))
        .OrderByDescending(p => p.ClientId is not null).FirstOrDefault();

    public async Task<bool> CodeTakenAsync(string code, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Code, MongoText.Exactly(code));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    /// <summary>Active policies that raise their own alert for an event of this type.</summary>
    public async Task<IReadOnlyList<EscalationPolicy>> TriggeredByAsync(string? clientId, string eventType, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId) & F.Eq(x => x.Status, EscalationPolicyStatus.Active) & F.Regex(x => x.TriggeringEvent, MongoText.Exactly(eventType)))
            .SortBy(x => x.Code).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<string>> CodesUsingTemplateAsync(string templateCode, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.ElemMatch(x => x.Levels, Builders<EscalationLevel>.Filter.Regex(l => l.TemplateCode, MongoText.Exactly(templateCode))))
            .Project(x => x.Code).ToListAsync(cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<EscalationPolicy>(
                Builders<EscalationPolicy>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
                new CreateIndexOptions<EscalationPolicy>
                {
                    Name = "ux_platform_notification_escalation_policy_code",
                    Unique = true,
                    Collation = new Collation("en", strength: CollationStrength.Secondary),
                    PartialFilterExpression = new BsonDocument("is_deleted", false)
                }),
            cancellationToken: cancellationToken);
}

public sealed record NotificationAlertQuery(
    string? ClientId,
    string? Status = null,
    string? Severity = null,
    string? EventType = null,
    string? SourceModule = null,
    string? Reference = null,
    string? Search = null,
    IReadOnlyCollection<string>? RecipientKeys = null,
    int Limit = 200);

public sealed class NotificationAlertRepository(IMongoDatabase database)
    : MongoRepository<NotificationAlert>(database.GetCollection<NotificationAlert>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_notification_alerts";

    private static FilterDefinitionBuilder<NotificationAlert> F => Builders<NotificationAlert>.Filter;

    public static FilterDefinition<NotificationAlert> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<NotificationAlert?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<IReadOnlyList<NotificationAlert>> SearchAsync(NotificationAlertQuery query, CancellationToken cancellationToken = default)
    {
        var filter = Visible(query.ClientId);
        if (!string.IsNullOrWhiteSpace(query.Status)) filter &= F.Regex(x => x.Status, MongoText.Exactly(query.Status));
        if (!string.IsNullOrWhiteSpace(query.Severity)) filter &= F.Regex(x => x.Severity, MongoText.Exactly(query.Severity));
        if (!string.IsNullOrWhiteSpace(query.EventType)) filter &= F.Regex(x => x.EventType, MongoText.Exactly(query.EventType));
        if (!string.IsNullOrWhiteSpace(query.SourceModule)) filter &= F.Regex(x => x.SourceModule, MongoText.Exactly(query.SourceModule));
        if (!string.IsNullOrWhiteSpace(query.Reference)) filter &= F.Eq(x => x.Reference, query.Reference.Trim());
        if (query.RecipientKeys is not null) filter &= F.AnyIn(x => x.RecipientKeys, query.RecipientKeys);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = MongoText.Containing(query.Search);
            filter &= F.Regex(x => x.Number, pattern) | F.Regex(x => x.Title, pattern) | F.Regex(x => x.Reference, pattern);
        }

        return await Find(filter).SortByDescending(x => x.RaisedAt).Limit(Math.Clamp(query.Limit, 1, 1000)).ToListAsync(cancellationToken);
    }

    /// <summary>Open alerts of an event (to resolve them when the module fixed the cause).</summary>
    public async Task<IReadOnlyList<NotificationAlert>> OpenForEventAsync(string? clientId, string eventId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.ClientId, clientId) & F.Eq(x => x.EventId, eventId)
                   & F.In(x => x.Status, new[] { NotificationAlertStatus.Open, NotificationAlertStatus.Acknowledged })).ToListAsync(cancellationToken);

    /// <summary>Alerts with a level (or repeat) due; acknowledged ones only when their policy goes on until they are resolved.</summary>
    public async Task<IReadOnlyList<NotificationAlert>> DueAsync(DateTime now, int limit, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.In(x => x.Status, new[] { NotificationAlertStatus.Open, NotificationAlertStatus.Acknowledged }) & F.Lte(x => x.NextEscalationAt, now))
            .SortBy(x => x.NextEscalationAt).Limit(limit).ToListAsync(cancellationToken);

    /// <summary>Alerts of the policy that are open, or acknowledged but still escalating until resolved.</summary>
    public async Task<long> CountOpenForPolicyAsync(string policyCode, CancellationToken cancellationToken = default) =>
        await Collection.CountDocumentsAsync(F.Eq(x => x.PolicyCode, policyCode)
            & (F.Eq(x => x.Status, NotificationAlertStatus.Open) | (F.Eq(x => x.Status, NotificationAlertStatus.Acknowledged) & F.Ne(x => x.NextEscalationAt, null))),
            cancellationToken: cancellationToken);

    /// <summary>The latest unresolved alert a policy raised for a record (its reference, else its asset).</summary>
    public async Task<NotificationAlert?> UnresolvedForRecordAsync(
        string policyId, string? clientId, string? reference, string? assetId, CancellationToken cancellationToken = default) =>
        reference is null && assetId is null ? null
        : await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Eq(x => x.RuleId, policyId)
                     & F.In(x => x.Status, new[] { NotificationAlertStatus.Open, NotificationAlertStatus.Acknowledged })
                     & (reference is not null ? F.Eq(x => x.Reference, reference) : F.Eq(x => x.AssetId, assetId)))
            .SortByDescending(x => x.RaisedAt).FirstOrDefaultAsync(cancellationToken);

    /// <summary>Alerts raised since then, only what the figures need.</summary>
    public async Task<IReadOnlyList<(DateTime RaisedAt, DateTime? AcknowledgedAt, DateTime? ResolvedAt, bool AutoResolved)>> OutcomesAsync(
        string? clientId, DateTime since, CancellationToken cancellationToken = default) =>
        (await Find(Visible(clientId) & F.Gte(x => x.RaisedAt, since))
            .Project(x => new { x.RaisedAt, x.AcknowledgedAt, x.ResolvedAt, x.AutoResolved }).ToListAsync(cancellationToken))
        .Select(x => (x.RaisedAt, x.AcknowledgedAt, x.ResolvedAt, x.AutoResolved)).ToList();

    /// <summary>
    /// Alerts raised since <paramref name="since"/> that were not acknowledged in time: they went past their first level
    /// (or reached a first level that waits), so people further up were told.
    /// </summary>
    public async Task<long> CountBreachedAsync(string? clientId, DateTime since, CancellationToken cancellationToken = default) =>
        await Collection.CountDocumentsAsync(
            Visible(clientId) & F.Gte(x => x.RaisedAt, since)
            & (F.Gte(x => x.Level, 2) | (F.Gte(x => x.Level, 1) & F.Gt("levels.0.after_minutes", 0))),
            cancellationToken: cancellationToken);

    /// <summary>Saves the alert only if nobody saved it since it was read.</summary>
    public async Task<bool> ReplaceIfRevisionAsync(NotificationAlert alert, long expectedRevision, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.Id, alert.Id) & F.Eq(x => x.Revision, expectedRevision);
        var result = Session is { } session
            ? await Collection.ReplaceOneAsync(session, filter, alert, cancellationToken: cancellationToken)
            : await Collection.ReplaceOneAsync(filter, alert, cancellationToken: cancellationToken);
        return result.MatchedCount == 1;
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            // One alert per event and rule.
            new CreateIndexModel<NotificationAlert>(
                Builders<NotificationAlert>.IndexKeys.Ascending(x => x.EventRecordId).Ascending(x => x.RuleId),
                new CreateIndexOptions { Name = "ux_platform_notification_alert_event_rule", Unique = true }),
            new CreateIndexModel<NotificationAlert>(
                Builders<NotificationAlert>.IndexKeys.Ascending(x => x.Status).Ascending(x => x.NextEscalationAt),
                new CreateIndexOptions { Name = "ix_platform_notification_alert_due" }),
            new CreateIndexModel<NotificationAlert>(
                Builders<NotificationAlert>.IndexKeys.Ascending(x => x.RecipientKeys).Ascending(x => x.Status),
                new CreateIndexOptions { Name = "ix_platform_notification_alert_recipient" }),
            new CreateIndexModel<NotificationAlert>(
                Builders<NotificationAlert>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.EventId),
                new CreateIndexOptions { Name = "ix_platform_notification_alert_event" })
        ], cancellationToken);
}
