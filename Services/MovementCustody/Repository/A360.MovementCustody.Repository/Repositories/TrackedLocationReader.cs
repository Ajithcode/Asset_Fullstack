using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Repository.Repositories;

/// <summary>A Tag Management tag mapped to an asset, with every id a reading may carry for it (lower case).</summary>
public sealed record TrackedTag(string TagId, string? Technology, IReadOnlyList<string> Keys);

/// <summary>Where a gateway is plotted on a floor plan (maps_plots, kind device). X / Y are percent of the plan.</summary>
public sealed record GatewayPlot(
    string GatewayId,
    string? GatewayName,
    string? FloorPlanId,
    double? X,
    double? Y,
    string? ZoneId,
    string? ZoneName,
    string? ZoneCode,
    string? FloorName,
    string? LocationPath);

/// <summary>
/// One stay of the asset in one place: a drawn zone, or a gateway that is not plotted in a zone. Built from the
/// asset's tag readings: consecutive readings in the same place, with no gap longer than the visit gap.
/// </summary>
/// <param name="PlaceKey">zone:{id} or gw:{gateway id}; equal keys are the same place.</param>
/// <param name="Location">Display path, e.g. "Plant A › Shop Floor › Line-02"; the gateway id when not plotted.</param>
public sealed record ObservedVisit(
    string PlaceKey,
    string Location,
    string? ZoneId,
    string? ZoneName,
    string? FloorPlanId,
    string? FloorName,
    IReadOnlyList<string> GatewayIds,
    IReadOnlyList<string> TagIds,
    DateTime ArrivedAt,
    DateTime LastSeenAt,
    int ReadingCount,
    double? X,
    double? Y);

public sealed record ObservedHistory(IReadOnlyList<ObservedVisit> Visits, bool Truncated);

/// <summary>A Tag Management mapping: the tag, its technology and the asset reference it names.</summary>
/// <param name="AssetReference">As written in TrackingTag: registration id, _id or asset tag.</param>
public sealed record TagMapping(string TagId, string? Technology, string AssetReference, IReadOnlyList<string> Keys);

/// <summary>The newest reading of one tag (lower-case tag id as read) in a time window.</summary>
/// <param name="GatewayId">The gateway that heard it, or for an RFID read the reader / portal name.</param>
/// <param name="Status">What the device reported ("online", ...).</param>
/// <param name="Source">Gateway (tag heard by a gateway) or RFID Read (portal / handheld read).</param>
/// <param name="LocationName">For an RFID read: where the reader is, as it reported.</param>
public sealed record LatestTagReading(
    string TagKey,
    string GatewayId,
    DateTime Timestamp,
    double? Rssi,
    double? Battery,
    string? Status = null,
    double? Latitude = null,
    double? Longitude = null,
    string Source = "Gateway",
    string? LocationName = null);

/// <summary>A drawn zone of a floor plan (maps_zones). Coordinates are percent of the plan.</summary>
public sealed record FloorPlanZone(
    string ZoneId,
    string? Code,
    string Name,
    string? ZoneType,
    string? Color,
    string? Shape,
    double X,
    double Y,
    double W,
    double H,
    IReadOnlyList<MapXY> Points,
    double? Radius);

/// <summary>A point on a floor plan, percent of the plan.</summary>
public sealed record MapXY(double X, double Y);

/// <summary>A floor plan (maps_floor_plans) with its drawn zones.</summary>
public sealed record FloorPlanMap(
    string FloorPlanId,
    string? Name,
    string? LocationPath,
    string? FileUrl,
    double? WidthMeters,
    double? HeightMeters,
    IReadOnlyList<FloorPlanZone> Zones);

public interface ITrackedLocationReader
{
    /// <summary>Tags mapped to the asset in Tag Management, plus the asset's own tag when it has no mapping.</summary>
    Task<IReadOnlyList<TrackedTag>> GetTagsAsync(RegisteredAsset asset, CancellationToken cancellationToken = default);

    /// <summary>The asset's zone visits between the two times, oldest first.</summary>
    Task<ObservedHistory> GetVisitsAsync(
        IReadOnlyList<TrackedTag> tags, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);

