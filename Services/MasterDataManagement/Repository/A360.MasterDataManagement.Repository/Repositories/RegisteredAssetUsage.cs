using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MasterDataManagement.Repository.Repositories;

/// <summary>
/// Read-only counts over the Asset service's registered assets (same database), which name their masters as text
/// (e.g. basic_information.condition = "Good"). Used for the "Assets" / "In Use" figures on the master pages.
/// </summary>
public static class RegisteredAssetUsage
{
    public const string Collection = "AssetRegistration";

    public const string SubTypeField = "classification.asset_sub_type";
    public const string ManufacturerField = "basic_information.manufacturer";
    public const string ConditionField = "basic_information.condition";
    public const string CriticalityField = "basic_information.criticality";
    public const string ClassificationCriticalityField = "classification.criticality";

    /// <summary>
    /// Registered (not deleted) assets per name, case ignored. With several fields the first one set on an asset is
    /// used, so an asset is counted once.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, long>> CountByAsync(
        IMongoDatabase database,
        CancellationToken cancellationToken,
        params string[] fieldPaths)
    {
        BsonValue key = "$" + fieldPaths[^1];
        for (var i = fieldPaths.Length - 2; i >= 0; i--)
        {
            key = new BsonDocument("$ifNull", new BsonArray { "$" + fieldPaths[i], key });
        }

        var groups = await database.GetCollection<BsonDocument>(Collection)
            .Aggregate()
            .Match(Builders<BsonDocument>.Filter.Ne("is_deleted", true))
            .Group(new BsonDocument
            {
                ["_id"] = key,
                ["count"] = new BsonDocument("$sum", 1)
            })
            .ToListAsync(cancellationToken);

        var counts = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            if (!group["_id"].IsString || string.IsNullOrWhiteSpace(group["_id"].AsString))
            {
                continue;
            }

            var name = group["_id"].AsString.Trim();
            counts[name] = counts.GetValueOrDefault(name) + group["count"].ToInt64();
        }

        return counts;
    }
}
