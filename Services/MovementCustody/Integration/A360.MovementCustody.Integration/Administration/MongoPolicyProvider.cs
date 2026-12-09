using System.Collections.Concurrent;
using A360.Domain.Policies;
using A360.Repository.Transactions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;

namespace A360.MovementCustody.Integration.Administration;

/// <summary>
/// Reads movement_custody_policies (owned by Administration) from the shared database. Policies change rarely, so each
/// client's set of a type is kept for <see cref="CacheFor"/>; a change in Administration shows within that time.
/// </summary>
public sealed class MongoPolicyProvider(IMongoDatabase database, TimeProvider? clock = null) : IPolicyProvider
{
    public static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(30);

    private static readonly ConcurrentDictionary<string, (DateTime Until, PolicySet Set)> Cache = new();

    private readonly IMongoCollection<BsonDocument> _policies = database.GetCollection<BsonDocument>(MovementCustodyPolicyTypes.CollectionName);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>Drops cached sets (tests, or after a known change).</summary>
    public static void ClearCache() => Cache.Clear();

    public async Task<PolicySet> LoadAsync(string policyType, string? clientId, CancellationToken cancellationToken = default)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var key = $"{database.DatabaseNamespace.DatabaseName}|{policyType}|{clientId}";
        if (Cache.TryGetValue(key, out var cached) && cached.Until > now)
        {
            return cached.Set;
        }

        var set = await SourceRead.RunAsync(SourceModules.Administration, "read policies", async () =>
        {
            var filter = Builders<BsonDocument>.Filter;
            var query = filter.Ne("is_deleted", true)
                & filter.Eq("policy_type", policyType)
                & filter.Regex("status", new BsonRegularExpression("^active$", "i"))
                & filter.Or(filter.Eq("effective_from", BsonNull.Value), filter.Exists("effective_from", false), filter.Lte("effective_from", now))
                & filter.Or(filter.Eq("effective_to", BsonNull.Value), filter.Exists("effective_to", false), filter.Gt("effective_to", now))
                & (string.IsNullOrWhiteSpace(clientId)
                    ? filter.Empty
                    : filter.Or(filter.Eq("client_id", clientId), filter.Eq("client_id", BsonNull.Value), filter.Exists("client_id", false)));

            var documents = MongoAmbientSession.Current is { } session
                ? await _policies.Find(session, query).ToListAsync(cancellationToken)
                : await _policies.Find(query).ToListAsync(cancellationToken);

            return new PolicySet(policyType, documents.Select(ToCandidate).ToList());
        });

        Cache[key] = (now.Add(CacheFor), set);
        return set;
    }

    private static PolicyCandidate ToCandidate(BsonDocument document) => new(
        Text(document, "policy_id") ?? document["_id"].ToString()!,
        Text(document, "policy_name") ?? "Policy",
        Text(document, "scope_level") ?? PolicyScopeLevels.Company,
        Text(document, "scope_id"),
        Text(document, "scope_name"),
        document.TryGetValue("effective_from", out var from) && from.IsValidDateTime ? from.ToUniversalTime() : null,
        document.TryGetValue("rules", out var rules) && rules.IsBsonDocument
            ? BsonSerializer.Deserialize<MovementCustodyPolicyRules>(rules.AsBsonDocument)
            : new MovementCustodyPolicyRules());

    private static string? Text(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsString && !string.IsNullOrWhiteSpace(value.AsString) ? value.AsString.Trim() : null;
}
