using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Integration.Tracking;

/// <summary>Reads IoTAlert, written by Tracking's ZoneGeofenceEngine.</summary>
public sealed class MongoGeofenceAlertFeed(IMongoDatabase database) : IGeofenceAlertFeed
{
    public const string CollectionName = "IoTAlert";

    public Task<IReadOnlyList<GeofenceAlert>> GetSinceAsync(
        DateTime sinceUtc, IReadOnlyCollection<string> eventTypes, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.Tracking, "read IoT alerts", async () =>
        {
            var filter = Builders<BsonDocument>.Filter;
            var documents = await database.GetCollection<BsonDocument>(CollectionName)
                .Find(filter.Gte("raised_at", sinceUtc) & filter.In("event_type", eventTypes) & filter.Ne("is_deleted", true))
                .Sort(Builders<BsonDocument>.Sort.Ascending("raised_at"))
                .Limit(5000)
                .ToListAsync(cancellationToken);

            return (IReadOnlyList<GeofenceAlert>)documents.Select(document => new GeofenceAlert(
                Text(document, "alert_id") ?? document["_id"].ToString()!,
                document["raised_at"].ToUniversalTime(),
                Text(document, "asset_registration_id"),
                Text(document, "asset_name"),
                Text(document, "event_type") ?? "Alert",
                Text(document, "geofence_name"),
                Text(document, "site_name"),
                Text(document, "severity"),
                Text(document, "message"))).ToList();
        });

    private static string? Text(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsString && !string.IsNullOrWhiteSpace(value.AsString) ? value.AsString.Trim() : null;
}

/// <summary>Reads latitude / longitude of master_buildings and master_sites (by _id or code).</summary>
public sealed class MongoSiteCoordinates(IMongoDatabase database) : ISiteCoordinates
{
    public const string Sites = "master_sites";
    public const string Buildings = "master_buildings";

    public Task<GeoPoint?> GetAsync(string? siteId, string? buildingId, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.Administration, "read site coordinates", async () =>
            await PointAsync(Buildings, buildingId, cancellationToken) ?? await PointAsync(Sites, siteId, cancellationToken));

    private async Task<GeoPoint?> PointAsync(string collection, string? id, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        var filter = Builders<BsonDocument>.Filter;
        var byId = ObjectId.TryParse(id, out var objectId) ? filter.Eq("_id", objectId) : filter.Eq("_id", id);
        var document = await database.GetCollection<BsonDocument>(collection)
            .Find(byId | filter.Eq("code", id.Trim()))
            .FirstOrDefaultAsync(cancellationToken);

        return document is null ? null : GeoPoint.From(Number(document, "latitude"), Number(document, "longitude"));
    }

    private static double? Number(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsNumeric ? value.ToDouble() : null;
}
