using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.ReportingEngine.ExportApi;

public sealed class ReportingClientSettingsRepository(IMongoDatabase database)
    : MongoRepository<ReportingClientSettings>(database.GetCollection<ReportingClientSettings>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_reporting_settings";

    public async Task<ReportingClientSettings?> ForClientAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Builders<ReportingClientSettings>.Filter.Eq(x => x.ClientId, clientId)).FirstOrDefaultAsync(cancellationToken);

    /// <summary>One per client: whoever saves last wins.</summary>
    public async Task SaveAsync(ReportingClientSettings settings, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(settings.Id)) settings.Id = ObjectId.GenerateNewId().ToString();
        await Collection.ReplaceOneAsync(Builders<ReportingClientSettings>.Filter.Eq(x => x.Id, settings.Id), settings, new ReplaceOptions { IsUpsert = true }, cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<ReportingClientSettings>(Builders<ReportingClientSettings>.IndexKeys.Ascending(x => x.ClientId),
            new CreateIndexOptions { Name = "ux_platform_reporting_settings", Unique = true }), cancellationToken: cancellationToken);
}

/// <summary>Figures over the calls of a period.</summary>
public sealed record ApiCallFigures(long Calls, double? AverageMs, long ServerErrors);

/// <summary>Calls to the external API, and how many each key made in the current hour.</summary>
public sealed class ReportApiCallRepository(IMongoDatabase database)
    : MongoRepository<ReportApiCall>(database.GetCollection<ReportApiCall>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_report_api_calls";
    public const string CountersName = "platform_report_api_call_counters";

    private readonly IMongoCollection<BsonDocument> _counters = database.GetCollection<BsonDocument>(CountersName);

    private static FilterDefinitionBuilder<ReportApiCall> F => Builders<ReportApiCall>.Filter;

    private static FilterDefinition<ReportApiCall> Filter(string? clientId, IReadOnlyList<string>? keyIds, bool? failed, DateTime? from, DateTime? to)
    {
        var filter = F.Eq(x => x.ClientId, clientId);
        if (keyIds is not null) filter &= F.In(x => x.ApiKeyId, keyIds);
        if (failed is not null) filter &= failed.Value ? F.Gte(x => x.StatusCode, 400) : F.Lt(x => x.StatusCode, 400);
        if (from is not null) filter &= F.Gte(x => x.At, from.Value);
        if (to is not null) filter &= F.Lt(x => x.At, to.Value);
        return filter;
    }

    public async Task<(IReadOnlyList<ReportApiCall> Items, long Total)> SearchAsync(
        string? clientId, IReadOnlyList<string>? keyIds, bool? failed, DateTime? from, DateTime? to, int skip, int limit, CancellationToken cancellationToken = default)
    {
        var filter = Filter(clientId, keyIds, failed, from, to);
        return (await Find(filter).SortByDescending(x => x.At).Skip(Math.Max(0, skip)).Limit(Math.Clamp(limit, 1, 1000)).ToListAsync(cancellationToken),
            await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken));
    }

    public async Task<ApiCallFigures> FiguresAsync(string? clientId, IReadOnlyList<string>? keyIds, DateTime from, DateTime to, CancellationToken cancellationToken = default)
    {
        var figures = await Collection.Aggregate().Match(Filter(clientId, keyIds, null, from, to))
            .Group(new BsonDocument
            {
                ["_id"] = BsonNull.Value, ["n"] = new BsonDocument("$sum", 1), ["ms"] = new BsonDocument("$avg", "$took_ms"),
                ["bad"] = new BsonDocument("$sum", new BsonDocument("$cond", new BsonArray { new BsonDocument("$gte", new BsonArray { "$status_code", 500 }), 1, 0 }))
            }).FirstOrDefaultAsync(cancellationToken);
        return figures is null ? new ApiCallFigures(0, null, 0) : new ApiCallFigures(figures["n"].ToInt64(), figures["ms"].ToDouble(), figures["bad"].ToInt64());
    }

    /// <summary>Counts a call of the key in this clock hour, and gives how many it has made (this one included).</summary>
    public async Task<long> CountInHourAsync(string apiKeyId, DateTime now, CancellationToken cancellationToken = default)
    {
        var id = $"{apiKeyId}:{now:yyyyMMddHH}";
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var counter = await _counters.FindOneAndUpdateAsync(Builders<BsonDocument>.Filter.Eq("_id", id),
                    Builders<BsonDocument>.Update.Inc("calls", 1L).SetOnInsert("expires_at", now.AddHours(2)),
                    new FindOneAndUpdateOptions<BsonDocument> { IsUpsert = true, ReturnDocument = ReturnDocument.After }, cancellationToken);
                return counter["calls"].ToInt64();
            }
            catch (MongoCommandException exception) when (exception.Code == 11000 && attempt < 3)
            {
                // Two first calls of the hour at once: the other one made the counter.
            }
        }
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        await Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<ReportApiCall>(Builders<ReportApiCall>.IndexKeys.Ascending(x => x.ExpiresAt),
                new CreateIndexOptions { Name = "ttl_platform_report_api_call", ExpireAfter = TimeSpan.Zero }),
            new CreateIndexModel<ReportApiCall>(Builders<ReportApiCall>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.At), new CreateIndexOptions { Name = "ix_platform_report_api_call_at" })
        ], cancellationToken);
        await _counters.Indexes.CreateOneAsync(new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("expires_at"),
            new CreateIndexOptions { Name = "ttl_platform_report_api_counter", ExpireAfter = TimeSpan.Zero }), cancellationToken: cancellationToken);
    }
}