    /// <summary>The asset's most recent reading at any time, placed in its zone; null when never heard.</summary>
    Task<ObservedVisit?> GetLastSeenAsync(IReadOnlyList<TrackedTag> tags, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FloorPlanMap>> GetFloorPlansAsync(IReadOnlyCollection<string> floorPlanIds, CancellationToken cancellationToken = default);

    /// <summary>Every Tag Management tag that is mapped to an asset.</summary>
    Task<IReadOnlyList<TagMapping>> GetTagMappingsAsync(CancellationToken cancellationToken = default);

    /// <summary>The newest reading of each tag heard in [fromUtc, toUtc).</summary>
    Task<IReadOnlyList<LatestTagReading>> GetLatestPerTagAsync(DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);

    /// <summary>Where the gateways are plotted, keyed by lower-case gateway id; unplotted gateways are left out.</summary>
    Task<IReadOnlyDictionary<string, GatewayPlot>> GetGatewayPlotsAsync(IReadOnlyCollection<string> gatewayIds, CancellationToken cancellationToken = default);

    /// <summary>Every asset reference (registration id, _id, asset tag or code) that has a tag mapped in Tag Management.</summary>
    Task<IReadOnlySet<string>> GetMappedAssetReferencesAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Reads the Tracking and Administration collections of the same database (TrackingTag, NetworkTimeSeries,
/// maps_plots, maps_zones, maps_floor_plans). Read only; the same visit rules as Tracking's asset movement history.
/// </summary>
public sealed class TrackedLocationReader : ITrackedLocationReader
{
    private const string TagsCollection = "TrackingTag";
    private const string ReadingsCollection = "NetworkTimeSeries";
    private const string PlotsCollection = "maps_plots";
    private const string ZonesCollection = "maps_zones";
    private const string FloorPlansCollection = "maps_floor_plans";

    /// <summary>No reading in the same place for longer than this ends the visit (the asset left and came back).</summary>
    public static readonly TimeSpan MaxGap = TimeSpan.FromMinutes(10);

    /// <summary>Per-minute reading groups read at most; the history is marked truncated beyond.</summary>
    public const int MaxBuckets = 200_000;

    private static readonly Collation CaseInsensitive = new("en", strength: CollationStrength.Secondary);

    private readonly IMongoDatabase _database;

    public TrackedLocationReader(IMongoDatabase database)
    {
        _database = database;
    }

    private IMongoCollection<BsonDocument> C(string name) => _database.GetCollection<BsonDocument>(name);

    public async Task<IReadOnlyList<TrackedTag>> GetTagsAsync(RegisteredAsset asset, CancellationToken cancellationToken = default)
    {
        // A mapping may name the asset by its registration id (AR000001), its _id or its asset tag.
        var references = new BsonArray(new[] { asset.RegistrationId, asset.Id, asset.AssetTag }.OfType<string>().Distinct());
        var rows = await C(TagsCollection)
            .Find(
                new BsonDocument
                {
                    { "is_deleted", new BsonDocument("$ne", true) },
                    { "$or", new BsonArray
                        {
                            new BsonDocument("asset_registration_id", new BsonDocument("$in", references)),
                            new BsonDocument("asset_code", new BsonDocument("$in", references))
                        } }
                },
                new FindOptions { Collation = CaseInsensitive })
            .Project(new BsonDocument { { "tag_id", 1 }, { "value", 1 }, { "technology", 1 } })
            .ToListAsync(cancellationToken);

        var tags = rows
            .Select(row => (TagId: row.Text("tag_id"), Value: row.Text("value"), Technology: row.Text("technology")))
            .Where(row => row.TagId is not null)
            .Select(row => new TrackedTag(row.TagId!, row.Technology, Keys(row.TagId!, row.Value)))
            .ToList();

        if (tags.Count == 0 && asset.AssetTag is not null)
        {
            tags.Add(new TrackedTag(asset.AssetTag, null, Keys(asset.AssetTag, null)));
        }

        return tags;
    }

    public async Task<ObservedHistory> GetVisitsAsync(
        IReadOnlyList<TrackedTag> tags, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        var tagByKey = TagByKey(tags);
        if (tagByKey.Count == 0)
        {
            return new ObservedHistory([], false);
        }

        var pipeline = new[]
        {
            new BsonDocument("$match", new BsonDocument
            {
                { "timestamp", new BsonDocument { { "$gte", fromUtc }, { "$lt", toUtc } } },
                { "meta.tagid", new BsonDocument("$in", new BsonArray(tagByKey.Keys)) },
                { "meta.gatewayid", new BsonDocument("$nin", new BsonArray { BsonNull.Value, "" }) }
            }),
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", new BsonDocument
                    {
                        { "tag", new BsonDocument("$toLower", "$meta.tagid") },
                        { "gw", new BsonDocument("$toLower", "$meta.gatewayid") },
                        { "slot", new BsonDocument("$dateTrunc", new BsonDocument { { "date", "$timestamp" }, { "unit", "minute" } }) }
                    } },
                { "from", new BsonDocument("$min", "$timestamp") },
                { "to", new BsonDocument("$max", "$timestamp") },
                { "count", new BsonDocument("$sum", 1) }
            }),
            new BsonDocument("$sort", new BsonDocument { { "from", 1 }, { "_id.gw", 1 } }),
            new BsonDocument("$limit", MaxBuckets + 1)
        };

        var rows = await C(ReadingsCollection)
            // Tag and gateway ids are matched ignoring case: readings are not always written in lower case.
            .Aggregate<BsonDocument>(pipeline, new AggregateOptions { AllowDiskUse = true, Collation = CaseInsensitive }, cancellationToken)
            .ToListAsync(cancellationToken);

        var truncated = rows.Count > MaxBuckets;
        var buckets = rows
            .Take(MaxBuckets)
            .Where(row => row["_id"]["tag"].IsString && row["_id"]["gw"].IsString)
            .Select(row => new Bucket(
                row["_id"]["tag"].AsString,
                row["_id"]["gw"].AsString,
                row["from"].ToUniversalTime(),
                row["to"].ToUniversalTime(),
                row["count"].ToInt32()))
            .ToList();

        var plots = await GetPlotsAsync(buckets.Select(bucket => bucket.GatewayId).Distinct().ToList(), cancellationToken);

        return new ObservedHistory(Fold(buckets, plots, tagByKey), truncated);
    }

