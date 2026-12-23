using A360.Repository.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Tracking.Api.Telemetry;

/// <summary>Activity of one gateway / repeater in a window: how many time buckets had data, messages and RSSI.</summary>
/// <param name="Day">Local day (yyyy-MM-dd) when the read was split per day, else null.</param>
public sealed record ActivityRow(string Key, string? Day, int Buckets, long Messages, double RssiSum, long RssiCount, double? RssiMin);

/// <summary>
/// Read-only data-gap statistics per gateway / repeater (uptime, messages, RSSI), used by Device Health &amp; Status and Analytics &amp; Insights.
/// A bucket (default 2 min, the Offline rule) counts as "up" when the device itself reported a reading (NetworkTimeSeries, gatewayid = device)
/// or, for a repeater, a gateway heard its beacon (GatewayTimeSeries, tagid = device id), the same two sources as <see cref="DeviceStatusReader"/>.
/// One aggregation per call; uses the meta.gatewayid / meta.tagid + timestamp indexes, so only the listed devices are scanned.
/// </summary>
public sealed class GatewayActivityReader(IMongoDatabase database)
{
    public const int BucketSeconds = 120;

    /// <summary>Total number of buckets in [from, to] (the denominator of an uptime percentage).</summary>
    public static int BucketCount(DateTime from, DateTime to) =>
        (int)(new DateTimeOffset(to).ToUnixTimeMilliseconds() / (BucketSeconds * 1000L) - new DateTimeOffset(from).ToUnixTimeMilliseconds() / (BucketSeconds * 1000L) + 1);

    /// <param name="keys">Normalized device ids (lower case, no ':').</param>
    /// <param name="timeZone">IANA zone used to split per day; null = one row per device for the whole window.</param>
    public async Task<List<ActivityRow>> GetAsync(IEnumerable<string> keys, DateTime from, DateTime to, string? timeZone, CancellationToken ct)
    {
        var ids = keys.Where(k => !string.IsNullOrWhiteSpace(k)).Select(DeviceStatusReader.Normalize).Distinct().ToList();
        if (ids.Count == 0) return [];
        var variants = new BsonArray(ids.SelectMany(i => new[] { i, i.ToUpperInvariant() }).Distinct());
        var range = new BsonDocument { { "$gte", from }, { "$lte", to } };
        var bucketMs = BucketSeconds * 1000L;
        BsonDocument Bucket() => new("$floor", new BsonDocument("$divide", new BsonArray { new BsonDocument("$toLong", "$timestamp"), bucketMs }));

        var sums = new BsonDocument
        {
            { "n", new BsonDocument("$sum", 1) },
            { "rs", new BsonDocument("$sum", new BsonDocument("$cond", new BsonArray { new BsonDocument("$isNumber", "$rssi"), "$rssi", 0 })) },
            { "rn", new BsonDocument("$sum", new BsonDocument("$cond", new BsonArray { new BsonDocument("$isNumber", "$rssi"), 1, 0 })) },
            { "rmin", new BsonDocument("$min", "$rssi") },
        };
        var beaconSums = new BsonDocument
        {
            { "n", new BsonDocument("$sum", 0) }, { "rs", new BsonDocument("$sum", 0) }, { "rn", new BsonDocument("$sum", 0) },
            { "rmin", new BsonDocument("$min", BsonNull.Value) },
        };

        BsonDocument GroupId(string idField) => new() { { "g", new BsonDocument("$toLower", idField) }, { "b", Bucket() } };
        BsonDocument Group(BsonDocument id, BsonDocument acc) => new("$group", new BsonDocument("_id", id).AddRange(acc));

        BsonValue dayExpr = timeZone is null
            ? BsonNull.Value
            : new BsonDocument("$dateToString", new BsonDocument
            {
                { "format", "%Y-%m-%d" },
                { "date", new BsonDocument("$toDate", new BsonDocument("$multiply", new BsonArray { "$_id.b", bucketMs })) },
                { "timezone", timeZone },
            });

        var pipeline = new[]
        {
            new BsonDocument("$match", new BsonDocument { { "timestamp", range }, { "device_trigger", new BsonDocument("$ne", "out") }, { "meta.gatewayid", new BsonDocument("$in", variants) } }),
            Group(GroupId("$meta.gatewayid"), sums),
            new BsonDocument("$unionWith", new BsonDocument
            {
                { "coll", "GatewayTimeSeries" },
                { "pipeline", new BsonArray
                    {
                        new BsonDocument("$match", new BsonDocument { { "timestamp", range }, { "meta.tagid", new BsonDocument("$in", variants) } }),
                        Group(GroupId("$meta.tagid"), beaconSums),
                    } },
            }),
            // the same device + bucket from both sources counts once
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", "$_id" },
                { "n", new BsonDocument("$sum", "$n") }, { "rs", new BsonDocument("$sum", "$rs") }, { "rn", new BsonDocument("$sum", "$rn") },
                { "rmin", new BsonDocument("$min", "$rmin") },
            }),
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", new BsonDocument { { "g", "$_id.g" }, { "d", dayExpr } } },
                { "buckets", new BsonDocument("$sum", 1) }, { "n", new BsonDocument("$sum", "$n") },
                { "rs", new BsonDocument("$sum", "$rs") }, { "rn", new BsonDocument("$sum", "$rn") }, { "rmin", new BsonDocument("$min", "$rmin") },
            }),
        };

        var rows = await database.GetCollection<BsonDocument>("NetworkTimeSeries")
            .Aggregate<BsonDocument>(pipeline, new AggregateOptions { AllowDiskUse = true }, ct).ToListAsync(ct);
        return rows.Select(r =>
        {
            var id = r["_id"].AsBsonDocument;
            return new ActivityRow(
                DeviceStatusReader.Normalize(id["g"].AsString),
                id.TryGetValue("d", out var d) && d.IsString ? d.AsString : null,
                r["buckets"].ToInt32(), r["n"].ToInt64(), r["rs"].ToDouble(), r["rn"].ToInt64(),
                r.TryGetValue("rmin", out var m) && m.IsNumeric ? m.ToDouble() : null);
        }).ToList();
    }

    /// <summary>Readings per device in the last <paramref name="minutes"/> minutes (messages / min).</summary>
    public async Task<Dictionary<string, long>> RecentMessagesAsync(IEnumerable<string> keys, DateTime now, int minutes, CancellationToken ct)
    {
        var ids = keys.Select(DeviceStatusReader.Normalize).Distinct().ToList();
        if (ids.Count == 0) return [];
        var variants = new BsonArray(ids.SelectMany(i => new[] { i, i.ToUpperInvariant() }).Distinct());
        var rows = await database.GetCollection<BsonDocument>("NetworkTimeSeries").Aggregate<BsonDocument>(new[]
        {
            new BsonDocument("$match", new BsonDocument { { "timestamp", new BsonDocument("$gte", now.AddMinutes(-minutes)) }, { "device_trigger", new BsonDocument("$ne", "out") }, { "meta.gatewayid", new BsonDocument("$in", variants) } }),
            new BsonDocument("$group", new BsonDocument { { "_id", new BsonDocument("$toLower", "$meta.gatewayid") }, { "n", new BsonDocument("$sum", 1) } }),
        }, cancellationToken: ct).ToListAsync(ct);
        return rows.Where(r => r["_id"].IsString).ToDictionary(r => DeviceStatusReader.Normalize(r["_id"].AsString), r => r["n"].ToInt64());
    }
}
