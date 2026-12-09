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
        bool deleted = false)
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
            { "classification", new BsonDocument
                {
                    { "category", "Tools" },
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
