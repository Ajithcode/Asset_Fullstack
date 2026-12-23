using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.RbacSecurityEngine.Security;

/// <summary>One settings document per client (keyed by client id, "" for none); defaults until saved.</summary>
public sealed class RbacSecuritySettingsRepository(IMongoDatabase database)
{
    public const string CollectionName = "platform_rbac_security_settings";

    private IMongoCollection<RbacSecuritySettings> Collection { get; } = database.GetCollection<RbacSecuritySettings>(CollectionName);

    public static string KeyOf(string? clientId) => clientId ?? "";

    public async Task<RbacSecuritySettings> GetAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Collection.Find(Builders<RbacSecuritySettings>.Filter.Eq(x => x.Key, KeyOf(clientId))).FirstOrDefaultAsync(cancellationToken)
        ?? new RbacSecuritySettings { Key = KeyOf(clientId), ClientId = clientId };

    public Task SaveAsync(RbacSecuritySettings settings, CancellationToken cancellationToken = default)
    {
        settings.Key = KeyOf(settings.ClientId);
        return Collection.ReplaceOneAsync(Builders<RbacSecuritySettings>.Filter.Eq(x => x.Key, settings.Key), settings, new ReplaceOptions { IsUpsert = true }, cancellationToken);
    }

    /// <summary>Clients whose audit retention or archive is switched on.</summary>
    public async Task<IReadOnlyList<RbacSecuritySettings>> WithRetentionAsync(CancellationToken cancellationToken = default) =>
        await Collection.Find(Builders<RbacSecuritySettings>.Filter.Eq(x => x.AuditRetention.Enabled, true)
            | Builders<RbacSecuritySettings>.Filter.Eq(x => x.AuditRetention.ArchiveEnabled, true)).ToListAsync(cancellationToken);
}
