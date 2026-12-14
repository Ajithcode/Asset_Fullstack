using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Integration.Transfers;

/// <summary>A department (Master Data), project (WIP) or supplier / contractor (Master Data) a transfer can go to.</summary>
/// <param name="Status">Projects: Planned, Active, On Hold, Completed, Cancelled; null for the others.</param>
public sealed record TransferParty(string Id, string? Code, string Name, string? SiteId, string? SiteName, string? Status, string? Category);

/// <summary>Where the Assets module has the asset registered (location_assignment.location).</summary>
public sealed record RegisteredLocation(
    string? SiteId, string? SiteName, string? BuildingName, string? FloorName, string? ZoneId, string? ZoneName, string? LocationPath);

/// <summary>Read-only port to the departments, projects, suppliers and registered locations a temporary transfer uses.</summary>
public interface ITransferSourceReader
{
    Task<TransferParty?> GetDepartmentAsync(string reference, string? clientId, CancellationToken cancellationToken = default);

    Task<TransferParty?> GetProjectAsync(string reference, string? clientId, CancellationToken cancellationToken = default);

    Task<TransferParty?> GetSupplierAsync(string reference, string? clientId, CancellationToken cancellationToken = default);

    /// <summary>Destinations for the "To" list: Department, Project or External Party (suppliers).</summary>
    Task<IReadOnlyList<TransferParty>> SearchAsync(string type, string? search, string? clientId, int limit, CancellationToken cancellationToken = default);

    /// <summary>The asset's location in the asset register; null when the asset has none.</summary>
    Task<RegisteredLocation?> GetRegisteredLocationAsync(string assetId, CancellationToken cancellationToken = default);
}

public sealed class MongoTransferSourceReader(IMongoDatabase database) : ITransferSourceReader
{
    public const string Departments = "master_departments";
    public const string Projects = "projects";
    public const string Suppliers = "master_suppliers";
    public const string Assets = "AssetRegistration";

    private static readonly FilterDefinitionBuilder<BsonDocument> Filter = Builders<BsonDocument>.Filter;
    private static readonly Collation IgnoreCase = new("en", strength: CollationStrength.Secondary);

    private sealed record Source(string Collection, string NameField, string CodeField, string Module);

    private static readonly Source DepartmentSource = new(Departments, "department_name", "code", SourceModules.MasterData);
    private static readonly Source ProjectSource = new(Projects, "project_name", "project_code", SourceModules.Wip);
    private static readonly Source SupplierSource = new(Suppliers, "supplier_name", "code", SourceModules.MasterData);

    public Task<TransferParty?> GetDepartmentAsync(string reference, string? clientId, CancellationToken cancellationToken = default) =>
        GetAsync(DepartmentSource, reference, clientId, cancellationToken);

    public Task<TransferParty?> GetProjectAsync(string reference, string? clientId, CancellationToken cancellationToken = default) =>
        GetAsync(ProjectSource, reference, clientId, cancellationToken);

    public Task<TransferParty?> GetSupplierAsync(string reference, string? clientId, CancellationToken cancellationToken = default) =>
        GetAsync(SupplierSource, reference, clientId, cancellationToken);

    public Task<IReadOnlyList<TransferParty>> SearchAsync(string type, string? search, string? clientId, int limit, CancellationToken cancellationToken = default)
    {
        var source = type.Trim().ToLowerInvariant() switch
        {
            "department" => DepartmentSource,
            "project" => ProjectSource,
            "external party" or "external" or "supplier" => SupplierSource,
            _ => null
        };
        if (source is null)
        {
            return Task.FromResult<IReadOnlyList<TransferParty>>([]);
        }

        return SourceRead.RunAsync(source.Module, $"list {type}", async () =>
        {
            var filter = Live(clientId);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var pattern = new BsonRegularExpression(Regex.Escape(search.Trim()), "i");
                filter &= Filter.Regex(source.NameField, pattern) | Filter.Regex(source.CodeField, pattern);
            }

            var documents = await database.GetCollection<BsonDocument>(source.Collection)
                .Find(filter).Sort(Builders<BsonDocument>.Sort.Ascending(source.NameField)).Limit(limit)
                .ToListAsync(cancellationToken);
            return (IReadOnlyList<TransferParty>)documents.Select(document => ToParty(source, document)).ToList();
        });
    }

    public Task<RegisteredLocation?> GetRegisteredLocationAsync(string assetId, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.Assets, "read the asset's registered location", async () =>
        {
            var document = await database.GetCollection<BsonDocument>(Assets)
                .Find(ById(assetId))
                .Project(Builders<BsonDocument>.Projection.Include("location_assignment.location"))
                .FirstOrDefaultAsync(cancellationToken);
            var location = Sub(Sub(document ?? new BsonDocument(), "location_assignment"), "location");
            if (location.ElementCount == 0)
            {
                return null;
            }

            var result = new RegisteredLocation(
                Text(location, "site_id"), Text(location, "site_name"), Text(location, "building_name"), Text(location, "floor_name"),
                Text(location, "zone_id"), Text(location, "zone_name"), Text(location, "location_path"));
            return result.SiteId is null && result.SiteName is null && result.LocationPath is null ? null : result;
        });

    private Task<TransferParty?> GetAsync(Source source, string reference, string? clientId, CancellationToken cancellationToken) =>
        SourceRead.RunAsync(source.Module, $"read {source.Collection}", async () =>
        {
            if (string.IsNullOrWhiteSpace(reference))
            {
                return null;
            }

            var value = reference.Trim();
            var filter = Live(clientId) & (ById(value) | Filter.Eq(source.CodeField, value) | Filter.Eq(source.NameField, value));
            var document = await database.GetCollection<BsonDocument>(source.Collection)
                .Find(filter, new FindOptions { Collation = IgnoreCase })
                .FirstOrDefaultAsync(cancellationToken);
            return document is null ? null : ToParty(source, document);
        });

    private static TransferParty ToParty(Source source, BsonDocument document)
    {
        var id = document["_id"].ToString()!;
        var code = Text(document, source.CodeField);
        var site = Sub(document, "site");
        return new TransferParty(
            id, code, Text(document, source.NameField) ?? code ?? id,
            Text(document, "site_id") ?? Text(site, "id"), Text(document, "site_name") ?? Text(site, "name"),
            source == ProjectSource ? Text(document, "status") : null,
            Text(document, "category"));
    }

    private static FilterDefinition<BsonDocument> Live(string? clientId)
    {
        var filter = Filter.Ne("is_deleted", true);
        return string.IsNullOrWhiteSpace(clientId)
            ? filter
            : filter & (Filter.Eq("client_id", clientId) | Filter.Eq("client_id", BsonNull.Value) | Filter.Exists("client_id", false));
    }

    private static FilterDefinition<BsonDocument> ById(string value) =>
        ObjectId.TryParse(value, out var objectId) ? Filter.Eq("_id", objectId) : Filter.Eq("_id", value);

    private static BsonDocument Sub(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsBsonDocument ? value.AsBsonDocument : new BsonDocument();

    private static string? Text(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsString && !string.IsNullOrWhiteSpace(value.AsString)
            ? value.AsString.Trim()
            : null;
}
