using A360.Repository.Activity;
using A360.Security;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Tests.Infrastructure;

public sealed class FakeCurrentUser(string? clientId = null) : ICurrentUserAccessor
{
    public CurrentUser? GetCurrentUser() => new("u1", "u1", "tester", clientId, null);
}

/// <summary>Keeps the audit events in memory so tests can assert what was logged.</summary>
public sealed class RecordingEventLogger : IEventLogger
{
    public List<(string EntityType, string EntityId, string EntityName, string Action, string? By)> Events { get; } = [];

    public Task LogAsync(string entityType, string entityId, string entityName, string action, CancellationToken cancellationToken = default)
    {
        Events.Add((entityType, entityId, entityName, action, "tester"));
        return Task.CompletedTask;
    }

    public Task LogDetailedAsync(string entityType, string entityId, string entityName, string action, string? details, CancellationToken cancellationToken = default) =>
        LogAsync(entityType, entityId, entityName, action, cancellationToken);

    public Task LogAsync(string entityType, string entityId, string entityName, string action, EventActor performedBy, CancellationToken cancellationToken = default)
    {
        Events.Add((entityType, entityId, entityName, action, performedBy.UserName));
        return Task.CompletedTask;
    }
}

/// <summary>Writes documents the way the source modules store them, so adapters are tested against the real shapes.</summary>
public static class Seed
{
    public static async Task<string> AssetAsync(
        IMongoDatabase database,
        string code,
        string? name = null,
        string status = "Active",
        string? lifecycleStage = "In Use",
        string? tag = null,
        bool deleted = false,
        string? siteId = null,
        string category = "Tools")
    {
        var id = ObjectId.GenerateNewId();
        await database.GetCollection<BsonDocument>("AssetRegistration").InsertOneAsync(new BsonDocument
        {
            { "_id", id },
            { "asset_registration_id", code },
            { "is_deleted", deleted },
            { "client_id", BsonNull.Value },
            { "basic_information", new BsonDocument
                {
                    { "asset_name", name ?? $"Asset {code}" },
                    { "asset_tag", tag ?? $"TAG-{code}" },
                    { "serial_number", $"SN-{code}" },
                    { "model", "M1" },
                    { "status", status },
                    { "images", new BsonArray { "https://media/x.png" } }
                }
            },
            { "location_assignment", new BsonDocument
                {
                    { "location", new BsonDocument { { "site_id", siteId is null ? BsonNull.Value : siteId } } }
                }
            },
            { "classification", new BsonDocument
                {
                    { "category", category },
                    { "asset_type", "Drill" },
                    { "lifecycle_stage", lifecycleStage is null ? BsonNull.Value : lifecycleStage }
                }
            }
        });
        return id.ToString();
    }

    public static Task SetAssetStatusAsync(IMongoDatabase database, string id, string status) =>
        database.GetCollection<BsonDocument>("AssetRegistration").UpdateOneAsync(
            Builders<BsonDocument>.Filter.Eq("_id", ObjectId.Parse(id)),
            Builders<BsonDocument>.Update.Set("basic_information.status", status));
}

/// <summary>Writes Administration / Master Data documents the way those modules store them.</summary>
public static class SeedAdministration
{
    public static Task PolicyAsync(
        IMongoDatabase database,
        string policyType,
        string scopeLevel,
        string? scopeId,
        A360.Domain.Policies.MovementCustodyPolicyRules rules,
        string name = "Policy",
        string status = "Active",
        DateTime? effectiveFrom = null,
        DateTime? effectiveTo = null,
        string? clientId = null) =>
        database.GetCollection<BsonDocument>(A360.Domain.Policies.MovementCustodyPolicyTypes.CollectionName).InsertOneAsync(new BsonDocument
        {
            { "policy_id", $"POL-{Guid.NewGuid():N}"[..12] },
            { "policy_name", name },
            { "policy_type", policyType },
            { "scope_level", scopeLevel },
            { "scope_id", scopeId is null ? BsonNull.Value : scopeId },
            { "scope_name", scopeId is null ? BsonNull.Value : scopeId },
            { "rules", rules.ToBsonDocument() },
            { "effective_from", effectiveFrom is null ? BsonNull.Value : effectiveFrom.Value },
            { "effective_to", effectiveTo is null ? BsonNull.Value : effectiveTo.Value },
            { "status", status },
            { "is_deleted", false },
            { "client_id", clientId is null ? BsonNull.Value : clientId }
        });

    public static Task LookupAsync(IMongoDatabase database, string collection, string code, string name, int order = 0,
        string status = "Active", string? clientId = null, params string[] appliesTo) =>
        database.GetCollection<BsonDocument>(collection).InsertOneAsync(new BsonDocument
        {
            { "code", code },
            { "name", name },
            { "sort_order", order },
            { "applies_to", new BsonArray(appliesTo) },
            { "status", status },
            { "is_deleted", false },
            { "client_id", clientId is null ? BsonNull.Value : clientId }
        });
}
