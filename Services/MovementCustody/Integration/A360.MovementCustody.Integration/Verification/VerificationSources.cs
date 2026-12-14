using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Integration.Verification;

/// <summary>A site in Master Data (master_sites).</summary>
public sealed record VerificationSite(string Id, string? Code, string Name, string? City, string? ClientId);

/// <summary>A zone in Master Data (master_zones) with the assets registered in it (Assets module).</summary>
public sealed record VerificationZoneInfo(
    string Id, string? Code, string Name, string? SiteId, string? BuildingName, string? FloorName, int AssetCount);

/// <summary>A user in Administration › User Management (user_management_users).</summary>
/// <param name="UserId">user_id, or _id when the user has none: what the campaign keeps.</param>
public sealed record VerificationUser(
    string UserId, string Name, string? UserName, string? Email, string? Department, string? JobTitle, string? Status)
{
    public bool IsActive => string.IsNullOrWhiteSpace(Status) || string.Equals(Status, "Active", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Read-only port to the modules a verification campaign depends on: sites and zones (Master Data), owners
/// (Administration) and registered assets (Assets). Nothing is copied: the campaign keeps ids plus a name snapshot.
/// </summary>
public interface IVerificationSourceReader
{
    /// <summary>A site by _id or code; null when it does not exist, is deleted or belongs to another client.</summary>
    Task<VerificationSite?> GetSiteAsync(string reference, string? clientId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<VerificationSite>> GetSitesAsync(string? search, string? clientId, int limit, CancellationToken cancellationToken = default);

    /// <summary>The site's zones with their asset counts, by name.</summary>
    Task<IReadOnlyList<VerificationZoneInfo>> GetZonesAsync(VerificationSite site, string? clientId, CancellationToken cancellationToken = default);

    /// <summary>Registered assets in the site, or only in the given zones when any are given.</summary>
    Task<int> CountAssetsAsync(VerificationSite site, IReadOnlyCollection<VerificationZoneInfo> zones, string? clientId, CancellationToken cancellationToken = default);

    /// <summary>A user by user_id, _id, username or email; null when not found or deleted.</summary>
    Task<VerificationUser?> GetUserAsync(string reference, string? clientId, CancellationToken cancellationToken = default);

    /// <summary>Active users for the Owner list.</summary>
    Task<IReadOnlyList<VerificationUser>> GetOwnersAsync(string? search, string? clientId, int limit, CancellationToken cancellationToken = default);
}

/// <summary>Reads master_sites, master_zones, user_management_users and AssetRegistration from the shared database.</summary>
public sealed class MongoVerificationSourceReader(IMongoDatabase database) : IVerificationSourceReader
{
    public const string Sites = "master_sites";
    public const string Zones = "master_zones";
    public const string Users = "user_management_users";
    public const string Assets = "AssetRegistration";

    private const string AssetSiteField = "location_assignment.location.site_id";
    private const string AssetZoneField = "location_assignment.location.zone_id";

    private static readonly FilterDefinitionBuilder<BsonDocument> Filter = Builders<BsonDocument>.Filter;
    private static readonly Collation IgnoreCase = new("en", strength: CollationStrength.Secondary);

    public Task<VerificationSite?> GetSiteAsync(string reference, string? clientId, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.MasterData, "read the site", async () =>
        {
            if (string.IsNullOrWhiteSpace(reference))
            {
                return null;
            }

            var document = await database.GetCollection<BsonDocument>(Sites)
                .Find(Live(clientId) & ByIdOr(reference.Trim(), "code"), new FindOptions { Collation = IgnoreCase })
                .FirstOrDefaultAsync(cancellationToken);
            return document is null ? null : ToSite(document);
        });

    public Task<IReadOnlyList<VerificationSite>> GetSitesAsync(string? search, string? clientId, int limit, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.MasterData, "list sites", async () =>
        {
            var filter = Live(clientId);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var pattern = new BsonRegularExpression(System.Text.RegularExpressions.Regex.Escape(search.Trim()), "i");
                filter &= Filter.Regex("site_name", pattern) | Filter.Regex("code", pattern);
            }

            var documents = await database.GetCollection<BsonDocument>(Sites)
                .Find(filter).Sort(Builders<BsonDocument>.Sort.Ascending("site_name")).Limit(limit)
                .ToListAsync(cancellationToken);
            return (IReadOnlyList<VerificationSite>)documents.Select(ToSite).ToList();
        });

    public Task<IReadOnlyList<VerificationZoneInfo>> GetZonesAsync(VerificationSite site, string? clientId, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.MasterData, "read the site's zones", async () =>
        {
            var siteKeys = Keys(site.Id, site.Code);
            var zones = await database.GetCollection<BsonDocument>(Zones)
                .Find(Live(clientId) & Filter.In("site.id", siteKeys))
                .ToListAsync(cancellationToken);
            if (zones.Count == 0)
            {
                return (IReadOnlyList<VerificationZoneInfo>)[];
            }

            var counts = await ZoneCountsAsync(site, zones, clientId, cancellationToken);
            return zones
                .Select(zone =>
                {
                    var id = zone["_id"].ToString()!;
                    var code = Text(zone, "code");
                    var count = counts.GetValueOrDefault(id) + (code is null ? 0 : counts.GetValueOrDefault(code));
                    return new VerificationZoneInfo(id, code, Text(zone, "name") ?? code ?? id, Text(Sub(zone, "site"), "id"),
                        Text(zone, "building_name"), Text(zone, "floor_name"), count);
                })
                .OrderBy(zone => zone.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        });

    public Task<int> CountAssetsAsync(
        VerificationSite site, IReadOnlyCollection<VerificationZoneInfo> zones, string? clientId, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.Assets, "count the expected assets", async () =>
        {
            var filter = AssetFilter(site, clientId);
            if (zones.Count > 0)
            {
                filter &= Filter.In(AssetZoneField, zones.SelectMany(zone => Keys(zone.Id, zone.Code)).Distinct());
            }

            return (int)await database.GetCollection<BsonDocument>(Assets).CountDocumentsAsync(filter, cancellationToken: cancellationToken);
        });

    public Task<VerificationUser?> GetUserAsync(string reference, string? clientId, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.Administration, "read the owner", async () =>
        {
            if (string.IsNullOrWhiteSpace(reference))
            {
                return null;
            }

            var value = reference.Trim();
            var filter = Live(clientId) & (ByIdOr(value, "user_id") | Filter.Eq("username", value) | Filter.Eq("email", value));
            var document = await database.GetCollection<BsonDocument>(Users)
                .Find(filter, new FindOptions { Collation = IgnoreCase })
                .FirstOrDefaultAsync(cancellationToken);
            return document is null ? null : ToUser(document);
        });

    public Task<IReadOnlyList<VerificationUser>> GetOwnersAsync(string? search, string? clientId, int limit, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.Administration, "list owners", async () =>
        {
            var filter = Live(clientId) & (Filter.Exists("status", false) | Filter.Eq("status", BsonNull.Value)
                                           | Filter.Regex("status", new BsonRegularExpression("^active$", "i")));
            if (!string.IsNullOrWhiteSpace(search))
            {
                var pattern = new BsonRegularExpression(System.Text.RegularExpressions.Regex.Escape(search.Trim()), "i");
                filter &= Filter.Regex("name", pattern) | Filter.Regex("username", pattern) | Filter.Regex("email", pattern)
                          | Filter.Regex("department", pattern);
            }

            var documents = await database.GetCollection<BsonDocument>(Users)
                .Find(filter).Sort(Builders<BsonDocument>.Sort.Ascending("name")).Limit(limit)
                .ToListAsync(cancellationToken);
            return (IReadOnlyList<VerificationUser>)documents.Select(ToUser).ToList();
        });

    // ---------------------------------------------------------------- helpers

    /// <summary>Asset counts per zone_id value (zone _id or code) within the site.</summary>
    private async Task<Dictionary<string, int>> ZoneCountsAsync(
        VerificationSite site, List<BsonDocument> zones, string? clientId, CancellationToken cancellationToken)
    {
        var zoneKeys = zones.SelectMany(zone => Keys(zone["_id"].ToString()!, Text(zone, "code"))).Distinct().ToList();
        var filter = AssetFilter(site, clientId) & Filter.In(AssetZoneField, zoneKeys);
        var rows = await SourceRead.RunAsync(SourceModules.Assets, "count assets per zone", () =>
            database.GetCollection<BsonDocument>(Assets).Aggregate()
                .Match(filter)
                .Group(new BsonDocument { { "_id", "$" + AssetZoneField }, { "count", new BsonDocument("$sum", 1) } })
                .ToListAsync(cancellationToken));
        return rows
            .Where(row => row["_id"].IsString)
            .ToDictionary(row => row["_id"].AsString, row => row["count"].ToInt32(), StringComparer.Ordinal);
    }

    private static FilterDefinition<BsonDocument> AssetFilter(VerificationSite site, string? clientId) =>
        Live(clientId) & Filter.In(AssetSiteField, Keys(site.Id, site.Code));

    /// <summary>Not deleted, and of the client (or shared, with no client).</summary>
    private static FilterDefinition<BsonDocument> Live(string? clientId)
    {
        var filter = Filter.Ne("is_deleted", true);
        return string.IsNullOrWhiteSpace(clientId)
            ? filter
            : filter & (Filter.Eq("client_id", clientId) | Filter.Eq("client_id", BsonNull.Value) | Filter.Exists("client_id", false));
    }

    private static FilterDefinition<BsonDocument> ByIdOr(string value, string field)
    {
        var byField = Filter.Eq(field, value);
        return ObjectId.TryParse(value, out var objectId) ? Filter.Eq("_id", objectId) | byField : Filter.Eq("_id", value) | byField;
    }

    private static List<string> Keys(string id, string? code) =>
        code is null || code == id ? [id] : [id, code];

    private static VerificationSite ToSite(BsonDocument document)
    {
        var id = document["_id"].ToString()!;
        var code = Text(document, "code");
        return new VerificationSite(id, code, Text(document, "site_name") ?? code ?? id, Text(document, "city"), Text(document, "client_id"));
    }

    private static VerificationUser ToUser(BsonDocument document)
    {
        var id = Text(document, "user_id") ?? document["_id"].ToString()!;
        var userName = Text(document, "username");
        return new VerificationUser(id, Text(document, "name") ?? userName ?? id, userName, Text(document, "email"),
            Text(document, "department"), Text(document, "job_title"), Text(document, "status"));
    }

    private static BsonDocument Sub(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsBsonDocument ? value.AsBsonDocument : new BsonDocument();

    private static string? Text(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsString && !string.IsNullOrWhiteSpace(value.AsString)
            ? value.AsString.Trim()
            : null;
}
