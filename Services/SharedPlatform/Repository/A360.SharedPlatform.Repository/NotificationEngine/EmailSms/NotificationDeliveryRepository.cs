using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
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

    /// <summary>Counts by channel and status since <paramref name="since"/>.</summary>
    public async Task<IReadOnlyList<(string Channel, string Status, int Count)>> CountsAsync(string? clientId, DateTime since, CancellationToken cancellationToken = default)
    {
        var found = await Collection.Aggregate()
            .Match(Visible(clientId) & F.Gte(x => x.QueuedAt, since))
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
        await Collection.UpdateOneAsync(F.Eq(x => x.Id, id) & F.Ne(x => x.Status, NotificationDeliveryStatus.Sent), update, cancellationToken: cancellationToken);
    }

    /// <summary>A failed attempt under the rule's retry policy: the next one is due at <paramref name="nextAttemptAt"/> (none: it has failed).</summary>
    public async Task ScheduleRetryAsync(string id, int attempts, string error, DateTime? nextAttemptAt, string? provider, CancellationToken cancellationToken = default)
    {
        var update = Builders<NotificationDelivery>.Update
            .Set(x => x.Status, nextAttemptAt is null ? NotificationDeliveryStatus.Failed : NotificationDeliveryStatus.Retrying)
            .Set(x => x.Attempts, attempts).Set(x => x.LastError, error).Set(x => x.NextAttemptAt, nextAttemptAt).Set(x => x.UpdatedAt, DateTime.UtcNow);
        if (provider is not null) update = update.Set(x => x.Provider, provider);
        await Collection.UpdateOneAsync(F.Eq(x => x.Id, id) & F.Ne(x => x.Status, NotificationDeliveryStatus.Sent), update, cancellationToken: cancellationToken);
    }

    /// <summary>Deliveries whose next retry (under their rule's retry policy) is due.</summary>
    public async Task<IReadOnlyList<NotificationDelivery>> DueRetriesAsync(DateTime now, int limit, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.Status, NotificationDeliveryStatus.Retrying) & F.Lte(x => x.NextAttemptAt, now))
            .SortBy(x => x.NextAttemptAt).Limit(limit).ToListAsync(cancellationToken);

    /// <summary>The retry was handed to the outbox: it is no longer waiting.</summary>
    public Task ClearNextAttemptAsync(string id, DateTime dueAt, CancellationToken cancellationToken = default) =>
        Collection.UpdateOneAsync(F.Eq(x => x.Id, id) & F.Eq(x => x.NextAttemptAt, dueAt),
            Builders<NotificationDelivery>.Update.Set(x => x.NextAttemptAt, null), cancellationToken: cancellationToken);

    /// <summary>Queues a failed or skipped delivery again; false when it was sent or queued meanwhile.</summary>
    public async Task<bool> RequeueAsync(string id, CancellationToken cancellationToken = default)
    {
        var result = await Collection.UpdateOneAsync(
            F.Eq(x => x.Id, id) & F.In(x => x.Status, new[] { NotificationDeliveryStatus.Failed, NotificationDeliveryStatus.Skipped }),
            Builders<NotificationDelivery>.Update.Set(x => x.Status, NotificationDeliveryStatus.Queued).Set(x => x.Attempts, 0)
                .Set(x => x.LastError, null).Set(x => x.NextAttemptAt, null).Inc(x => x.Retries, 1).Set(x => x.UpdatedAt, DateTime.UtcNow),
            cancellationToken: cancellationToken);
        return result.ModifiedCount == 1;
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
                new CreateIndexOptions { Name = "ix_platform_notification_delivery_retry_due" })
        ], cancellationToken);
}