    public async Task<ObservedVisit?> GetLastSeenAsync(IReadOnlyList<TrackedTag> tags, CancellationToken cancellationToken = default)
    {
        var tagByKey = TagByKey(tags);
        if (tagByKey.Count == 0)
        {
            return null;
        }

        var last = await C(ReadingsCollection)
            .Find(
                new BsonDocument
                {
                    { "meta.tagid", new BsonDocument("$in", new BsonArray(tagByKey.Keys)) },
                    { "meta.gatewayid", new BsonDocument("$nin", new BsonArray { BsonNull.Value, "" }) }
                },
                new FindOptions { Collation = CaseInsensitive })
            .Sort(new BsonDocument("timestamp", -1))
            .Limit(1)
            .FirstOrDefaultAsync(cancellationToken);

        if (last is null || !last.Contains("meta") || !last["meta"].IsBsonDocument)
        {
            return null;
        }

        var meta = last["meta"].AsBsonDocument;
        var gateway = meta.Text("gatewayid")?.ToLowerInvariant();
        var tag = meta.Text("tagid")?.ToLowerInvariant();
        if (gateway is null || tag is null)
        {
            return null;
        }

        var at = last["timestamp"].ToUniversalTime();
        var plots = await GetPlotsAsync([gateway], cancellationToken);
        return Fold([new Bucket(tag, gateway, at, at, 1)], plots, tagByKey).FirstOrDefault();
    }

    public async Task<IReadOnlyList<FloorPlanMap>> GetFloorPlansAsync(
        IReadOnlyCollection<string> floorPlanIds, CancellationToken cancellationToken = default)
    {
        if (floorPlanIds.Count == 0)
        {
            return [];
        }

        var ids = new BsonArray(floorPlanIds);
        var plans = await C(FloorPlansCollection)
            .Find(new BsonDocument { { "is_deleted", new BsonDocument("$ne", true) }, { "floor_plan_id", new BsonDocument("$in", ids) } })
            .ToListAsync(cancellationToken);
        var zones = await C(ZonesCollection)
            .Find(new BsonDocument { { "is_deleted", new BsonDocument("$ne", true) }, { "floor_plan_id", new BsonDocument("$in", ids) } })
            .ToListAsync(cancellationToken);

        return floorPlanIds
            .Select(id =>
            {
                var plan = plans.FirstOrDefault(row => row.Text("floor_plan_id") == id);
                return new FloorPlanMap(
                    id,
                    plan?.Text("name"),
                    plan?.Text("location_path"),
                    plan?.Text("file_url"),
                    plan?.Number("width_meters"),
                    plan?.Number("height_meters"),
                    zones.Where(row => row.Text("floor_plan_id") == id
                            && !(row.TryGetValue("active", out var active) && active.IsBoolean && !active.AsBoolean))
                        .Select(ToZone)
                        .ToList());
            })
            .ToList();
    }

