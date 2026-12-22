using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.ReportAnalytics.Repository.Repositories;

/// <summary>Which readings the Asset Movement report covers. Null bounds and filters mean no limit.</summary>
public sealed record AssetMovementQuery(
    DateTime? FromUtc,
    DateTime? ToUtcExclusive,
    string? TenantId,
    string? ClientId,
    string? AssetId,
    string? Category,
    string? SubCategory,
    int MaxRecords);

/// <summary>
/// One zone visit (a ZoneVisit document) of an asset: zone, the device that decided it, zone in / out (ZoneOutUtc null while the
/// asset is still there), the zone it came from.
/// </summary>
public sealed record AssetZoneVisit(
    string AssetId,
    string? AssetName,
    string? Category,
    string? SubCategory,
    string TagId,
    string? ZoneId,
    string? ZoneName,
    string? DeviceId,
    string? DeviceName,
    string DeviceType,
    DateTime ZoneInUtc,
    DateTime? ZoneOutUtc,
    double DurationSeconds,
    string? FromZone);

/// <param name="Note">Set when the period starts before the fast-mode cut-over (no ZoneVisit data before it).</param>
public sealed record AssetMovementResult(IReadOnlyList<AssetZoneVisit> Visits, bool Truncated, string? Note = null);

public interface IAssetMovementReportRepository
{
    Task<AssetMovementResult> GetAsync(AssetMovementQuery query, CancellationToken cancellationToken = default);
}

/// <summary>
/// Assets are found through their tag mappings: Tag Management (TrackingTag.asset_registration_id, matched on tag_id or value)
/// and the asset's own tag (AssetRegistration.basic_information.asset_tag). Their visits come from ZoneVisit, written by the fast
/// resolver: one document per visit with the zone id and the device that decided it. Zone names are resolved from the stored
/// zone id (current Master Data name), never from where a device is plotted now, so moving or removing a device keeps history.
/// Period semantics are those of Location History: every visit that overlaps the period. Nothing is copied; read live.
/// </summary>
public sealed class AssetMovementReportRepository : IAssetMovementReportRepository
{
    private const string AssetRegistrationCollection = "AssetRegistration";
    private const string TrackingTagCollection = "TrackingTag";
    private const string ZoneVisitCollection = "ZoneVisit";
    private const string MapPlotCollection = "maps_plots";
    private const string DeviceCollection = "IoTDevice";

    /// <summary>Fast-mode cut-over, 27 Nov 2026 18:13 IST. ZoneVisit has no data before it and the old per-gateway logic is not used.</summary>
    public static readonly DateTime CutOverUtc = new(2026, 11, 27, 12, 43, 0, DateTimeKind.Utc);

    public const string CutOverNote =
        "Zone visits are recorded since the fast-mode cut-over (27 Nov 2026 18:13 IST); nothing before it is included in this report.";

    // Tags and device ids are matched ignoring case (the network server writes lower case, plots hold upper case).
    private static readonly Collation CaseInsensitive = new("en", strength: CollationStrength.Secondary);

    private readonly IMongoDatabase _database;

    public AssetMovementReportRepository(IMongoDatabase database)
    {
        _database = database;
    }

