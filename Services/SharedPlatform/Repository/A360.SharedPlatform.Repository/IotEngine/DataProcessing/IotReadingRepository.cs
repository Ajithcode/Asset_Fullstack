using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.IotEngine.DataProcessing;

public sealed record IotReadingQuery(string? ClientId, string DeviceId, string? MetricKey = null, DateTime? From = null, DateTime? To = null, int Limit = 500);

/// <summary>One bucket of a metric: good numeric values only.</summary>
public sealed record IotAggregateBucket(DateTime Start, long Count, double Min, double Max, double Avg, double Last);

public sealed record IotThroughput(DateTime Hour, long Readings);

public sealed record IotMetricWindow(string Metric, string? Unit, double Average, double Highest, long Devices);

/// <summary>Processed device messages. Readings expire <c>retentionDays</c> after they arrived (TTL index).</summary>
public sealed class IotReadingRepository(IMongoDatabase database, int retentionDays = 90) : IMongoIndexConfigurator
{
    public const string CollectionName = "platform_iot_readings";
    private const string TtlIndexName = "ttl_platform_iot_reading_received";

    private IMongoCollection<IotReading> Collection { get; } = database.GetCollection<IotReading>(CollectionName);

    private static FilterDefinitionBuilder<IotReading> F => Builders<IotReading>.Filter;

