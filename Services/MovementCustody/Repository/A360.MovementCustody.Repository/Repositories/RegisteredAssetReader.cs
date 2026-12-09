using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Repository.Repositories;

/// <summary>The fields of a registered asset the Movement &amp; Custody boards show.</summary>
public sealed record RegisteredAsset(
    string Id,
    string? RegistrationId,
    string? AssetTag,
    string? AssetName,
    string? Category,
    string? AssetType,
    string? Model,
    string? Owner,
    string? OwnershipType,
    string? Location,
    string? ClientId,
    string? SerialNumber = null,
    string? ImageUrl = null,
    string? Condition = null,
    DateTime? WarrantyExpiry = null,
    string? LifecycleStatus = null,
    string? SiteId = null)
{
    /// <summary>The code shown as Asset ID: the registration id (AR000001), else the tag.</summary>
    public string Code => RegistrationId ?? AssetTag ?? Id;
}

public interface IRegisteredAssetReader
{
    /// <summary>All registered, not deleted assets; when clientId is given, that client's plus those without a client.</summary>
    Task<IReadOnlyList<RegisteredAsset>> GetAllAsync(string? clientId, CancellationToken cancellationToken = default);

    /// <summary>One asset by its _id or its registration id (AR000001); null when not found or deleted.</summary>
    Task<RegisteredAsset?> FindAsync(string assetId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The assets named by the references (registration id, _id or asset tag), keyed by each reference given;
    /// references that match no asset are left out.
    /// </summary>
    Task<IReadOnlyDictionary<string, RegisteredAsset>> ResolveAsync(IReadOnlyCollection<string> references, CancellationToken cancellationToken = default);

    /// <summary>One asset by its asset tag (e.g. CNC-00123), ignoring case; null when not found or deleted.</summary>
    Task<RegisteredAsset?> FindByTagAsync(string assetTag, CancellationToken cancellationToken = default);
}

/// <summary>
/// Reads the Asset service's AssetRegistration collection (same database). Read only: registrations are
/// maintained by the Asset service.
/// </summary>
public sealed class RegisteredAssetReader : IRegisteredAssetReader
{
    public const string CollectionName = "AssetRegistration";

    private static readonly ProjectionDefinition<BsonDocument> Projection = Builders<BsonDocument>.Projection
        .Include("asset_registration_id")
        .Include("client_id")
        .Include("basic_information.asset_name")
        .Include("basic_information.asset_tag")
        .Include("basic_information.model")
        .Include("basic_information.serial_number")
        .Include("basic_information.images")
        .Include("basic_information.condition")
        .Include("basic_information.status")
        .Include("purchase_warranty.warranty.warranty_end_date")
        .Include("classification.category")
        .Include("classification.asset_type")
        .Include("classification.department")
        .Include("location_assignment.location")
        .Include("classification.lifecycle_stage")
        .Include("location_assignment.assignment.custodian_department")
        .Include("location_assignment.assignment.ownership_type");

    private readonly IMongoCollection<BsonDocument> _collection;

    public RegisteredAssetReader(IMongoDatabase database)
    {
        _collection = database.GetCollection<BsonDocument>(CollectionName);
    }

    public async Task<IReadOnlyList<RegisteredAsset>> GetAllAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var builder = Builders<BsonDocument>.Filter;
        var filter = builder.Ne("is_deleted", true);

        if (!string.IsNullOrWhiteSpace(clientId))
        {
            filter &= builder.Or(builder.Eq("client_id", clientId), builder.Eq("client_id", BsonNull.Value));
        }

        var documents = await _collection
            .Find(filter)
            .Project(Projection)
            .ToListAsync(cancellationToken);

        return documents.Select(ToAsset).ToList();
    }

    public async Task<RegisteredAsset?> FindAsync(string assetId, CancellationToken cancellationToken = default)
    {
        var builder = Builders<BsonDocument>.Filter;
        var byId = ObjectId.TryParse(assetId, out var objectId)
            ? builder.Or(builder.Eq("_id", objectId), builder.Eq("asset_registration_id", assetId))
            : builder.Eq("asset_registration_id", assetId);

        var document = await _collection
            .Find(builder.Ne("is_deleted", true) & byId)
            .Project(Projection)
            .FirstOrDefaultAsync(cancellationToken);

        return document is null ? null : ToAsset(document);
    }

