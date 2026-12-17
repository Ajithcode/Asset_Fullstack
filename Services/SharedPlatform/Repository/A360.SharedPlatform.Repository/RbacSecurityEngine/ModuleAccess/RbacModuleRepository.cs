using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.RbacSecurityEngine.ModuleAccess;

public sealed class RbacModuleRepository(IMongoDatabase database)
    : MongoRepository<RbacModule>(database.GetCollection<RbacModule>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_rbac_modules";
    public const string SettingsCollectionName = "platform_rbac_module_settings";

    private IMongoCollection<RbacModuleSetting> Settings { get; } = database.GetCollection<RbacModuleSetting>(SettingsCollectionName);

    private static FilterDefinitionBuilder<RbacModule> F => Builders<RbacModule>.Filter;

    /// <summary>The client's modules and the shared (standard) ones.</summary>
    public static FilterDefinition<RbacModule> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & (F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null));
    }

    public async Task<IReadOnlyList<RbacModule>> SearchAsync(string? clientId, string? category, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(category)) query &= F.Regex(x => x.Category, MongoText.Exactly(category));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Key, pattern) | F.Regex(x => x.Name, pattern);
        }

        return await Find(query).SortBy(x => x.SortOrder).ThenBy(x => x.Name).ToListAsync(cancellationToken);
    }

    public async Task<RbacModule?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>The module with this key (the client's own before a shared one).</summary>
    public async Task<RbacModule?> GetByKeyAsync(string key, string? clientId, CancellationToken cancellationToken = default) =>
        (await Find(Visible(clientId) & F.Eq(x => x.Key, key.Trim().ToLowerInvariant())).ToListAsync(cancellationToken))
        .OrderByDescending(m => m.ClientId is not null).FirstOrDefault();

    public async Task<bool> KeyTakenAsync(string key, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & (F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null)) & F.Eq(x => x.Key, key);
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    /// <summary>Sub-modules of a module (to stop deleting a parent that still has some).</summary>
    public Task<long> CountChildrenAsync(string parentKey, string? clientId, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(Visible(clientId) & F.Eq(x => x.ParentKey, parentKey), cancellationToken: cancellationToken);

    /// <summary>A client's on / off choices for shared modules, by module key.</summary>
    public async Task<Dictionary<string, bool>> SettingsAsync(string? clientId, CancellationToken cancellationToken = default) =>
        (await Settings.Find(Builders<RbacModuleSetting>.Filter.Eq(x => x.ClientId, clientId)).ToListAsync(cancellationToken))
        .ToDictionary(s => s.ModuleKey, s => s.Enabled);

    public Task SetEnabledForClientAsync(string? clientId, string moduleKey, bool enabled, string by, DateTime at, CancellationToken cancellationToken = default) =>
        Settings.UpdateOneAsync(
            Builders<RbacModuleSetting>.Filter.Eq(x => x.ClientId, clientId) & Builders<RbacModuleSetting>.Filter.Eq(x => x.ModuleKey, moduleKey),
            Builders<RbacModuleSetting>.Update.Set(x => x.Enabled, enabled).Set(x => x.UpdatedAt, at).Set(x => x.UpdatedBy, by)
                .SetOnInsert(x => x.Id, MongoObjectId.Create()),
            new UpdateOptions { IsUpsert = true }, cancellationToken);

    /// <summary>Adds a standard module, or brings its name and actions up to date (keeping its status and sort order as an administrator set them).</summary>
    public Task UpsertSharedAsync(RbacModule module, CancellationToken cancellationToken = default) =>
        Collection.UpdateOneAsync(F.Eq(x => x.ClientId, null) & F.Eq(x => x.Key, module.Key) & F.Eq(x => x.IsDeleted, false),
            Builders<RbacModule>.Update
                .Set(x => x.Name, module.Name).Set(x => x.Description, module.Description).Set(x => x.Category, module.Category)
                .AddToSetEach(x => x.Actions, module.Actions).Set(x => x.IsSystem, true).Set(x => x.ParentKey, module.ParentKey)
                .AddToSetEach(x => x.Fields, module.Fields)
                .SetOnInsert(x => x.Id, MongoObjectId.Create()).SetOnInsert(x => x.Status, RbacModuleStatus.Enabled)
                .SetOnInsert(x => x.SortOrder, module.SortOrder).SetOnInsert(x => x.CreatedAt, module.CreatedAt).SetOnInsert(x => x.CreatedBy, module.CreatedBy),
            new UpdateOptions { IsUpsert = true }, cancellationToken);

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        await Collection.Indexes.CreateOneAsync(new CreateIndexModel<RbacModule>(
            Builders<RbacModule>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Key),
            new CreateIndexOptions<RbacModule> { Name = "ux_platform_rbac_module_key", Unique = true, PartialFilterExpression = new BsonDocument("is_deleted", false) }),
            cancellationToken: cancellationToken);
        await Settings.Indexes.CreateOneAsync(new CreateIndexModel<RbacModuleSetting>(
            Builders<RbacModuleSetting>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ModuleKey),
            new CreateIndexOptions { Name = "ux_platform_rbac_module_setting", Unique = true }), cancellationToken: cancellationToken);
    }
}