    /// <summary>Saves the reading; false when the device already sent this message id.</summary>
    public async Task<bool> TryInsertAsync(IotReading reading, CancellationToken cancellationToken = default)
    {
        reading.Id ??= MongoObjectId.Create();
        try
        {
            await Collection.InsertOneAsync(reading, cancellationToken: cancellationToken);
            return true;
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    private static FilterDefinition<IotReading> Filter(IotReadingQuery query)
    {
        var filter = F.Eq(x => x.DeviceId, query.DeviceId);
        if (!string.IsNullOrWhiteSpace(query.ClientId)) filter &= F.Eq(x => x.ClientId, query.ClientId);
        if (query.From is { } from) filter &= F.Gte(x => x.Timestamp, from);
        if (query.To is { } to) filter &= F.Lt(x => x.Timestamp, to);
        if (!string.IsNullOrWhiteSpace(query.MetricKey)) filter &= F.ElemMatch(x => x.Values, v => v.Key == query.MetricKey.Trim());
        return filter;
    }

    /// <summary>Newest first.</summary>
    public async Task<IReadOnlyList<IotReading>> SearchAsync(IotReadingQuery query, CancellationToken cancellationToken = default) =>
        await Collection.Find(Filter(query)).SortByDescending(x => x.Timestamp).Limit(Math.Clamp(query.Limit, 1, 5000)).ToListAsync(cancellationToken);

    public async Task<IotReading?> GetAsync(string id, string? clientId, CancellationToken cancellationToken = default)
    {
        if (!MongoObjectId.IsValid(id)) return null;
        var filter = F.Eq(x => x.Id, id);
        if (!string.IsNullOrWhiteSpace(clientId)) filter &= F.Eq(x => x.ClientId, clientId);
        return await Collection.Find(filter).FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>Min / max / average / last of a metric's good numbers per bucket (minute, hour or day, UTC).</summary>
    public async Task<IReadOnlyList<IotAggregateBucket>> AggregateAsync(
        string? clientId, string deviceId, string metricKey, DateTime from, DateTime to, string unit, CancellationToken cancellationToken = default)
    {
        var match = new BsonDocument { ["device_id"] = deviceId, ["timestamp"] = new BsonDocument { ["$gte"] = from, ["$lt"] = to } };
        if (!string.IsNullOrWhiteSpace(clientId)) match["client_id"] = clientId;
        var pipeline = new[]
        {
            new BsonDocument("$match", match),
            new BsonDocument("$unwind", "$values"),
            new BsonDocument("$match", new BsonDocument
            {
                ["values.key"] = metricKey, ["values.quality"] = IotQualities.Good, ["values.number"] = new BsonDocument("$type", "number")
            }),
            new BsonDocument("$sort", new BsonDocument("timestamp", 1)),
            new BsonDocument("$group", new BsonDocument
            {
                ["_id"] = new BsonDocument("$dateTrunc", new BsonDocument { ["date"] = "$timestamp", ["unit"] = unit }),
                ["count"] = new BsonDocument("$sum", 1),
                ["min"] = new BsonDocument("$min", "$values.number"),
                ["max"] = new BsonDocument("$max", "$values.number"),
                ["avg"] = new BsonDocument("$avg", "$values.number"),
                ["last"] = new BsonDocument("$last", "$values.number")
            }),
            new BsonDocument("$sort", new BsonDocument("_id", 1)),
            new BsonDocument("$limit", 5000)
        };
        var rows = await Collection.Aggregate<BsonDocument>(pipeline, cancellationToken: cancellationToken).ToListAsync(cancellationToken);
        return rows.Select(r => new IotAggregateBucket(
            r["_id"].ToUniversalTime(), r["count"].ToInt64(), r["min"].ToDouble(), r["max"].ToDouble(), r["avg"].ToDouble(), r["last"].ToDouble())).ToList();
    }

    /// <summary>Readings received since <paramref name="from"/>, per integration (connection).</summary>
    public async Task<Dictionary<string, long>> CountByConnectionSinceAsync(string? clientId, DateTime from, CancellationToken cancellationToken = default)
    {
        var match = new BsonDocument("received_at", new BsonDocument("$gte", from));
        if (!string.IsNullOrWhiteSpace(clientId)) match["client_id"] = clientId;
        var rows = await Collection.Aggregate<BsonDocument>(new[]
        {
            new BsonDocument("$match", match),
            new BsonDocument("$group", new BsonDocument { ["_id"] = "$connection_id", ["count"] = new BsonDocument("$sum", 1) })
        }, cancellationToken: cancellationToken).ToListAsync(cancellationToken);
        return rows.Where(r => r["_id"].IsString).ToDictionary(r => r["_id"].AsString, r => r["count"].ToInt64());
    }

    /// <summary>The device already sent this content (a message without an id) since then.</summary>
    public Task<bool> SeenAsync(string deviceId, string contentHash, DateTime since, CancellationToken cancellationToken = default) =>
        Collection.Find(F.Eq(x => x.DeviceId, deviceId) & F.Eq(x => x.ContentHash, contentHash) & F.Gte(x => x.ReceivedAt, since)).AnyAsync(cancellationToken);

    /// <summary>Deletes a client's readings that arrived before then (its Hot retention).</summary>
    public async Task<long> DeleteBeforeAsync(string? clientId, DateTime before, CancellationToken cancellationToken = default) =>
        (await Collection.DeleteManyAsync(F.Eq(x => x.ClientId, clientId) & F.Lt(x => x.ReceivedAt, before), cancellationToken)).DeletedCount;

    /// <summary>Good numbers of every device measured in a window, per metric: average, highest and how many devices.</summary>
    public async Task<IReadOnlyList<IotMetricWindow>> WindowAsync(string? clientId, DateTime from, DateTime to, CancellationToken cancellationToken = default)
    {
        var match = new BsonDocument("timestamp", new BsonDocument { ["$gte"] = from, ["$lt"] = to });
        if (!string.IsNullOrWhiteSpace(clientId)) match["client_id"] = clientId;
        var rows = await Collection.Aggregate<BsonDocument>(new[]
        {
            new BsonDocument("$match", match), new BsonDocument("$unwind", "$values"),
            new BsonDocument("$match", new BsonDocument { ["values.quality"] = IotQualities.Good, ["values.number"] = new BsonDocument("$type", "number") }),
            new BsonDocument("$group", new BsonDocument
            {
                ["_id"] = "$values.key", ["unit"] = new BsonDocument("$max", "$values.unit"), ["avg"] = new BsonDocument("$avg", "$values.number"),
                ["max"] = new BsonDocument("$max", "$values.number"), ["devices"] = new BsonDocument("$addToSet", "$device_id")
            }),
            new BsonDocument("$project", new BsonDocument { ["unit"] = 1, ["avg"] = 1, ["max"] = 1, ["devices"] = new BsonDocument("$size", "$devices") }),
            new BsonDocument("$sort", new BsonDocument { ["devices"] = -1, ["_id"] = 1 }), new BsonDocument("$limit", 12)
        }, cancellationToken: cancellationToken).ToListAsync(cancellationToken);
        return rows.Select(r => new IotMetricWindow(r["_id"].AsString, r["unit"].IsString ? r["unit"].AsString : null, r["avg"].ToDouble(), r["max"].ToDouble(), r["devices"].ToInt64())).ToList();
    }

    /// <summary>Readings received per hour since <paramref name="from"/>.</summary>
    public async Task<IReadOnlyList<IotThroughput>> ThroughputAsync(string? clientId, DateTime from, CancellationToken cancellationToken = default)
    {
        var match = new BsonDocument("received_at", new BsonDocument("$gte", from));
        if (!string.IsNullOrWhiteSpace(clientId)) match["client_id"] = clientId;
        var pipeline = new[]
        {
            new BsonDocument("$match", match),
            new BsonDocument("$group", new BsonDocument
            {
                ["_id"] = new BsonDocument("$dateTrunc", new BsonDocument { ["date"] = "$received_at", ["unit"] = "hour" }),
                ["count"] = new BsonDocument("$sum", 1)
            }),
            new BsonDocument("$sort", new BsonDocument("_id", 1))
        };
        var rows = await Collection.Aggregate<BsonDocument>(pipeline, cancellationToken: cancellationToken).ToListAsync(cancellationToken);
        return rows.Select(r => new IotThroughput(r["_id"].ToUniversalTime(), r["count"].ToInt64())).ToList();
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        await Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<IotReading>(
                Builders<IotReading>.IndexKeys.Ascending(x => x.DeviceId).Descending(x => x.Timestamp),
                new CreateIndexOptions { Name = "ix_platform_iot_reading_device_time" }),
            // A message id is kept once per device.
            new CreateIndexModel<IotReading>(
                Builders<IotReading>.IndexKeys.Ascending(x => x.DeviceId).Ascending(x => x.MessageId),
                new CreateIndexOptions<IotReading>
                {
                    Name = "ux_platform_iot_reading_message",
                    Unique = true,
                    PartialFilterExpression = Builders<IotReading>.Filter.Type(x => x.MessageId, BsonType.String)
                }),
            new CreateIndexModel<IotReading>(
                Builders<IotReading>.IndexKeys.Ascending(x => x.Timestamp),
                new CreateIndexOptions { Name = "ix_platform_iot_reading_time" })
        ], cancellationToken);
        await IotTtl.EnsureAsync<IotReading>(database, CollectionName, TtlIndexName, "received_at", retentionDays, cancellationToken);
    }
}

/// <summary>TTL indexes whose expiry follows a setting.</summary>
public static class IotTtl
{
    /// <summary>Creates the TTL index on <paramref name="field"/>, or changes its expiry when the setting changed.</summary>
    public static async Task EnsureAsync<T>(IMongoDatabase database, string collectionName, string indexName, string field, int days, CancellationToken cancellationToken)
    {
        var expireAfter = TimeSpan.FromDays(Math.Max(1, days));
        try
        {
            await database.GetCollection<T>(collectionName).Indexes.CreateOneAsync(new CreateIndexModel<T>(
                Builders<T>.IndexKeys.Ascending(field), new CreateIndexOptions { Name = indexName, ExpireAfter = expireAfter }), cancellationToken: cancellationToken);
        }
        catch (MongoCommandException exception) when (exception.Code is 85 or 86)  // IndexOptionsConflict / IndexKeySpecsConflict
        {
            await database.RunCommandAsync<BsonDocument>(new BsonDocument
            {
                ["collMod"] = collectionName,
                ["index"] = new BsonDocument { ["name"] = indexName, ["expireAfterSeconds"] = (long)expireAfter.TotalSeconds }
            }, cancellationToken: cancellationToken);
        }
    }
}

public sealed record IotRejectionQuery(string? ClientId, string? ConnectionId = null, string? Reason = null, string? DeviceKey = null, int Limit = 200);

/// <summary>Messages that couldn't be processed; kept <c>retentionDays</c> (TTL).</summary>
public sealed class IotRejectionRepository(IMongoDatabase database, int retentionDays = 14) : IMongoIndexConfigurator
{
    public const string CollectionName = "platform_iot_rejections";

