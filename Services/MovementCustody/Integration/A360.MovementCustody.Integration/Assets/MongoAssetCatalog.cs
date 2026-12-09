using A360.Repository.Transactions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Integration.Assets;

/// <summary>
/// Reads the Assets module's collections in the shared database (read only; the Assets module writes them).
/// Joins the current transaction when there is one, so checks made while saving see a consistent snapshot.
/// </summary>
public sealed class MongoAssetCatalog : IAssetCatalog
{
    public const string RegistrationCollection = "AssetRegistration";
    public const string RelationshipCollection = "AssetRelationship";
    public const string ComponentCollection = "AssetComponent";

    private static readonly string[] ChildKinds = ["Sub Asset", "Connected Asset", "Supporting Asset"];
    private static readonly string[] KitKinds = ["Accessory", "Component"];

    private static readonly ProjectionDefinition<BsonDocument> Projection = Builders<BsonDocument>.Projection
        .Include("asset_registration_id")
        .Include("client_id")
        .Include("basic_information.asset_name")
        .Include("basic_information.asset_tag")
        .Include("basic_information.serial_number")
        .Include("basic_information.model")
        .Include("basic_information.images")
        .Include("basic_information.status")
        .Include("classification.category")
        .Include("classification.asset_type")
        .Include("classification.lifecycle_stage")
        .Include("location_assignment.location.site_id");

    private static readonly FilterDefinitionBuilder<BsonDocument> Filter = Builders<BsonDocument>.Filter;

    private readonly IMongoCollection<BsonDocument> _registrations;
    private readonly IMongoCollection<BsonDocument> _relationships;
    private readonly IMongoCollection<BsonDocument> _components;

    public MongoAssetCatalog(IMongoDatabase database)
    {
        _registrations = database.GetCollection<BsonDocument>(RegistrationCollection);
        _relationships = database.GetCollection<BsonDocument>(RelationshipCollection);
        _components = database.GetCollection<BsonDocument>(ComponentCollection);
    }

    public async Task<AssetSnapshot?> GetAsync(string assetReference, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(assetReference))
        {
            return null;
        }