    public async Task<IReadOnlyDictionary<string, RegisteredAsset>> ResolveAsync(
        IReadOnlyCollection<string> references, CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, RegisteredAsset>(StringComparer.OrdinalIgnoreCase);
        if (references.Count == 0)
        {
            return result;
        }

        var builder = Builders<BsonDocument>.Filter;
        var objectIds = references.Select(reference => ObjectId.TryParse(reference, out var id) ? id : (ObjectId?)null).OfType<ObjectId>().ToList();
        var filter = builder.Ne("is_deleted", true) & builder.Or(
            builder.In("asset_registration_id", references),
            builder.In("basic_information.asset_tag", references),
            builder.In("_id", objectIds));

        var documents = await _collection
            .Find(filter, new FindOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) })
            .Project(Projection)
            .ToListAsync(cancellationToken);

        var assets = documents.Select(ToAsset).ToList();
        foreach (var reference in references)
        {
            var asset = assets.FirstOrDefault(item =>
                string.Equals(item.Id, reference, StringComparison.OrdinalIgnoreCase)
                || string.Equals(item.RegistrationId, reference, StringComparison.OrdinalIgnoreCase)
                || string.Equals(item.AssetTag, reference, StringComparison.OrdinalIgnoreCase));
            if (asset is not null)
            {
                result[reference] = asset;
            }
        }

        return result;
    }

    public async Task<RegisteredAsset?> FindByTagAsync(string assetTag, CancellationToken cancellationToken = default)
    {
        var builder = Builders<BsonDocument>.Filter;
        var document = await _collection
            .Find(builder.Ne("is_deleted", true) & builder.Eq("basic_information.asset_tag", assetTag.Trim()),
                new FindOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) })
            .Project(Projection)
            .FirstOrDefaultAsync(cancellationToken);

        return document is null ? null : ToAsset(document);
    }

    private static RegisteredAsset ToAsset(BsonDocument document)
    {
        var basic = document.Sub("basic_information");
        var classification = document.Sub("classification");
        var locationAssignment = document.Sub("location_assignment");
        var location = locationAssignment.Sub("location");
        var assignment = locationAssignment.Sub("assignment");

        return new RegisteredAsset(
            document["_id"].ToString()!,
            document.Text("asset_registration_id"),
            basic.Text("asset_tag"),
            basic.Text("asset_name"),
            classification.Text("category"),
            classification.Text("asset_type"),
            basic.Text("model"),
            assignment.Text("custodian_department") ?? classification.Text("department"),
            assignment.Text("ownership_type"),
            LocationText(location),
            document.Text("client_id"),
            basic.Text("serial_number"),
            FirstImage(basic),
            basic.Text("condition"),
            document.Sub("purchase_warranty").Sub("warranty").Date("warranty_end_date"),
            basic.Text("status"),
            location.Text("site_id"));
    }

    private static string? FirstImage(BsonDocument basic) =>
        basic.TryGetValue("images", out var images) && images.IsBsonArray
            ? images.AsBsonArray.Where(image => image.IsString && !string.IsNullOrWhiteSpace(image.AsString))
                .Select(image => image.AsString.Trim())
                .FirstOrDefault()
            : null;

    /// <summary>"Plant A › Line-02": site down to room; the stored path when no level is named.</summary>
    private static string? LocationText(BsonDocument location)
    {
        var levels = new[] { "site_name", "building_name", "floor_name", "zone_name", "room_name" }
            .Select(location.Text)
            .Where(name => name is not null)
            .ToList();

        return levels.Count > 0 ? string.Join(" › ", levels) : location.Text("location_path");
    }
}

internal static class BsonReading
{
    public static BsonDocument Sub(this BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsBsonDocument ? value.AsBsonDocument : new BsonDocument();

    public static DateTime? Date(this BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsValidDateTime ? value.ToUniversalTime() : null;

    public static string? Text(this BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsString && !string.IsNullOrWhiteSpace(value.AsString)
            ? value.AsString.Trim()
            : null;
}