    private IMongoCollection<IotRejectedMessage> Collection { get; } = database.GetCollection<IotRejectedMessage>(CollectionName);

    private static FilterDefinitionBuilder<IotRejectedMessage> F => Builders<IotRejectedMessage>.Filter;

    public Task AddManyAsync(IReadOnlyCollection<IotRejectedMessage> rejections, CancellationToken cancellationToken = default)
    {
        foreach (var rejection in rejections)
        {
            rejection.Id ??= MongoObjectId.Create();
        }

        return rejections.Count == 0 ? Task.CompletedTask : Collection.InsertManyAsync(rejections, cancellationToken: cancellationToken);
    }

    public async Task<IReadOnlyList<IotRejectedMessage>> SearchAsync(IotRejectionQuery query, CancellationToken cancellationToken = default)
    {
        var filter = F.Empty;
        if (!string.IsNullOrWhiteSpace(query.ClientId)) filter &= F.Eq(x => x.ClientId, query.ClientId);
        if (!string.IsNullOrWhiteSpace(query.ConnectionId)) filter &= F.Eq(x => x.ConnectionId, query.ConnectionId);
        if (!string.IsNullOrWhiteSpace(query.Reason)) filter &= F.Eq(x => x.Reason, query.Reason.Trim());
        if (!string.IsNullOrWhiteSpace(query.DeviceKey)) filter &= F.Eq(x => x.DeviceKey, query.DeviceKey.Trim());
        return await Collection.Find(filter).SortByDescending(x => x.ReceivedAt).Limit(Math.Clamp(query.Limit, 1, 1000)).ToListAsync(cancellationToken);
    }

