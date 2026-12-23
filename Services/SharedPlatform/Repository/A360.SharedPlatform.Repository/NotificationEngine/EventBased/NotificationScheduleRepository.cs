using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.NotificationEngine.EventBased;

public sealed class NotificationScheduleRepository(IMongoDatabase database)
    : MongoRepository<NotificationSchedule>(database.GetCollection<NotificationSchedule>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_notification_schedules";

    private static FilterDefinitionBuilder<NotificationSchedule> F => Builders<NotificationSchedule>.Filter;

    private static FilterDefinition<NotificationSchedule> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<NotificationSchedule>> SearchAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId)).SortByDescending(x => x.CreatedAt).ToListAsync(cancellationToken);

    public async Task<NotificationSchedule?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<bool> NameTakenAsync(string name, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Name, MongoText.Exactly(name));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<string>> NamesUsingTemplateAsync(string code, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Regex(x => x.TemplateCode, MongoText.Exactly(code))).Project(x => x.Name).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<NotificationSchedule>> DueAsync(DateTime now, int limit, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.Status, NotificationScheduleStatus.Active) & F.Lte(x => x.NextRunAt, now))
            .SortBy(x => x.NextRunAt).Limit(limit).ToListAsync(cancellationToken);

    /// <summary>Takes a due run (inside its transaction); false when another worker took it or it was changed meanwhile.</summary>
    public async Task<bool> TakeRunAsync(NotificationSchedule schedule, DateTime dueAt, DateTime nextRunAt, DateTime now, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.Id, schedule.Id) & F.Eq(x => x.Status, NotificationScheduleStatus.Active) & F.Eq(x => x.NextRunAt, dueAt);
        var update = Builders<NotificationSchedule>.Update.Set(x => x.NextRunAt, nextRunAt).Set(x => x.LastRunAt, now).Inc(x => x.RunCount, 1);
        var result = Session is { } session
            ? await Collection.UpdateOneAsync(session, filter, update, cancellationToken: cancellationToken)
            : await Collection.UpdateOneAsync(filter, update, cancellationToken: cancellationToken);
        return result.ModifiedCount == 1;
    }

    public Task NoteResultAsync(string id, string result, CancellationToken cancellationToken = default) =>
        Collection.UpdateOneAsync(F.Eq(x => x.Id, id), Builders<NotificationSchedule>.Update.Set(x => x.LastResult, result), cancellationToken: cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<NotificationSchedule>(Builders<NotificationSchedule>.IndexKeys.Ascending(x => x.Status).Ascending(x => x.NextRunAt),
                new CreateIndexOptions { Name = "ix_platform_notification_schedule_due" }),
            cancellationToken: cancellationToken);
}

/// <summary>When a rule last fired for a record, for "suppress repeats".</summary>
public sealed class NotificationThrottle
{
    /// <summary>{rule id}:{record}.</summary>
    [BsonId]
    public string Id { get; set; } = null!;

    [BsonElement("last_at")]
    public DateTime LastAt { get; set; }

    [BsonElement("seen")]
    public long Seen { get; set; }

    [BsonElement("expires_at")]
    public DateTime ExpiresAt { get; set; }
}

public sealed class NotificationThrottleRepository(IMongoDatabase database) : IMongoIndexConfigurator
{
    public const string CollectionName = "platform_notification_throttles";

    private readonly IMongoCollection<NotificationThrottle> _throttles = database.GetCollection<NotificationThrottle>(CollectionName);

    /// <summary>
    /// True when the rule may fire for the record now (and notes that it did); false when it fired less than
    /// <paramref name="minutes"/> ago. Always writes, so two events at the same moment can't both pass inside transactions.
    /// </summary>
    public async Task<bool> TryFireAsync(string ruleId, string record, int minutes, DateTime now, CancellationToken cancellationToken = default)
    {
        var id = $"{ruleId}:{record.ToLowerInvariant()}";
        var filter = Builders<NotificationThrottle>.Filter.Eq(x => x.Id, id);
        var seen = Builders<NotificationThrottle>.Update.Inc(x => x.Seen, 1).SetOnInsert(x => x.LastAt, now).SetOnInsert(x => x.ExpiresAt, now.AddMinutes(minutes));
        var options = new FindOneAndUpdateOptions<NotificationThrottle> { IsUpsert = true, ReturnDocument = ReturnDocument.Before };
        var session = A360.Repository.Transactions.MongoAmbientSession.Current;
        var before = session is null ? await _throttles.FindOneAndUpdateAsync(filter, seen, options, cancellationToken)
            : await _throttles.FindOneAndUpdateAsync(session, filter, seen, options, cancellationToken);
        if (before is null) return true;
        if (before.LastAt > now.AddMinutes(-minutes)) return false;
        var fired = Builders<NotificationThrottle>.Update.Set(x => x.LastAt, now).Set(x => x.ExpiresAt, now.AddMinutes(minutes));
        if (session is null) await _throttles.UpdateOneAsync(filter, fired, cancellationToken: cancellationToken);
        else await _throttles.UpdateOneAsync(session, filter, fired, cancellationToken: cancellationToken);
        return true;
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        _throttles.Indexes.CreateOneAsync(
            new CreateIndexModel<NotificationThrottle>(Builders<NotificationThrottle>.IndexKeys.Ascending(x => x.ExpiresAt),
                new CreateIndexOptions { Name = "ttl_platform_notification_throttle", ExpireAfter = TimeSpan.FromDays(1) }),
            cancellationToken: cancellationToken);
}