    public async Task<AssetMovementResult> GetAsync(AssetMovementQuery query, CancellationToken cancellationToken = default)
    {
        var note = query.FromUtc is null || query.FromUtc < CutOverUtc ? CutOverNote : null;
        var assetsByKey = await GetAssetsByTagKeyAsync(query, cancellationToken);
        if (assetsByKey.Count == 0)
        {
            return new AssetMovementResult([], false, note);
        }

        var from = query.FromUtc is null || query.FromUtc < CutOverUtc ? CutOverUtc : query.FromUtc.Value;
        var and = new BsonArray
        {
            new BsonDocument("tagId", new BsonDocument("$in", new BsonArray(assetsByKey.Keys.Select(key => key.ToLowerInvariant()).Distinct()))),
            // overlap: entered before the period ends and not left before it starts (an open visit is still there)
            new BsonDocument("$or", new BsonArray
            {
                new BsonDocument("exitedAt", BsonNull.Value),
                new BsonDocument("exitedAt", new BsonDocument("$gte", from))
            })
        };

        if (query.ToUtcExclusive is not null)
        {
            and.Add(new BsonDocument("enteredAt", new BsonDocument("$lt", query.ToUtcExclusive.Value)));
        }

        var visits = _database.GetCollection<BsonDocument>(ZoneVisitCollection);
        var rows = await visits
            .Find(new BsonDocument("$and", and), new FindOptions { Collation = CaseInsensitive })
            .Sort(new BsonDocument { { "enteredAt", 1 }, { "_id", 1 } })
            .Limit(query.MaxRecords + 1)
            .ToListAsync(cancellationToken);

        var truncated = rows.Count > query.MaxRecords;
        if (truncated)
        {
            rows.RemoveRange(query.MaxRecords, rows.Count - query.MaxRecords);
        }

        // From Zone = the zone of the tag's previous visit (the one just before its first row here, then the rows themselves).
        var previousZone = new Dictionary<string, string?>(StringComparer.Ordinal); // visit id -> zone id of the visit before it
        foreach (var group in rows.GroupBy(row => Text(row, "tagId") ?? string.Empty))
        {
            string? before = null;
            var first = group.First();
            var earlier = await visits
                .Find(new BsonDocument { { "tagId", group.Key }, { "enteredAt", new BsonDocument("$lt", first["enteredAt"]) } })
                .Sort(new BsonDocument { { "enteredAt", -1 }, { "_id", -1 } })
                .Limit(1)
                .FirstOrDefaultAsync(cancellationToken);
            before = Text(earlier, "zoneId");
            foreach (var row in group)
            {
                previousZone[row["_id"].ToString()!] = before;
                before = Text(row, "zoneId");
            }
        }

        var zoneNames = await A360.Repository.Repositories.ZoneNames.GetAsync(_database, cancellationToken);
        var storedZones = await GetStoredZoneNamesAsync(cancellationToken);
        string? ZoneName(string? zoneId) =>
            zoneId is null ? null : zoneNames.Resolve(zoneId, storedZones.GetValueOrDefault(zoneId)) ?? zoneId;

        var devices = await GetDevicesAsync(
            rows.Select(row => Text(row, "deviceId")).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            cancellationToken);

        var now = DateTime.UtcNow;
        var result = new List<AssetZoneVisit>(rows.Count);
        foreach (var row in rows)
        {
            var tag = Text(row, "tagId") ?? string.Empty;
            if (!assetsByKey.TryGetValue(tag, out var mapped))
            {
                continue;
            }

            var entered = row["enteredAt"].ToUniversalTime();
            DateTime? exited = row.GetValue("exitedAt", BsonNull.Value).IsValidDateTime ? row["exitedAt"].ToUniversalTime() : null;
            var seconds = Math.Max(0, ((exited ?? now) - entered).TotalSeconds);
            var zoneId = Text(row, "zoneId");
            var deviceId = Text(row, "deviceId");
            var device = deviceId is null ? default : devices.GetValueOrDefault(deviceId);
            var fromZoneId = previousZone.GetValueOrDefault(row["_id"].ToString()!);

            result.Add(new AssetZoneVisit(
                mapped.Asset.AssetId,
                mapped.Asset.Name,
                mapped.Asset.Category,
                mapped.Asset.SubCategory,
                mapped.TagId,
                zoneId,
                ZoneName(zoneId),
                deviceId,
                device.Name,
                device.Type ?? "Gateway",
                entered,
                exited,
                seconds,
                ZoneName(fromZoneId)));
        }

        return new AssetMovementResult(
            result.OrderBy(visit => visit.ZoneInUtc).ThenBy(visit => visit.AssetId, StringComparer.OrdinalIgnoreCase).ToList(),
            truncated,
            note);
    }

