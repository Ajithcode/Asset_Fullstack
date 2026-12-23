using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using A360.Repository.Outbox;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.NotificationEngine.EmailSms;

public sealed record NotificationDeliveryQuery(
    string? ClientId,
    string? Channel = null,
    string? Status = null,
    string? Origin = null,
    string? EventId = null,
    string? AlertId = null,
    string? RuleId = null,
    string? SourceModule = null,
    string? Search = null,
    DateTime? From = null,
    DateTime? To = null,
    int Limit = 200);

public sealed class NotificationDeliveryRepository(IMongoDatabase database)
    : MongoRepository<NotificationDelivery>(database.GetCollection<NotificationDelivery>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_notification_deliveries";

    private static FilterDefinitionBuilder<NotificationDelivery> F => Builders<NotificationDelivery>.Filter;

    public static FilterDefinition<NotificationDelivery> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<NotificationDelivery?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<bool> ExistsAsync(string dedupKey, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.DedupKey, dedupKey)).AnyAsync(cancellationToken);

    public async Task<IReadOnlyList<NotificationDelivery>> SearchAsync(NotificationDeliveryQuery query, CancellationToken cancellationToken = default)
    {
        var filter = Visible(query.ClientId);
        if (!string.IsNullOrWhiteSpace(query.Channel)) filter &= F.Regex(x => x.Channel, MongoText.Exactly(query.Channel));
        if (!string.IsNullOrWhiteSpace(query.Status)) filter &= F.Regex(x => x.Status, MongoText.Exactly(query.Status));
        if (!string.IsNullOrWhiteSpace(query.Origin)) filter &= F.Regex(x => x.Origin, MongoText.Exactly(query.Origin));
        if (!string.IsNullOrWhiteSpace(query.EventId)) filter &= F.Eq(x => x.EventId, query.EventId.Trim());
        if (!string.IsNullOrWhiteSpace(query.AlertId)) filter &= F.Eq(x => x.AlertId, query.AlertId.Trim());
        if (!string.IsNullOrWhiteSpace(query.RuleId)) filter &= F.Eq(x => x.RuleId, query.RuleId.Trim());
        if (!string.IsNullOrWhiteSpace(query.SourceModule)) filter &= F.Regex(x => x.SourceModule, MongoText.Exactly(query.SourceModule));
        if (query.From is { } from) filter &= F.Gte(x => x.QueuedAt, from);
        if (query.To is { } to) filter &= F.Lt(x => x.QueuedAt, to);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = MongoText.Containing(query.Search);
            filter &= F.Regex(x => x.To, pattern) | F.Regex(x => x.Recipient, pattern) | F.Regex(x => x.Subject, pattern) | F.Regex(x => x.Reference, pattern);
        }

        return await Find(filter).SortByDescending(x => x.QueuedAt).Limit(Math.Clamp(query.Limit, 1, 1000)).ToListAsync(cancellationToken);
    }

    private static FilterDefinition<NotificationDelivery> Counted(string? clientId, DateTime since) =>
        Visible(clientId) & F.Gte(x => x.QueuedAt, since) & F.Ne(x => x.Origin, NotificationDeliveryOrigins.Test);

    /// <summary>Counts by local day, channel and status since <paramref name="since"/>; <paramref name="utcOffsetMinutes"/> is the reader's.</summary>
    public async Task<IReadOnlyList<(DateOnly Day, string Channel, string Status, int Count)>> DailyAsync(
        string? clientId, DateTime since, int utcOffsetMinutes, CancellationToken cancellationToken = default)
    {
        var offset = TimeSpan.FromMinutes(Math.Clamp(utcOffsetMinutes, -840, 840));
        var zone = (offset < TimeSpan.Zero ? "-" : "+") + offset.ToString("hh\\:mm");
        var found = await Collection.Aggregate().Match(Counted(clientId, since))
            .AppendStage<BsonDocument>(new BsonDocument("$group", new BsonDocument
            {
                { "_id", new BsonDocument { { "d", new BsonDocument("$dateToString", new BsonDocument { { "format", "%Y-%m-%d" }, { "date", "$queued_at" }, { "timezone", zone } }) },
                    { "c", "$channel" }, { "s", "$status" } } },
                { "n", new BsonDocument("$sum", 1) }
            })).ToListAsync(cancellationToken);
        return found.Select(x => (DateOnly.ParseExact(x["_id"]["d"].AsString, "yyyy-MM-dd"), x["_id"]["c"].AsString, x["_id"]["s"].IsString ? x["_id"]["s"].AsString : "",
            x["n"].ToInt32())).ToList();
    }

    /// <summary>For each rule, the events since <paramref name="since"/> of which at least one message failed or was skipped.</summary>
    public async Task<Dictionary<string, HashSet<string>>> FailedEventsByRuleAsync(string? clientId, DateTime since, CancellationToken cancellationToken = default)
    {
        var found = await Collection.Aggregate()
            .Match(Counted(clientId, since) & F.Ne(x => x.RuleId, null) & F.Ne(x => x.EventId, null)
                   & F.In(x => x.Status, new[] { NotificationDeliveryStatus.Failed, NotificationDeliveryStatus.Skipped }))
            .Group(x => new { x.RuleId, x.EventId }, g => new { g.Key.RuleId, g.Key.EventId }).ToListAsync(cancellationToken);
        return found.GroupBy(x => x.RuleId!).ToDictionary(g => g.Key, g => g.Select(x => x.EventId!).ToHashSet());
    }

    /// <summary>Messages sent with each template since <paramref name="since"/>.</summary>
    public async Task<Dictionary<string, int>> SentByTemplateAsync(string? clientId, DateTime since, CancellationToken cancellationToken = default)
    {
        var found = await Collection.Aggregate()
            .Match(Counted(clientId, since) & F.Eq(x => x.Status, NotificationDeliveryStatus.Sent) & F.Ne(x => x.TemplateCode, null))
            .Group(x => x.TemplateCode, g => new { Code = g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        return found.ToDictionary(x => x.Code!, x => x.Count, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>SMS counted against the day's limit (combined ones count once).</summary>
    public async Task<long> CountSmsAsync(string? clientId, DateTime since, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.ClientId, clientId) & F.Eq(x => x.Channel, NotificationChannelNames.Sms) & F.Gte(x => x.QueuedAt, since)
                   & F.Ne(x => x.Status, NotificationDeliveryStatus.Skipped) & F.Eq(x => x.CombinedInto, null)).CountDocumentsAsync(cancellationToken);

    /// <summary>Held deliveries whose time has come, oldest first.</summary>
    public async Task<IReadOnlyList<NotificationDelivery>> DueHeldAsync(DateTime now, int limit, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.Status, NotificationDeliveryStatus.Held) & F.Lte(x => x.HoldUntil, now))
            .SortBy(x => x.HoldUntil).ThenBy(x => x.QueuedAt).Limit(limit).ToListAsync(cancellationToken);

    /// <summary>Saves a held delivery as released; false when another worker did it first.</summary>
    public async Task<bool> ReleaseAsync(NotificationDelivery delivery, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.Id, delivery.Id) & F.Eq(x => x.Status, NotificationDeliveryStatus.Held);
        var result = Session is { } session
            ? await Collection.ReplaceOneAsync(session, filter, delivery, cancellationToken: cancellationToken)
            : await Collection.ReplaceOneAsync(filter, delivery, cancellationToken: cancellationToken);
        return result.MatchedCount == 1;
    }

    /// <summary>In-app notifications on their way to the inbox (their outcome is read from the outbox).</summary>
    public async Task<IReadOnlyList<NotificationDelivery>> InAppUnderWayAsync(int limit, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.Channel, NotificationChannelNames.InApp) & F.Ne(x => x.OutboxId, null)
                   & F.In(x => x.Status, new[] { NotificationDeliveryStatus.Queued, NotificationDeliveryStatus.Retrying }))
            .SortBy(x => x.QueuedAt).Limit(limit).ToListAsync(cancellationToken);

    /// <summary>Records what became of an in-app notification's outbox message.</summary>
    public Task MarkInAppAsync(string outboxId, string status, int attempts, string? error, DateTime? sentAt, CancellationToken cancellationToken = default) =>
        Collection.UpdateManyAsync(F.Eq(x => x.OutboxId, outboxId) & F.In(x => x.Status, new[] { NotificationDeliveryStatus.Queued, NotificationDeliveryStatus.Retrying }),
            Builders<NotificationDelivery>.Update.Set(x => x.Status, status).Set(x => x.Attempts, attempts).Set(x => x.LastError, error).Set(x => x.SentAt, sentAt)
                .Set(x => x.UpdatedAt, DateTime.UtcNow), cancellationToken: cancellationToken);

    /// <summary>What became of these outbox messages.</summary>
    public async Task<IReadOnlyList<OutboxMessage>> OutboxMessagesAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) =>
        ids.Count == 0 ? [] : await database.GetCollection<OutboxMessage>(MongoOutbox.CollectionName).Find(Builders<OutboxMessage>.Filter.In(x => x.Id, ids))
            .Project<OutboxMessage>(Builders<OutboxMessage>.Projection.Exclude(x => x.Payload)).ToListAsync(cancellationToken);

    public Task SetOutboxIdAsync(string id, string outboxId, CancellationToken cancellationToken = default) =>
        Collection.UpdateManyAsync(WithCombined(id), Builders<NotificationDelivery>.Update.Set(x => x.OutboxId, outboxId), cancellationToken: cancellationToken);

    /// <summary>A delivery and the ones that went out inside it.</summary>
    private static FilterDefinition<NotificationDelivery> WithCombined(string id) => F.Eq(x => x.Id, id) | F.Eq(x => x.CombinedInto, id);

    /// <summary>Counts by channel and status since <paramref name="since"/> (tests left out).</summary>
    public async Task<IReadOnlyList<(string Channel, string Status, int Count)>> CountsAsync(string? clientId, DateTime since, CancellationToken cancellationToken = default)
    {
        var found = await Collection.Aggregate()
            .Match(Counted(clientId, since))
            .Group(x => new { x.Channel, x.Status }, g => new { g.Key.Channel, g.Key.Status, Count = g.Count() })
            .ToListAsync(cancellationToken);
        return found.Select(x => (x.Channel, x.Status ?? "", x.Count)).ToList();
    }

    /// <summary>Records a send attempt, unless the delivery already went out.</summary>
    public async Task MarkAsync(string id, string status, int attempts, string? error, DateTime? sentAt, string? provider, CancellationToken cancellationToken = default)
    {
        var update = Builders<NotificationDelivery>.Update
            .Set(x => x.Status, status).Set(x => x.Attempts, attempts).Set(x => x.LastError, error).Set(x => x.UpdatedAt, DateTime.UtcNow);
        if (sentAt is not null) update = update.Set(x => x.SentAt, sentAt);
        if (provider is not null) update = update.Set(x => x.Provider, provider);
        await Collection.UpdateManyAsync(WithCombined(id) & F.Ne(x => x.Status, NotificationDeliveryStatus.Sent), update, cancellationToken: cancellationToken);
    }

    /// <summary>A failed attempt under the rule's retry policy: the next one is due at <paramref name="nextAttemptAt"/> (none: it has failed).</summary>
    public async Task ScheduleRetryAsync(string id, int attempts, string error, DateTime? nextAttemptAt, string? provider, CancellationToken cancellationToken = default)
    {
        var update = Builders<NotificationDelivery>.Update
            .Set(x => x.Status, nextAttemptAt is null ? NotificationDeliveryStatus.Failed : NotificationDeliveryStatus.Retrying)
            .Set(x => x.Attempts, attempts).Set(x => x.LastError, error).Set(x => x.NextAttemptAt, nextAttemptAt).Set(x => x.UpdatedAt, DateTime.UtcNow);
        if (provider is not null) update = update.Set(x => x.Provider, provider);
        await Collection.UpdateManyAsync(WithCombined(id) & F.Ne(x => x.Status, NotificationDeliveryStatus.Sent), update, cancellationToken: cancellationToken);
    }

    /// <summary>Deliveries whose next retry (under their rule's retry policy) is due.</summary>
    public async Task<IReadOnlyList<NotificationDelivery>> DueRetriesAsync(DateTime now, int limit, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.Status, NotificationDeliveryStatus.Retrying) & F.Lte(x => x.NextAttemptAt, now)
                   & F.Eq(x => x.CombinedInto, null))
            .SortBy(x => x.NextAttemptAt).Limit(limit).ToListAsync(cancellationToken);

    /// <summary>The retry was handed to the outbox: it is no longer waiting.</summary>
    public Task ClearNextAttemptAsync(string id, DateTime dueAt, CancellationToken cancellationToken = default) =>
        Collection.UpdateOneAsync(F.Eq(x => x.Id, id) & F.Eq(x => x.NextAttemptAt, dueAt),
            Builders<NotificationDelivery>.Update.Set(x => x.NextAttemptAt, null), cancellationToken: cancellationToken);

    /// <summary>Queues a failed or skipped delivery again; false when it was sent or queued meanwhile.</summary>
    public async Task<bool> RequeueAsync(string id, CancellationToken cancellationToken = default)
    {
        var result = await Collection.UpdateManyAsync(
            WithCombined(id) & F.In(x => x.Status, new[] { NotificationDeliveryStatus.Failed, NotificationDeliveryStatus.Skipped }),
            Builders<NotificationDelivery>.Update.Set(x => x.Status, NotificationDeliveryStatus.Queued).Set(x => x.Attempts, 0)
                .Set(x => x.LastError, null).Set(x => x.NextAttemptAt, null).Set(x => x.OutboxId, null).Inc(x => x.Retries, 1).Set(x => x.UpdatedAt, DateTime.UtcNow),
            cancellationToken: cancellationToken);
        return result.ModifiedCount > 0;
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<NotificationDelivery>(
                Builders<NotificationDelivery>.IndexKeys.Ascending(x => x.DedupKey),
                new CreateIndexOptions { Name = "ux_platform_notification_delivery_dedup", Unique = true }),
            new CreateIndexModel<NotificationDelivery>(
                Builders<NotificationDelivery>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.QueuedAt),
                new CreateIndexOptions { Name = "ix_platform_notification_delivery_recent" }),
            new CreateIndexModel<NotificationDelivery>(
                Builders<NotificationDelivery>.IndexKeys.Ascending(x => x.EventId),
                new CreateIndexOptions { Name = "ix_platform_notification_delivery_event" }),
            new CreateIndexModel<NotificationDelivery>(
                Builders<NotificationDelivery>.IndexKeys.Ascending(x => x.AlertId),
                new CreateIndexOptions { Name = "ix_platform_notification_delivery_alert" }),
            new CreateIndexModel<NotificationDelivery>(
                Builders<NotificationDelivery>.IndexKeys.Ascending(x => x.Status).Ascending(x => x.NextAttemptAt),
                new CreateIndexOptions { Name = "ix_platform_notification_delivery_retry_due" }),
            new CreateIndexModel<NotificationDelivery>(
                Builders<NotificationDelivery>.IndexKeys.Ascending(x => x.Status).Ascending(x => x.HoldUntil),
                new CreateIndexOptions { Name = "ix_platform_notification_delivery_held" }),
            new CreateIndexModel<NotificationDelivery>(
                Builders<NotificationDelivery>.IndexKeys.Ascending(x => x.CombinedInto),
                new CreateIndexOptions<NotificationDelivery>
                {
                    Name = "ix_platform_notification_delivery_combined", PartialFilterExpression = new BsonDocument("combined_into", new BsonDocument("$type", "string"))
                }),
            new CreateIndexModel<NotificationDelivery>(
                Builders<NotificationDelivery>.IndexKeys.Ascending(x => x.OutboxId),
                new CreateIndexOptions { Name = "ix_platform_notification_delivery_outbox" }),
            new CreateIndexModel<NotificationDelivery>(
                Builders<NotificationDelivery>.IndexKeys.Ascending(x => x.RuleId).Descending(x => x.QueuedAt),
                new CreateIndexOptions { Name = "ix_platform_notification_delivery_rule" })
        ], cancellationToken);
}