        var found = await GetManyAsync([assetReference.Trim()], cancellationToken);
        return found.Values.FirstOrDefault();
    }

    public Task<IReadOnlyDictionary<string, AssetSnapshot>> GetManyAsync(
        IReadOnlyCollection<string> assetReferences, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.Assets, "read assets", async () =>
        {
            var references = assetReferences.Where(reference => !string.IsNullOrWhiteSpace(reference))
                .Select(reference => reference.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var result = new Dictionary<string, AssetSnapshot>(StringComparer.OrdinalIgnoreCase);
            if (references.Count == 0)
            {
                return (IReadOnlyDictionary<string, AssetSnapshot>)result;
            }

            var objectIds = references.Select(reference => ObjectId.TryParse(reference, out var id) ? id : (ObjectId?)null)
                .OfType<ObjectId>().ToList();
            var filter = Filter.Ne("is_deleted", true) & Filter.Or(
                Filter.In("_id", objectIds),
                Filter.In("asset_registration_id", references),
                Filter.In("basic_information.asset_tag", references));

            var options = new FindOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) };
            var documents = await Find(_registrations, filter, options).Project(Projection).ToListAsync(cancellationToken);
            var assets = documents.Select(ToSnapshot).ToList();

            foreach (var reference in references)
            {
                var asset = assets.FirstOrDefault(item => Matches(item, reference));
                if (asset is not null)
                {
                    result[reference] = asset;
                }
            }

            return result;
        });

    public Task<LinkedAsset?> GetParentAsync(string assetId, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.Assets, "read parent asset", async () =>
        {
            var keys = await KeysAsync(assetId, cancellationToken);
            var relationship = await Find(_relationships,
                    Filter.Ne("is_deleted", true) & Filter.In("sub_assets.asset_registration_id", keys))
                .FirstOrDefaultAsync(cancellationToken);
            if (relationship is null)
            {
                return null;
            }

            var mainReference = Text(relationship, "main_asset_registration_id");
            var main = mainReference is null ? null : await GetAsync(mainReference, cancellationToken);
            return new LinkedAsset(main?.Id ?? mainReference, null,
                main?.Name ?? Text(relationship, "main_asset_name"),
                main?.AssetTag ?? Text(relationship, "main_asset_tag"), "Parent");
        });

    public Task<IReadOnlyList<LinkedAsset>> GetChildrenAsync(string assetId, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.Assets, "read child assets", async () =>
            (IReadOnlyList<LinkedAsset>)(await LinksAsync(assetId, ChildKinds, cancellationToken))
                .Where(link => link.AssetId is not null).ToList());

    public Task<IReadOnlyList<LinkedAsset>> GetKitContentsAsync(string assetId, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.Assets, "read kit contents", async () =>
        {
            var kit = await LinksAsync(assetId, KitKinds, cancellationToken);
            var keys = await KeysAsync(assetId, cancellationToken);
            var components = await Find(_components,
                    Filter.Ne("is_deleted", true) & Filter.In("asset_registration_id", keys))
                .ToListAsync(cancellationToken);

            foreach (var component in components)
            {
                var componentId = component["_id"].ToString();
                if (kit.Any(item => item.ComponentId == componentId))
                {
                    continue;
                }

                kit.Add(new LinkedAsset(null, componentId, Text(component, "component_name"), Text(component, "component_tag"), "Component"));
            }

            return (IReadOnlyList<LinkedAsset>)kit;
        });

    private async Task<List<LinkedAsset>> LinksAsync(string assetId, string[] kinds, CancellationToken cancellationToken)
    {
        var keys = await KeysAsync(assetId, cancellationToken);
        var relationships = await Find(_relationships,
                Filter.Ne("is_deleted", true) & Filter.In("main_asset_registration_id", keys))
            .ToListAsync(cancellationToken);

        var links = new List<LinkedAsset>();
        foreach (var relationship in relationships)
        {
            if (!relationship.TryGetValue("sub_assets", out var subs) || !subs.IsBsonArray)
            {
                continue;
            }

            foreach (var sub in subs.AsBsonArray.Where(item => item.IsBsonDocument).Select(item => item.AsBsonDocument))
            {
                var kind = Text(sub, "relationship_type") ?? (Text(sub, "component_id") is null ? "Sub Asset" : "Component");
                if (!kinds.Contains(kind, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                links.Add(new LinkedAsset(Text(sub, "asset_registration_id"), Text(sub, "component_id"),
                    Text(sub, "name"), Text(sub, "tag"), kind));
            }
        }

        // Relationships may name an asset by registration id or tag: hand back the _id Movement & Custody stores.
        var references = links.Where(link => link.AssetId is not null).Select(link => link.AssetId!).ToList();
        var resolved = await GetManyAsync(references, cancellationToken);
        return links.Select(link => link.AssetId is not null && resolved.TryGetValue(link.AssetId, out var asset)
            ? link with { AssetId = asset.Id, Name = link.Name ?? asset.Name, Tag = link.Tag ?? asset.AssetTag }
            : link).ToList();
    }

    /// <summary>Every id the Assets module may use for the asset: _id, registration id and tag.</summary>
    private async Task<List<string>> KeysAsync(string assetId, CancellationToken cancellationToken)
    {
        var asset = await GetAsync(assetId, cancellationToken);
        var keys = new List<string> { assetId };
        if (asset is not null)
        {
            keys.Add(asset.Id);
            keys.Add(asset.Code);
            if (asset.AssetTag is not null)
            {
                keys.Add(asset.AssetTag);
            }
        }

        return keys.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static IFindFluent<BsonDocument, BsonDocument> Find(
        IMongoCollection<BsonDocument> collection, FilterDefinition<BsonDocument> filter, FindOptions? options = null) =>
        MongoAmbientSession.Current is { } session ? collection.Find(session, filter, options) : collection.Find(filter, options);

    private static bool Matches(AssetSnapshot asset, string reference) =>
        string.Equals(asset.Id, reference, StringComparison.OrdinalIgnoreCase)
        || string.Equals(asset.Code, reference, StringComparison.OrdinalIgnoreCase)
        || string.Equals(asset.AssetTag, reference, StringComparison.OrdinalIgnoreCase);

    private static AssetSnapshot ToSnapshot(BsonDocument document)
    {
        var basic = Sub(document, "basic_information");
        var classification = Sub(document, "classification");
        var id = document["_id"].ToString()!;
        var status = Text(basic, "status");
        var stage = Text(classification, "lifecycle_stage");

        return new AssetSnapshot(
            id,
            Text(document, "asset_registration_id") ?? Text(basic, "asset_tag") ?? id,
            Text(basic, "asset_tag"),
            Text(basic, "asset_name"),
            Text(basic, "serial_number"),
            Text(basic, "model"),
            Text(classification, "category"),
            Text(classification, "asset_type"),
            basic.TryGetValue("images", out var images) && images.IsBsonArray
                ? images.AsBsonArray.Where(image => image.IsString && !string.IsNullOrWhiteSpace(image.AsString))
                    .Select(image => image.AsString.Trim()).FirstOrDefault()
                : null,
            AssetLifecycleMapping.From(status, stage),
            status,
            stage,
            Text(document, "client_id"),
            Text(Sub(Sub(document, "location_assignment"), "location"), "site_id"));
    }

    private static BsonDocument Sub(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsBsonDocument ? value.AsBsonDocument : new BsonDocument();

    private static string? Text(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsString && !string.IsNullOrWhiteSpace(value.AsString)
            ? value.AsString.Trim()
            : null;
}