    /// <summary>Device name and kind by device id. A device named Repeater… is a repeater, anything else a gateway.</summary>
    private async Task<Dictionary<string, (string? Name, string? Type)>> GetDevicesAsync(
        IReadOnlyCollection<string> deviceIds,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, (string? Name, string? Type)>(StringComparer.OrdinalIgnoreCase);
        if (deviceIds.Count == 0)
        {
            return result;
        }

        var devices = await _database.GetCollection<BsonDocument>(DeviceCollection)
            .Find(new BsonDocument("device_id", new BsonDocument("$in", new BsonArray(deviceIds))), new FindOptions { Collation = CaseInsensitive })
            .Project(new BsonDocument { { "device_id", 1 }, { "device_name", 1 } })
            .ToListAsync(cancellationToken);

        foreach (var device in devices)
        {
            var id = Text(device, "device_id");
            var name = Text(device, "device_name");
            if (id is not null)
            {
                result.TryAdd(id, (name, name?.Contains("repeater", StringComparison.OrdinalIgnoreCase) == true ? "Repeater" : "Gateway"));
            }
        }

        return result;
    }

    /// <summary>Last stored zone name per zone id (floor-plan plots, deleted ones too), used only when Master Data no longer has the zone.</summary>
    private async Task<Dictionary<string, string>> GetStoredZoneNamesAsync(CancellationToken cancellationToken)
    {
        var plots = await _database.GetCollection<BsonDocument>(MapPlotCollection)
            .Find(new BsonDocument("zone_id", new BsonDocument("$nin", new BsonArray { BsonNull.Value, "" })))
            .Project(new BsonDocument { { "zone_id", 1 }, { "zone_name", 1 } })
            .Sort(new BsonDocument { { "updated_at", -1 } })
            .ToListAsync(cancellationToken);

        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var plot in plots)
        {
            var id = Text(plot, "zone_id");
            var name = Text(plot, "zone_name");
            if (id is not null && name is not null)
            {
                names.TryAdd(id, name);
            }
        }