/// <summary>Data feeds. The worker claims a due feed atomically, so two instances never send it twice.</summary>
public sealed class ReportDataFeedRepository(IMongoDatabase database)
    : MongoRepository<ReportDataFeed>(database.GetCollection<ReportDataFeed>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_report_feeds";

    private static FilterDefinitionBuilder<ReportDataFeed> F => Builders<ReportDataFeed>.Filter;

    private static FilterDefinition<ReportDataFeed> Client(string? clientId) =>
        F.Eq(x => x.IsDeleted, false) & (string.IsNullOrWhiteSpace(clientId) ? F.Empty : F.Eq(x => x.ClientId, clientId));

    /// <summary>The client's feeds; only those of <paramref name="ownerKeys"/> when given.</summary>
    public async Task<IReadOnlyList<ReportDataFeed>> SearchAsync(string? clientId, IReadOnlyList<string>? ownerKeys, CancellationToken cancellationToken = default) =>
        await Find(Client(clientId) & (ownerKeys is null ? F.Empty : F.AnyIn(x => x.OwnerKeys, ownerKeys))).SortBy(x => x.Name).Limit(500).ToListAsync(cancellationToken);

    public async Task<ReportDataFeed?> GetAsync(string idOrCode, string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Client(clientId) & (MongoObjectId.IsValid(idOrCode) ? F.Eq(x => x.Id, idOrCode) : F.Regex(x => x.Code, MongoText.Exactly(idOrCode))))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> NameTakenAsync(string name, string? clientId, string? exceptId, CancellationToken cancellationToken = default) =>
        await Find(Client(clientId) & F.Regex(x => x.Name, MongoText.Exactly(name)) & (exceptId is null ? F.Empty : F.Ne(x => x.Id, exceptId))).AnyAsync(cancellationToken);

    /// <summary>Takes the next due feed for <paramref name="lease"/> (null when none is due).</summary>
    public Task<ReportDataFeed?> ClaimDueAsync(DateTime now, TimeSpan lease, CancellationToken cancellationToken = default) =>
        Collection.FindOneAndUpdateAsync<ReportDataFeed?>(
            F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.Status, ReportScheduleStatus.Active) & F.Lte(x => x.NextRunAt, now)
            & (F.Eq(x => x.LockedUntil, null) | F.Lt(x => x.LockedUntil, now)),
            Builders<ReportDataFeed>.Update.Set(x => x.LockedUntil, now + lease),
            new FindOneAndUpdateOptions<ReportDataFeed, ReportDataFeed?> { ReturnDocument = ReturnDocument.After, Sort = Builders<ReportDataFeed>.Sort.Ascending(x => x.NextRunAt) },
            cancellationToken);

    /// <summary>Records a run; with <paramref name="nextRunAt"/> (a timetable run) it also sets the next one and frees the feed.</summary>
    public Task RecordRunAsync(string id, DateTime ranAt, string? error, int rows, DateTime? nextRunAt, CancellationToken cancellationToken = default)
    {
        var update = Builders<ReportDataFeed>.Update.Set(x => x.LastRunAt, ranAt).Set(x => x.LastStatus, error is null ? "Sent" : "Failed").Set(x => x.LastError, error)
            .Set(x => x.LastRows, rows).Inc(x => x.RunCount, 1);
        if (nextRunAt is not null) update = update.Set(x => x.NextRunAt, nextRunAt).Set(x => x.LockedUntil, null);
        return Collection.UpdateOneAsync(F.Eq(x => x.Id, id), update, cancellationToken: cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<ReportDataFeed>(Builders<ReportDataFeed>.IndexKeys.Ascending(x => x.Status).Ascending(x => x.NextRunAt), new CreateIndexOptions { Name = "ix_platform_report_feed_due" }),
            new CreateIndexModel<ReportDataFeed>(Builders<ReportDataFeed>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code), new CreateIndexOptions { Name = "ix_platform_report_feed_code" })
        ], cancellationToken);
}