    /// <summary>The messages set aside for a device for these reasons, oldest first, to process them again.</summary>
    public async Task<IReadOnlyList<IotRejectedMessage>> SetAsideAsync(
        string connectionId, string deviceKey, IReadOnlyCollection<string> reasons, int limit, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.ConnectionId, connectionId) & F.Regex(x => x.DeviceKey, MongoText.Exactly(deviceKey)) & F.In(x => x.Reason, reasons);
        return await Collection.Find(filter).SortBy(x => x.ReceivedAt).Limit(limit).ToListAsync(cancellationToken);
    }

    public Task DeleteAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) =>
        ids.Count == 0 ? Task.CompletedTask : Collection.DeleteManyAsync(F.In(x => x.Id, ids), cancellationToken);

    /// <summary>Rejections since <paramref name="from"/>, per integration (connection).</summary>
    public async Task<Dictionary<string, long>> CountByConnectionSinceAsync(string? clientId, DateTime from, CancellationToken cancellationToken = default)
    {
        var filter = F.Gte(x => x.ReceivedAt, from);
        if (!string.IsNullOrWhiteSpace(clientId)) filter &= F.Eq(x => x.ClientId, clientId);
        var rows = await Collection.Aggregate().Match(filter).Group(x => x.ConnectionId, g => new { ConnectionId = g.Key, Count = g.LongCount() }).ToListAsync(cancellationToken);
        return rows.Where(r => r.ConnectionId is not null).ToDictionary(r => r.ConnectionId!, r => r.Count);
    }

    /// <summary>Rejections per reason since <paramref name="from"/>.</summary>
    public async Task<Dictionary<string, long>> CountByReasonAsync(string? clientId, DateTime from, CancellationToken cancellationToken = default)
    {
        var filter = F.Gte(x => x.ReceivedAt, from);
        if (!string.IsNullOrWhiteSpace(clientId)) filter &= F.Eq(x => x.ClientId, clientId);
        var rows = await Collection.Aggregate().Match(filter).Group(x => x.Reason, g => new { Reason = g.Key, Count = g.LongCount() }).ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.Reason, r => r.Count);
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        await Collection.Indexes.CreateOneAsync(new CreateIndexModel<IotRejectedMessage>(
            Builders<IotRejectedMessage>.IndexKeys.Ascending(x => x.ConnectionId).Descending(x => x.ReceivedAt),
            new CreateIndexOptions { Name = "ix_platform_iot_rejection_connection" }), cancellationToken: cancellationToken);
        await IotTtl.EnsureAsync<IotRejectedMessage>(database, CollectionName, "ttl_platform_iot_rejection_received", "received_at", retentionDays, cancellationToken);
    }
}