        return names;
    }

    /// <summary>Every id a reading may carry for a mapped tag (lower case, also without ':' / '-') → the tag and its asset.</summary>
    private async Task<Dictionary<string, (string TagId, Asset Asset)>> GetAssetsByTagKeyAsync(
        AssetMovementQuery query,
        CancellationToken cancellationToken)
    {
        var assets = await GetAssetsAsync(query, cancellationToken);
        var result = new Dictionary<string, (string TagId, Asset Asset)>(StringComparer.OrdinalIgnoreCase);
        if (assets.Count == 0)
        {
            return result;
        }

        // A mapping may name the asset by its registration id (AR000001), its asset tag or its _id: all resolve to the asset.
        var byReference = new Dictionary<string, Asset>(StringComparer.OrdinalIgnoreCase);
        foreach (var asset in assets)
        {
            byReference.TryAdd(asset.AssetId, asset);
            byReference.TryAdd(asset.MongoId, asset);
            if (asset.AssetTag is not null)
            {
                byReference.TryAdd(asset.AssetTag, asset);
            }
        }

        var mappings = await _database.GetCollection<BsonDocument>(TrackingTagCollection)
            .Find(new BsonDocument
            {
                { "is_deleted", new BsonDocument("$ne", true) },
                { "asset_registration_id", new BsonDocument("$nin", new BsonArray { BsonNull.Value, "" }) }
            })
            .Project(new BsonDocument { { "tag_id", 1 }, { "value", 1 }, { "asset_registration_id", 1 } })
            .ToListAsync(cancellationToken);

        foreach (var mapping in mappings)
        {
            var tagId = Text(mapping, "tag_id");
            var reference = Text(mapping, "asset_registration_id");
            if (tagId is null || reference is null || !byReference.TryGetValue(reference, out var asset))
            {
                continue;
            }

            foreach (var key in Keys(tagId, Text(mapping, "value")))
            {
                result.TryAdd(key, (tagId, asset));
            }
        }

        // The tag written on the asset itself, when Tag Management has no mapping for it.
        foreach (var asset in assets.Where(asset => asset.AssetTag is not null))
        {
            foreach (var key in Keys(asset.AssetTag!, null))
            {
                result.TryAdd(key, (asset.AssetTag!, asset));
            }
        }

        return result;
    }

    private async Task<List<Asset>> GetAssetsAsync(AssetMovementQuery query, CancellationToken cancellationToken)
    {
        var match = new BsonDocument
        {
            { "is_deleted", new BsonDocument("$ne", true) },
            { "asset_registration_id", new BsonDocument("$nin", new BsonArray { BsonNull.Value, "" }) }
        };

        if (!string.IsNullOrWhiteSpace(query.TenantId))
        {
            match["tenant_id"] = query.TenantId.Trim();
        }

        if (!string.IsNullOrWhiteSpace(query.ClientId))
        {
            match["client_id"] = query.ClientId.Trim();
        }

        if (!string.IsNullOrWhiteSpace(query.Category))
        {
            match["classification.category"] = query.Category.Trim();
        }

        if (!string.IsNullOrWhiteSpace(query.SubCategory))
        {
            match["classification.sub_category"] = query.SubCategory.Trim();
        }

        if (!string.IsNullOrWhiteSpace(query.AssetId))
        {
            // The registration id (AR000001), the asset tag, or the Mongo _id.
            var value = query.AssetId.Trim();
            var anyOf = new BsonArray
            {
                new BsonDocument("asset_registration_id", value),
                new BsonDocument("basic_information.asset_tag", value)
            };

            if (ObjectId.TryParse(value, out var objectId))
            {
                anyOf.Add(new BsonDocument("_id", objectId));
            }

            match["$or"] = anyOf;
        }

        var rows = await _database.GetCollection<BsonDocument>(AssetRegistrationCollection)
            .Find(match, new FindOptions { Collation = CaseInsensitive })
            .Project(new BsonDocument
            {
                { "asset_registration_id", 1 },
                { "basic_information.asset_name", 1 },
                { "basic_information.asset_tag", 1 },
                { "classification.category", 1 },
                { "classification.sub_category", 1 }
            })
            .ToListAsync(cancellationToken);

        return rows
            .Select(row =>
            {
                var basic = Sub(row, "basic_information");
                var classification = Sub(row, "classification");
                return new Asset(
                    row["_id"].ToString()!,
                    Text(row, "asset_registration_id")!,
                    Text(basic, "asset_tag"),
                    Text(basic, "asset_name"),
                    Text(classification, "category"),
                    Text(classification, "sub_category"));
            })
            .Where(asset => asset.AssetId is not null)
            .ToList();
    }

    // "C3:00:00:99:13:8F" is written by the network server as "c3000099138f".
    private static IEnumerable<string> Keys(string tagId, string? value)
    {
        foreach (var id in new[] { tagId, value })
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            yield return id.Trim().ToLowerInvariant();
            yield return id.Replace(":", "").Replace("-", "").Replace(" ", "").Trim().ToLowerInvariant();
        }
    }

    private static BsonDocument? Sub(BsonDocument? document, string name) =>
        document is not null && document.TryGetValue(name, out var value) && value.IsBsonDocument ? value.AsBsonDocument : null;

    private static string? Text(BsonDocument? document, string name)
    {
        if (document is null || !document.TryGetValue(name, out var value) || value.IsBsonNull)
        {
            return null;
        }

        var text = value.ToString()?.Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }

    private sealed record Asset(string MongoId, string AssetId, string? AssetTag, string? Name, string? Category, string? SubCategory);
}
