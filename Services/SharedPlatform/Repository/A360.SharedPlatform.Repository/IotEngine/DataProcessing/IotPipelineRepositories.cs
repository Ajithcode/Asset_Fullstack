using A360.Repository.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.IotEngine.DataProcessing;

/// <summary>Per-minute pipeline figures; kept two weeks (TTL).</summary>
public sealed class IotPipelineRepository(IMongoDatabase database) : IMongoIndexConfigurator
{
    public const string CollectionName = "platform_iot_pipeline_minutes";
    private const int RetentionDays = 14;

    private IMongoCollection<IotPipelineMinute> Collection { get; } = database.GetCollection<IotPipelineMinute>(CollectionName);

    private static FilterDefinitionBuilder<IotPipelineMinute> F => Builders<IotPipelineMinute>.Filter;

    public static DateTime MinuteOf(DateTime at) => new(at.Year, at.Month, at.Day, at.Hour, at.Minute, 0, DateTimeKind.Utc);

    private static string IdOf(string? clientId, DateTime minute) => $"{clientId ?? "-"}:{minute:yyyyMMddHHmm}";

    /// <summary>Adds a batch to its minute (atomic, so parallel batches add up).</summary>
    public Task AddAsync(IotPipelineMinute batch, CancellationToken cancellationToken = default)
    {
        var minute = MinuteOf(batch.Minute);
        return Collection.UpdateOneAsync(F.Eq(x => x.Id, IdOf(batch.ClientId, minute)), Builders<IotPipelineMinute>.Update
            .SetOnInsert(x => x.ClientId, batch.ClientId).SetOnInsert(x => x.Minute, minute)
            .Inc(x => x.Received, batch.Received).Inc(x => x.Processed, batch.Processed).Inc(x => x.Duplicates, batch.Duplicates).Inc(x => x.Rejected, batch.Rejected)
            .Inc(x => x.IngestMs, batch.IngestMs).Inc(x => x.NormalizeMs, batch.NormalizeMs).Inc(x => x.EnrichMs, batch.EnrichMs)
            .Inc(x => x.ProcessMs, batch.ProcessMs).Inc(x => x.DistributeMs, batch.DistributeMs), new UpdateOptions { IsUpsert = true }, cancellationToken);
    }

    public async Task<long> ReceivedInMinuteAsync(string? clientId, DateTime at, CancellationToken cancellationToken = default) =>
        (await Collection.Find(F.Eq(x => x.Id, IdOf(clientId, MinuteOf(at)))).FirstOrDefaultAsync(cancellationToken))?.Received ?? 0;

    /// <summary>The minutes of a time span, oldest first (of every client when none is given).</summary>
    public async Task<IReadOnlyList<IotPipelineMinute>> BetweenAsync(string? clientId, DateTime from, DateTime to, CancellationToken cancellationToken = default)
    {
        var filter = F.Gte(x => x.Minute, from) & F.Lt(x => x.Minute, to);
        if (!string.IsNullOrWhiteSpace(clientId)) filter &= F.Eq(x => x.ClientId, clientId);
        return await Collection.Find(filter).SortBy(x => x.Minute).ToListAsync(cancellationToken);
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        await Collection.Indexes.CreateOneAsync(new CreateIndexModel<IotPipelineMinute>(
            Builders<IotPipelineMinute>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Minute),
            new CreateIndexOptions { Name = "ix_platform_iot_pipeline_client" }), cancellationToken: cancellationToken);
        await IotTtl.EnsureAsync<IotPipelineMinute>(database, CollectionName, "ttl_platform_iot_pipeline_minute", "minute", RetentionDays, cancellationToken);
    }
}

public sealed record IotStoredData(long Records, long Bytes);

/// <summary>
/// Roll-ups of readings: per device, metric and hour (Warm) or day (Cold), good numbers only. An hour is worked out again
/// whenever readings for it arrive, so late data and repeated runs give the same result.
/// </summary>
public sealed class IotRollupRepository(IMongoDatabase database) : IMongoIndexConfigurator
{
    public const string Hours = "platform_iot_reading_hours";
    public const string Days = "platform_iot_reading_days";
    public const string StateCollection = "platform_iot_rollup_state";

    private IMongoCollection<BsonDocument> Of(string name) => database.GetCollection<BsonDocument>(name);

    /// <summary>When readings were last rolled up.</summary>
    public async Task<DateTime?> LastRunAsync(CancellationToken cancellationToken = default) =>
        (await Of(StateCollection).Find(new BsonDocument("_id", "readings")).FirstOrDefaultAsync(cancellationToken))?["at"].ToUniversalTime();

    public Task SetLastRunAsync(DateTime at, CancellationToken cancellationToken = default) =>
        Of(StateCollection).UpdateOneAsync(new BsonDocument("_id", "readings"), new BsonDocument("$set", new BsonDocument("at", at)), new UpdateOptions { IsUpsert = true }, cancellationToken);

    /// <summary>The hours (of measuring) that readings which arrived in this time belong to.</summary>
    public async Task<IReadOnlyList<DateTime>> HoursTouchedAsync(DateTime from, DateTime to, CancellationToken cancellationToken = default)
    {
        var rows = await Of(IotReadingRepository.CollectionName).Aggregate<BsonDocument>(new[]
        {
            new BsonDocument("$match", new BsonDocument("received_at", new BsonDocument { ["$gte"] = from, ["$lt"] = to })),
            new BsonDocument("$group", new BsonDocument("_id", new BsonDocument("$dateTrunc", new BsonDocument { ["date"] = "$timestamp", ["unit"] = "hour" }))),
            new BsonDocument("$sort", new BsonDocument("_id", 1))
        }, cancellationToken: cancellationToken).ToListAsync(cancellationToken);
        return rows.Select(r => r["_id"].ToUniversalTime()).ToList();
    }

