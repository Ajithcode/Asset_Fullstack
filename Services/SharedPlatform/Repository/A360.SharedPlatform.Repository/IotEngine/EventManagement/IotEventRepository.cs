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
    int Limit = 200,
    string? EventType = null,
    string? Site = null,
    bool Archived = false,
    string? FollowUp = null);

public sealed record IotEventDay(string Day, string Severity, long Count);

public sealed record IotEventGroup(string? Key, long Total, long Open, long Critical);

/// <summary>Counts by status, and how long events waited for someone (acknowledged, started or resolved) on average.</summary>
public sealed record IotEventCounts(IReadOnlyDictionary<string, long> ByStatus, double? ResponseMinutes);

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
        if (!string.IsNullOrWhiteSpace(query.EventType)) filter &= F.Regex(x => x.EventType, MongoText.Exactly(query.EventType));
        if (!string.IsNullOrWhiteSpace(query.Site)) filter &= F.Eq(x => x.SiteName, query.Site) | F.Eq(x => x.SiteId, query.Site);
        if (!string.IsNullOrWhiteSpace(query.FollowUp)) filter &= F.Regex(x => x.FollowUp!.Status, MongoText.Exactly(query.FollowUp));
        filter &= query.Archived ? F.Ne(x => x.ArchivedAt, null) : F.Eq(x => x.ArchivedAt, null);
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

    /// <summary>A page, newest first, with the total.</summary>
    public async Task<(IReadOnlyList<IotEvent> Items, long Total)> PageAsync(IotEventQuery query, int skip, int take, CancellationToken cancellationToken = default)
    {
        var filter = Filter(query);
        var items = await Find(filter).SortByDescending(x => x.RaisedAt).ThenByDescending(x => x.Id).Skip(Math.Max(0, skip)).Limit(Math.Clamp(take, 1, 5000)).ToListAsync(cancellationToken);
        return (items, await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken));
    }

    public async Task<IotEventCounts> CountsAsync(IotEventQuery query, CancellationToken cancellationToken = default)
    {
        // The earliest of acknowledged, started and resolved ($min leaves out missing ones); events the system closed or acknowledged itself don't count.
        var answered = new BsonDocument("$min", new BsonArray { "$acknowledged_at", "$started_at", "$resolved_at" });
        var byPerson = new BsonDocument("$gt", new BsonArray { answered, BsonNull.Value });
        var bySystem = new BsonDocument("$or", new BsonArray
        {
            new BsonDocument("$eq", new BsonArray { "$acknowledged_by", "system (IoT engine)" }),
            new BsonDocument("$and", new BsonArray
            {
                new BsonDocument("$eq", new BsonArray { "$resolved_by", "system (IoT engine)" }),
                new BsonDocument("$lte", new BsonArray { new BsonDocument("$ifNull", new BsonArray { "$acknowledged_at", BsonNull.Value }), BsonNull.Value }),
                new BsonDocument("$lte", new BsonArray { new BsonDocument("$ifNull", new BsonArray { "$started_at", BsonNull.Value }), BsonNull.Value })
            })
        });
        var waited = new BsonDocument("$cond", new BsonArray
        {
            new BsonDocument("$and", new BsonArray { byPerson, new BsonDocument("$not", new BsonArray { bySystem }) }),
            new BsonDocument("$subtract", new BsonArray { answered, "$raised_at" }), BsonNull.Value
        });
        var rows = await Collection.Aggregate().Match(Filter(query)).AppendStage<BsonDocument>(new BsonDocument("$group", new BsonDocument
        {
            ["_id"] = "$status", ["count"] = new BsonDocument("$sum", 1), ["waited"] = new BsonDocument("$sum", waited),
            ["answered"] = new BsonDocument("$sum", new BsonDocument("$cond", new BsonArray { new BsonDocument("$gt", new BsonArray { waited, BsonNull.Value }), 1, 0 }))
        })).ToListAsync(cancellationToken);
        var answeredCount = rows.Sum(r => r["answered"].ToInt64());
        return new IotEventCounts(rows.Where(r => r["_id"].IsString).ToDictionary(r => r["_id"].AsString, r => r["count"].ToInt64()),
            answeredCount == 0 ? null : rows.Sum(r => r["waited"].ToDouble()) / answeredCount / 60_000);
    }

    /// <summary>Events resolved since then.</summary>
    public Task<long> CountResolvedSinceAsync(string? clientId, DateTime since, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(Visible(clientId) & F.Eq(x => x.Status, IotEventStatus.Resolved) & F.Gte(x => x.ResolvedAt, since), cancellationToken: cancellationToken);

    /// <summary>Events raised per day (in the time zone) and severity, archived ones included.</summary>
    public async Task<IReadOnlyList<IotEventDay>> PerDayAsync(string? clientId, DateTime from, string timeZone, CancellationToken cancellationToken = default)
    {
        var rows = await Collection.Aggregate().Match(Visible(clientId) & F.Gte(x => x.RaisedAt, from)).AppendStage<BsonDocument>(new BsonDocument("$group", new BsonDocument
        {
            ["_id"] = new BsonDocument
            {
                ["day"] = new BsonDocument("$dateToString", new BsonDocument { ["format"] = "%Y-%m-%d", ["date"] = "$raised_at", ["timezone"] = timeZone }), ["severity"] = "$severity"
            },
            ["count"] = new BsonDocument("$sum", 1)
        })).ToListAsync(cancellationToken);
        return rows.Select(r => new IotEventDay(r["_id"]["day"].AsString, r["_id"]["severity"].AsString, r["count"].ToInt64())).ToList();
    }

    /// <summary>Events by a field (event_type, site_id): all, unresolved and critical.</summary>
    public async Task<IReadOnlyList<IotEventGroup>> GroupAsync(IotEventQuery query, string field, CancellationToken cancellationToken = default)
    {
        BsonDocument When(BsonDocument condition) => new("$sum", new BsonDocument("$cond", new BsonArray { condition, 1, 0 }));
        var rows = await Collection.Aggregate().Match(Filter(query)).AppendStage<BsonDocument>(new BsonDocument("$group", new BsonDocument
        {
            ["_id"] = "$" + field, ["total"] = new BsonDocument("$sum", 1),
            ["open"] = When(new BsonDocument("$ne", new BsonArray { "$status", IotEventStatus.Resolved })),
            ["critical"] = When(new BsonDocument("$eq", new BsonArray { "$severity", "Critical" }))
        })).ToListAsync(cancellationToken);
        return rows.Select(r => new IotEventGroup(r["_id"].IsString ? r["_id"].AsString : null, r["total"].ToInt64(), r["open"].ToInt64(), r["critical"].ToInt64())).ToList();
    }

    /// <summary>Events each rule raised since then.</summary>
    public async Task<Dictionary<string, long>> CountByRuleSinceAsync(string? clientId, DateTime since, CancellationToken cancellationToken = default)
    {
        var rows = await Collection.Aggregate().Match(Visible(clientId) & F.Gte(x => x.RaisedAt, since) & F.Ne(x => x.RuleId, null))
            .Group(x => x.RuleId, g => new { RuleId = g.Key, Count = g.LongCount() }).ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.RuleId!, r => r.Count);
    }

    /// <summary>The latest unresolved event of the same type for the same device, asset or site, that last occurred since then.</summary>
    public async Task<IotEvent?> RelatedAsync(string? clientId, string eventType, string by, string deviceId, string? assetId, string? siteId, DateTime since,
        CancellationToken cancellationToken = default)
    {
        var same = by switch
        {
            IotCorrelations.Asset when assetId is not null => F.Eq(x => x.AssetId, assetId),
            IotCorrelations.Site when siteId is not null => F.Eq(x => x.SiteId, siteId),
            _ => F.Eq(x => x.DeviceId, deviceId)
        };
        return await Find(Visible(clientId) & F.Eq(x => x.EventType, eventType) & same & F.In(x => x.Status, IotEventStatus.Unresolved) & F.Gte(x => x.LastOccurredAt, since))
            .SortByDescending(x => x.LastOccurredAt).FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>What became of the incident or work order its rule asked for (atomic; counted as a change).</summary>
    public async Task<bool> SetFollowUpAsync(string id, IotFollowUp followUp, IotEventEntry entry, CancellationToken cancellationToken = default) =>
        (await Collection.UpdateOneAsync(F.Eq(x => x.Id, id), Builders<IotEvent>.Update.Set(x => x.FollowUp, followUp).Push(x => x.History, entry).Inc(x => x.Revision, 1),
            cancellationToken: cancellationToken)).MatchedCount == 1;

    public Task AddRelatedDeviceAsync(string id, string deviceNumber, CancellationToken cancellationToken = default) =>
        Collection.UpdateOneAsync(F.Eq(x => x.Id, id), Builders<IotEvent>.Update.AddToSet(x => x.RelatedDevices, deviceNumber), cancellationToken: cancellationToken);

    /// <summary>The rule's latest event for the device, if it was resolved since then.</summary>
    public async Task<IotEvent?> LastResolvedAsync(string ruleId, string deviceId, DateTime since, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.RuleId, ruleId) & F.Eq(x => x.DeviceId, deviceId) & F.Eq(x => x.Status, IotEventStatus.Resolved)
                   & F.Eq(x => x.ArchivedAt, null) & F.Gte(x => x.ResolvedAt, since))
            .SortByDescending(x => x.ResolvedAt).FirstOrDefaultAsync(cancellationToken);

    /// <summary>Events nobody took on, raised in this time, that haven't reached the last level.</summary>
    public async Task<IReadOnlyList<IotEvent>> ToEscalateAsync(string? clientId, DateTime? from, DateTime until, int levels, int limit, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.In(x => x.Status, IotEventStatus.Waiting) & F.Lte(x => x.RaisedAt, until)
                     & (F.Lt(x => x.EscalationLevel, levels) | F.Exists(x => x.EscalationLevel, false));
        if (from is { } start) filter &= F.Gte(x => x.RaisedAt, start);
        return await Find(filter).SortBy(x => x.RaisedAt).Limit(limit).ToListAsync(cancellationToken);
    }

    /// <summary>Moves resolved events to the archive (all visible ones, or those resolved before then).</summary>
    public async Task<long> ArchiveResolvedAsync(FilterDefinition<IotEvent> of, DateTime? resolvedBefore, DateTime at, CancellationToken cancellationToken = default)
    {
        var filter = of & F.Eq(x => x.Status, IotEventStatus.Resolved) & F.Eq(x => x.ArchivedAt, null);
        if (resolvedBefore is { } before) filter &= F.Lt(x => x.ResolvedAt, before);
        return (await Collection.UpdateManyAsync(filter, Builders<IotEvent>.Update.Set(x => x.ArchivedAt, at), cancellationToken: cancellationToken)).ModifiedCount;
    }

    /// <summary>The events of exactly this client.</summary>
    public static FilterDefinition<IotEvent> Of(string? clientId) => F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId);

    public async Task<long> DeleteArchivedAsync(string? clientId, DateTime archivedBefore, CancellationToken cancellationToken = default) =>
        (await Collection.DeleteManyAsync(Of(clientId) & F.Lt(x => x.ArchivedAt, archivedBefore), cancellationToken)).DeletedCount;

    public Task<long> CountStoredAsync(string? clientId, bool archived, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(Filter(new IotEventQuery(clientId, Archived: archived)), cancellationToken: cancellationToken);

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
