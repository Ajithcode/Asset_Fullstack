using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Integration.Planning;

/// <summary>A building, floor or zone of a site (Master Data).</summary>
/// <param name="Kind">Building, Floor or Zone.</param>
public sealed record SitePlace(string Kind, string Id, string? Code, string Name, string? BuildingId, string? BuildingName, string? FloorId, string? FloorName);

/// <summary>A registered vehicle: an asset of a vehicle category (Assets).</summary>
public sealed record VehicleInfo(string Id, string Code, string? Name, string? Tag, string? Category, string? AssetType, string? Status, string? SiteId);

/// <summary>Read-only port to the site places and vehicles a movement plan uses.</summary>
public interface IPlanningSourceReader
{
    /// <summary>Buildings, floors and zones of the site (matched by its _id or code).</summary>
    Task<IReadOnlyList<SitePlace>> GetPlacesAsync(string siteId, string? siteCode, string? clientId, CancellationToken cancellationToken = default);

    /// <summary>Assets whose category is one of <paramref name="categories"/> (case ignored), by code.</summary>
    Task<IReadOnlyList<VehicleInfo>> GetVehiclesAsync(
        IReadOnlyCollection<string> categories, string? search, string? clientId, int limit, CancellationToken cancellationToken = default);
}

public sealed class MongoPlanningSourceReader(IMongoDatabase database) : IPlanningSourceReader
{
    public const string Buildings = "master_buildings";
    public const string Floors = "master_floors";
    public const string Zones = "master_zones";
    public const string Assets = "AssetRegistration";

    private static readonly FilterDefinitionBuilder<BsonDocument> Filter = Builders<BsonDocument>.Filter;

    public Task<IReadOnlyList<SitePlace>> GetPlacesAsync(string siteId, string? siteCode, string? clientId, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.MasterData, "read the site's buildings and zones", async () =>
        {
            var keys = siteCode is null || siteCode == siteId ? new[] { siteId } : [siteId, siteCode];
            var filter = Live(clientId) & Filter.In("site.id", keys);
            var places = new List<SitePlace>();
            foreach (var (collection, kind) in new[] { (Buildings, "Building"), (Floors, "Floor"), (Zones, "Zone") })
            {
                var documents = await database.GetCollection<BsonDocument>(collection).Find(filter).ToListAsync(cancellationToken);
                places.AddRange(documents.Select(document =>
                {
                    var id = document["_id"].ToString()!;
                    var code = Text(document, "code");
                    return new SitePlace(kind, id, code, Text(document, "name") ?? code ?? id,
                        kind == "Building" ? id : Text(document, "building_id"),
                        Text(document, "building_name"),
                        kind == "Floor" ? id : Text(document, "floor_id"),
                        Text(document, "floor_name"));
                }));
            }

            // Fill building names from the buildings themselves when the copy is missing.
            var buildingNames = places.Where(place => place.Kind == "Building").ToDictionary(place => place.Id, place => place.Name);
            return (IReadOnlyList<SitePlace>)places
                .Select(place => place.BuildingName is null && place.BuildingId is not null && buildingNames.TryGetValue(place.BuildingId, out var name)
                    ? place with { BuildingName = name }
                    : place)
                .ToList();
        });

    public Task<IReadOnlyList<VehicleInfo>> GetVehiclesAsync(
        IReadOnlyCollection<string> categories, string? search, string? clientId, int limit, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.Assets, "list vehicles", async () =>
        {
            if (categories.Count == 0)
            {
                return (IReadOnlyList<VehicleInfo>)[];
            }

            var filter = Live(clientId) & Filter.Or(categories.Select(category =>
                Filter.Regex("classification.category", new BsonRegularExpression($"^{Regex.Escape(category.Trim())}$", "i"))));
            if (!string.IsNullOrWhiteSpace(search))
            {
                var pattern = new BsonRegularExpression(Regex.Escape(search.Trim()), "i");
                filter &= Filter.Regex("asset_registration_id", pattern)
                          | Filter.Regex("basic_information.asset_name", pattern)
                          | Filter.Regex("basic_information.asset_tag", pattern)
                          | Filter.Regex("classification.asset_type", pattern);
            }

            var documents = await database.GetCollection<BsonDocument>(Assets)
                .Find(filter).Sort(Builders<BsonDocument>.Sort.Ascending("asset_registration_id")).Limit(limit)
                .ToListAsync(cancellationToken);
            return (IReadOnlyList<VehicleInfo>)documents.Select(document =>
            {
                var basic = Sub(document, "basic_information");
                var classification = Sub(document, "classification");
                var id = document["_id"].ToString()!;
                return new VehicleInfo(id, Text(document, "asset_registration_id") ?? Text(basic, "asset_tag") ?? id,
                    Text(basic, "asset_name"), Text(basic, "asset_tag"), Text(classification, "category"),
                    Text(classification, "asset_type"), Text(basic, "status"),
                    Text(Sub(Sub(document, "location_assignment"), "location"), "site_id"));
            }).ToList();
        });

    private static FilterDefinition<BsonDocument> Live(string? clientId)
    {
        var filter = Filter.Ne("is_deleted", true);
        return string.IsNullOrWhiteSpace(clientId)
            ? filter
            : filter & (Filter.Eq("client_id", clientId) | Filter.Eq("client_id", BsonNull.Value) | Filter.Exists("client_id", false));
    }

    private static BsonDocument Sub(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsBsonDocument ? value.AsBsonDocument : new BsonDocument();

    private static string? Text(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsString && !string.IsNullOrWhiteSpace(value.AsString)
            ? value.AsString.Trim()
            : null;
}