    public Task RollUpHourAsync(DateTime hour, IReadOnlyCollection<string?> withoutClients, CancellationToken cancellationToken = default) =>
        RunAsync(IotReadingRepository.CollectionName, new[]
        {
            new BsonDocument("$match", new BsonDocument
            {
                ["timestamp"] = new BsonDocument { ["$gte"] = hour, ["$lt"] = hour.AddHours(1) },
                ["client_id"] = new BsonDocument("$nin", new BsonArray(withoutClients.Select(c => c is null ? (BsonValue)BsonNull.Value : c)))
            }),
            new BsonDocument("$unwind", "$values"),
            new BsonDocument("$match", new BsonDocument { ["values.quality"] = IotQualities.Good, ["values.number"] = new BsonDocument("$type", "number") }),
            new BsonDocument("$sort", new BsonDocument("timestamp", 1)),
            Group("$values.key", new BsonDocument("$sum", 1), "$values.number", "$values.number", new BsonDocument("$sum", "$values.number"), "$values.number", "$values.unit"),
            Shape(hour), Merge(Hours)
        }, cancellationToken);

    public Task RollUpDayAsync(DateTime day, IReadOnlyCollection<string?> withoutClients, CancellationToken cancellationToken = default) =>
        RunAsync(Hours, new[]
        {
            new BsonDocument("$match", new BsonDocument
            {
                ["start"] = new BsonDocument { ["$gte"] = day, ["$lt"] = day.AddDays(1) },
                ["client_id"] = new BsonDocument("$nin", new BsonArray(withoutClients.Select(c => c is null ? (BsonValue)BsonNull.Value : c)))
            }),
            new BsonDocument("$sort", new BsonDocument("start", 1)),
            Group("$metric", new BsonDocument("$sum", "$count"), "$min", "$max", new BsonDocument("$sum", "$sum"), "$last", "$unit"), Shape(day), Merge(Days)
        }, cancellationToken);

    private static BsonDocument Group(string metric, BsonDocument count, string min, string max, BsonDocument sum, string last, string unit) => new("$group", new BsonDocument
    {
        ["_id"] = new BsonDocument { ["d"] = "$device_id", ["m"] = metric }, ["client_id"] = new BsonDocument("$first", "$client_id"), ["count"] = count,
        ["min"] = new BsonDocument("$min", min), ["max"] = new BsonDocument("$max", max), ["sum"] = sum, ["last"] = new BsonDocument("$last", last), ["unit"] = new BsonDocument("$last", unit)
    });

    private static BsonDocument Shape(DateTime start) => new("$project", new BsonDocument
    {
        ["_id"] = new BsonDocument("$concat", new BsonArray { "$_id.d", ":", "$_id.m", ":", start.ToString("yyyyMMddHH") }),
        ["device_id"] = "$_id.d", ["metric"] = "$_id.m", ["client_id"] = 1, ["start"] = new BsonDocument("$literal", start), ["count"] = 1, ["min"] = 1, ["max"] = 1, ["sum"] = 1,
        ["avg"] = new BsonDocument("$divide", new BsonArray { "$sum", "$count" }), ["last"] = 1, ["unit"] = 1
    });

    private static BsonDocument Merge(string into) => new("$merge", new BsonDocument { ["into"] = into, ["whenMatched"] = "replace", ["whenNotMatched"] = "insert" });

    private async Task RunAsync(string from, BsonDocument[] pipeline, CancellationToken cancellationToken)
    {
        using var cursor = await Of(from).AggregateAsync<BsonDocument>(pipeline, cancellationToken: cancellationToken);
        await cursor.MoveNextAsync(cancellationToken);
    }

    public async Task<long> DeleteBeforeAsync(string collection, string? clientId, DateTime before, CancellationToken cancellationToken = default) =>
        (await Of(collection).DeleteManyAsync(new BsonDocument { ["client_id"] = clientId is null ? BsonNull.Value : clientId, ["start"] = new BsonDocument("$lt", before) }, cancellationToken)).DeletedCount;

    /// <summary>How many records a client has in a collection, and about how much space they take (records × average size on disk before compression).</summary>
    public async Task<IotStoredData> StoredAsync(string collection, string? clientId, CancellationToken cancellationToken = default)
    {
        var filter = string.IsNullOrWhiteSpace(clientId) ? new BsonDocument() : new BsonDocument("client_id", clientId);
        var records = await Of(collection).CountDocumentsAsync(filter, cancellationToken: cancellationToken);
        if (records == 0) return new IotStoredData(0, 0);
        var stats = await Of(collection).Aggregate<BsonDocument>(new[] { new BsonDocument("$collStats", new BsonDocument("storageStats", new BsonDocument())) }, cancellationToken: cancellationToken)
            .FirstOrDefaultAsync(cancellationToken);
        var average = stats is not null && stats["storageStats"].AsBsonDocument.TryGetValue("avgObjSize", out var size) ? size.ToDouble() : 0;
        return new IotStoredData(records, (long)(records * average));
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        foreach (var name in new[] { Hours, Days })
        {
            await Of(name).Indexes.CreateManyAsync(
            [
                new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("client_id").Ascending("start"), new CreateIndexOptions { Name = $"ix_{name}_client" }),
                new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("start"), new CreateIndexOptions { Name = $"ix_{name}_start" })
            ], cancellationToken);
        }
    }
}