    public async Task<IReadOnlyList<TagMapping>> GetTagMappingsAsync(CancellationToken cancellationToken = default)
    {
        var rows = await C(TagsCollection)
            .Find(new BsonDocument
            {
                { "is_deleted", new BsonDocument("$ne", true) },
                { "asset_registration_id", new BsonDocument("$nin", new BsonArray { BsonNull.Value, "" }) }
            })
            .Project(new BsonDocument { { "tag_id", 1 }, { "value", 1 }, { "technology", 1 }, { "asset_registration_id", 1 } })
            .ToListAsync(cancellationToken);

        return rows
            .Select(row => (TagId: row.Text("tag_id"), Value: row.Text("value"), Technology: row.Text("technology"), Asset: row.Text("asset_registration_id")))
            .Where(row => row.TagId is not null && row.Asset is not null)
            .Select(row => new TagMapping(row.TagId!, row.Technology, row.Asset!, Keys(row.TagId!, row.Value)))
            .ToList();
    }

    public async Task<IReadOnlyList<LatestTagReading>> GetLatestPerTagAsync(
        DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        var notBlank = new BsonDocument("$nin", new BsonArray { BsonNull.Value, "" });
        var pipeline = new[]
        {
            new BsonDocument("$match", new BsonDocument
            {
                { "timestamp", new BsonDocument { { "$gte", fromUtc }, { "$lt", toUtc } } },
                { "meta.tagid", notBlank },
                { "meta.gatewayid", notBlank }
            }),
            new BsonDocument("$sort", new BsonDocument("timestamp", -1)),
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", new BsonDocument("$toLower", "$meta.tagid") },
                { "gatewayid", new BsonDocument("$first", new BsonDocument("$toLower", "$meta.gatewayid")) },
                { "timestamp", new BsonDocument("$first", "$timestamp") },
                { "rssi", new BsonDocument("$first", "$rssi") },
                { "battery", new BsonDocument("$first", "$battery") },
                { "status", new BsonDocument("$first", "$status") },
                { "latitude", new BsonDocument("$first", "$latitude") },
                { "longitude", new BsonDocument("$first", "$longitude") }
            })
        };

        var rows = await C(ReadingsCollection)
            .Aggregate<BsonDocument>(pipeline, new AggregateOptions { AllowDiskUse = true }, cancellationToken)
            .ToListAsync(cancellationToken);

        var readings = rows
            .Where(row => row["_id"].IsString && row["gatewayid"].IsString)
            .Select(row => new LatestTagReading(
                row["_id"].AsString,
                row["gatewayid"].AsString,
                row["timestamp"].ToUniversalTime(),
                row.Number("rssi"),
                row.Number("battery"),
                row.TryGetValue("status", out var status) && status.IsString ? status.AsString : null,
                row.Number("latitude"),
                row.Number("longitude")))
            .ToList();

        // RFID portals and handhelds report through Tag Management (POST /api/tag-ids/{tagId}/reads): last read per tag.
        var reads = await C(TagsCollection)
            .Find(new BsonDocument
            {
                { "is_deleted", new BsonDocument("$ne", true) },
                { "last_seen_at", new BsonDocument { { "$gte", fromUtc }, { "$lt", toUtc } } },
                { "last_seen_by", notBlank }
            })
            .ToListAsync(cancellationToken);

        foreach (var tag in reads)
        {
            var key = Text(tag, "tag_id");
            if (key is null)
            {
                continue;
            }

            readings.Add(new LatestTagReading(
                key.ToLowerInvariant(),
                Text(tag, "last_seen_by")!,
                tag["last_seen_at"].ToUniversalTime(),
                tag.Number("signal_dbm"),
                tag.Number("battery_percent"),
                null, null, null,
                "RFID Read",
                Text(tag, "location_name") ?? Text(tag, "site_name")));
        }

        return readings;
    }

    private static string? Text(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsString && !string.IsNullOrWhiteSpace(value.AsString) ? value.AsString.Trim() : null;

    public async Task<IReadOnlyDictionary<string, GatewayPlot>> GetGatewayPlotsAsync(
        IReadOnlyCollection<string> gatewayIds, CancellationToken cancellationToken = default) =>
        await GetPlotsAsync(gatewayIds, cancellationToken);

    /// <summary>zone:{id} (or zone:{plan}:{name}) for a plotted gateway in a zone, else gw:{gateway}. Equal keys are the same place.</summary>
    public static string PlaceKey(GatewayPlot? plot, string gatewayId) =>
        plot?.ZoneId is { } zoneId ? $"zone:{zoneId}"
        : plot?.ZoneName is { } zoneName ? $"zone:{plot.FloorPlanId}:{zoneName}"
        : $"gw:{gatewayId}";

    public async Task<IReadOnlySet<string>> GetMappedAssetReferencesAsync(CancellationToken cancellationToken = default)
    {
        var rows = await C(TagsCollection)
            .Find(new BsonDocument { { "is_deleted", new BsonDocument("$ne", true) } })
            .Project(new BsonDocument { { "asset_registration_id", 1 }, { "asset_code", 1 } })
            .ToListAsync(cancellationToken);

        return rows
            .SelectMany(row => new[] { row.Text("asset_registration_id"), row.Text("asset_code") })
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private async Task<Dictionary<string, GatewayPlot>> GetPlotsAsync(IReadOnlyCollection<string> gatewayIds, CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, GatewayPlot>(StringComparer.OrdinalIgnoreCase);
        if (gatewayIds.Count == 0)
        {
            return result;
        }

        var ids = new BsonArray(gatewayIds);
        var rows = await C(PlotsCollection)
            .Find(
                new BsonDocument
                {
                    { "is_deleted", new BsonDocument("$ne", true) },
                    { "kind", "device" },
                    { "$or", new BsonArray
                        {
                            new BsonDocument("device_id", new BsonDocument("$in", ids)),
                            new BsonDocument("item_id", new BsonDocument("$in", ids))
                        } }
                },
                new FindOptions { Collation = CaseInsensitive })
            .Sort(new BsonDocument { { "updated_at", -1 }, { "created_at", -1 }, { "_id", -1 } })
            .ToListAsync(cancellationToken);

        foreach (var row in rows)
        {
            var key = (row.Text("device_id") ?? row.Text("item_id"))?.ToLowerInvariant();
            if (key is null || result.ContainsKey(key))
            {
                continue;
            }

            var location = row.Sub("location");
            var zoneName = row.Text("zone_name") ?? location.Text("zone_name");
            result[key] = new GatewayPlot(
                key,
                row.Text("name"),
                row.Text("floor_plan_id"),
                row.Number("x"),
                row.Number("y"),
                row.Text("zone_id") ?? location.Text("zone_id"),
                zoneName,
                row.Text("zone_code") ?? location.Text("zone_code"),
                location.Text("floor_name"),
                LocationPath(location, row.Text("zone_name")));
        }

        return result;
    }

    /// <summary>Consecutive readings in the same place, with no gap longer than <see cref="MaxGap"/>, make one visit.</summary>
    private static List<ObservedVisit> Fold(
        IEnumerable<Bucket> buckets, IReadOnlyDictionary<string, GatewayPlot> plots, IReadOnlyDictionary<string, string> tagByKey)
    {
        var visits = new List<ObservedVisit>();
        Builder? open = null;

        foreach (var bucket in buckets.OrderBy(item => item.From).ThenBy(item => item.GatewayId))
        {
            var plot = plots.GetValueOrDefault(bucket.GatewayId);
            var place = PlaceKey(plot, bucket.GatewayId);
            var tagId = tagByKey.GetValueOrDefault(bucket.TagKey) ?? bucket.TagKey;

            if (open is not null && open.Place == place && bucket.From - open.Out <= MaxGap)
            {
                open.Add(bucket, plot, tagId);
                continue;
            }

            if (open is not null)
            {
                visits.Add(open.Build());
            }

            open = new Builder(place, plot, bucket, tagId);
        }

        if (open is not null)
        {
            visits.Add(open.Build());
        }

        return visits;
    }

    private static FloorPlanZone ToZone(BsonDocument row)
    {
        var points = row.TryGetValue("points", out var value) && value.IsBsonArray
            ? value.AsBsonArray.Where(point => point.IsBsonDocument)
                .Select(point => new MapXY(point.AsBsonDocument.Number("x") ?? 0, point.AsBsonDocument.Number("y") ?? 0))
                .ToList()
            : [];

        return new FloorPlanZone(
            row.Text("zone_id") ?? row["_id"].ToString()!,
            row.Text("code"),
            row.Text("name") ?? string.Empty,
            row.Text("zone_type"),
            row.Text("color"),
            row.Text("shape"),
            row.Number("x") ?? 0,
            row.Number("y") ?? 0,
            row.Number("w") ?? 0,
            row.Number("h") ?? 0,
            points,
            row.Number("radius"));
    }

    /// <summary>"Plant A › Shop Floor › Line-02": site down to the drawn zone (else the Master Data zone).</summary>
    private static string? LocationPath(BsonDocument location, string? drawnZone)
    {
        var levels = new[] { location.Text("site_name"), location.Text("building_name"), location.Text("floor_name"), drawnZone ?? location.Text("zone_name") }
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return levels.Count > 0 ? string.Join(" › ", levels) : location.Text("location_path");
    }

    private static Dictionary<string, string> TagByKey(IReadOnlyList<TrackedTag> tags)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in tags)
        {
            foreach (var key in tag.Keys)
            {
                result.TryAdd(key, tag.TagId);
            }
        }

        return result;
    }

    // "C3:00:00:99:13:8F" is written by the network server as "c3000099138f".
    public static List<string> Keys(string tagId, string? value) =>
        new[] { tagId, value }
            .OfType<string>()
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .SelectMany(id => new[] { id.Trim().ToLowerInvariant(), id.Replace(":", "").Replace("-", "").Trim().ToLowerInvariant() })
            .Distinct()
            .ToList();

    private sealed record Bucket(string TagKey, string GatewayId, DateTime From, DateTime To, int Count);

    private sealed class Builder(string place, GatewayPlot? plot, Bucket first, string tagId)
    {
        private readonly List<string> _gateways = [first.GatewayId];
        private readonly List<string> _tags = [tagId];
        private readonly List<GatewayPlot> _plots = plot is null ? [] : [plot];
        private int _readings = first.Count;

        public string Place { get; } = place;
        public DateTime Out { get; private set; } = first.To;

        public void Add(Bucket bucket, GatewayPlot? other, string tag)
        {
            if (!_gateways.Contains(bucket.GatewayId, StringComparer.OrdinalIgnoreCase))
            {
                _gateways.Add(bucket.GatewayId);
                if (other is not null)
                {
                    _plots.Add(other);
                }
            }

            if (!_tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
            {
                _tags.Add(tag);
            }

            if (bucket.To > Out)
            {
                Out = bucket.To;
            }

            _readings += bucket.Count;
        }

        /// <summary>The position is the middle of the plotted gateways that heard the asset: an estimate, not a fix.</summary>
        public ObservedVisit Build()
        {
            var placed = _plots.Where(item => item.X is not null && item.Y is not null).ToList();
            return new ObservedVisit(
                Place,
                plot?.LocationPath ?? plot?.ZoneName ?? plot?.GatewayName ?? first.GatewayId,
                plot?.ZoneId,
                plot?.ZoneName,
                plot?.FloorPlanId,
                plot?.FloorName,
                _gateways,
                _tags,
                first.From,
                Out,
                _readings,
                placed.Count == 0 ? null : Math.Round(placed.Average(item => item.X!.Value), 2),
                placed.Count == 0 ? null : Math.Round(placed.Average(item => item.Y!.Value), 2));
        }
    }
}

internal static class BsonNumbers
{
    public static double? Number(this BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsNumeric ? value.ToDouble() : null;
}
