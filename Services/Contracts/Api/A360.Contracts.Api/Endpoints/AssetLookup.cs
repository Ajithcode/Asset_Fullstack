using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Contracts.Api.Endpoints;

/// <summary>Resolves asset references (_id, registration id, tag) to registration ids, reading the Asset service's collection.</summary>
public sealed class AssetLookup(IMongoDatabase database)
{
    public async Task<Dictionary<string, string>> ResolveAsync(IEnumerable<string> references, CancellationToken cancellationToken)
    {
        var wanted = references.Where(reference => !string.IsNullOrWhiteSpace(reference)).Select(reference => reference.Trim()).Distinct().ToList();
        if (wanted.Count == 0)
        {
            return new Dictionary<string, string>();
        }

        var filter = Builders<BsonDocument>.Filter;
        var ids = wanted.Where(reference => ObjectId.TryParse(reference, out _)).Select(ObjectId.Parse).ToList();
        var found = await database.GetCollection<BsonDocument>("AssetRegistration")
            .Find(filter.Ne("is_deleted", true) & (filter.In("_id", ids) | filter.In("asset_registration_id", wanted) | filter.In("basic_information.asset_tag", wanted)),
                new FindOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) })
            .Project(Builders<BsonDocument>.Projection.Include("asset_registration_id").Include("basic_information.asset_tag"))
            .ToListAsync(cancellationToken);

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var document in found)
        {
            if (!document.TryGetValue("asset_registration_id", out var code) || !code.IsString)
            {
                continue;
            }

            var tag = document.TryGetValue("basic_information", out var info) && info.IsBsonDocument
                      && info.AsBsonDocument.TryGetValue("asset_tag", out var value) && value.IsString ? value.AsString : null;
            foreach (var key in new[] { document["_id"].ToString(), code.AsString, tag }.OfType<string>())
            {
                result.TryAdd(key, code.AsString);
            }
        }

        return wanted.Where(result.ContainsKey).ToDictionary(reference => reference, reference => result[reference], StringComparer.OrdinalIgnoreCase);
    }
}
