using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.RbacSecurityEngine.RolesPermissions;

public sealed class RbacRoleRepository(IMongoDatabase database)
    : MongoRepository<RbacRole>(database.GetCollection<RbacRole>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_rbac_roles";

    private static FilterDefinitionBuilder<RbacRole> F => Builders<RbacRole>.Filter;

    /// <summary>The client's roles and the shared (seeded) ones.</summary>
    public static FilterDefinition<RbacRole> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & (F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null));
    }

    public async Task<IReadOnlyList<RbacRole>> SearchAsync(string? clientId, string? status, string? moduleKey, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(moduleKey)) query &= F.ElemMatch(x => x.Permissions, p => p.ModuleKey == moduleKey.Trim()) | F.Eq(x => x.FullAccess, true);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Code, pattern) | F.Regex(x => x.Name, pattern) | F.Regex(x => x.Description, pattern);
        }

        return await Find(query).SortByDescending(x => x.IsSystem).ThenBy(x => x.Name).ToListAsync(cancellationToken);
    }

    public async Task<RbacRole?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>Roles by code (the client's own before a shared one with the same code), keyed by upper-case code.</summary>
    public async Task<Dictionary<string, RbacRole>> GetByCodesAsync(IEnumerable<string> codes, string? clientId, CancellationToken cancellationToken = default)
    {
        var wanted = codes.Select(c => c.Trim()).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (wanted.Count == 0) return new Dictionary<string, RbacRole>();
        var roles = await Find(Visible(clientId) & F.In(x => x.Code, wanted), new FindOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) })
            .ToListAsync(cancellationToken);
        return roles.GroupBy(r => r.Code.ToUpperInvariant()).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.ClientId is not null).First());
    }

    public async Task<bool> CodeTakenAsync(string code, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        // A client's code may not shadow a shared (system) role either.
        var query = F.Eq(x => x.IsDeleted, false) & (F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null)) & F.Regex(x => x.Code, MongoText.Exactly(code));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    /// <summary>Whether another role the client sees already has this name (ignoring case).</summary>
    public async Task<bool> NameTakenAsync(string name, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & (F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null)) & F.Regex(x => x.Name, MongoText.Exactly(name));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    /// <summary>Roles that list <paramref name="code"/> as a conflict.</summary>
    public async Task<IReadOnlyList<RbacRole>> ConflictingWithAsync(string code, string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId) & F.Regex(x => x.ConflictingRoleCodes, MongoText.Exactly(code))).ToListAsync(cancellationToken);

    /// <summary>Roles granting anything on a module (to stop deleting a module still in use).</summary>
    public Task<long> CountUsingModuleAsync(string moduleKey, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(F.Eq(x => x.IsDeleted, false) & F.ElemMatch(x => x.Permissions, p => p.ModuleKey == moduleKey), cancellationToken: cancellationToken);

    public async Task<RbacRole?> GetSharedByCodeAsync(string code, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.ClientId, null) & F.Eq(x => x.Code, code)).FirstOrDefaultAsync(cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<RbacRole>(
            Builders<RbacRole>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
            new CreateIndexOptions<RbacRole>
            {
                Name = "ux_platform_rbac_role_code", Unique = true, Collation = new Collation("en", strength: CollationStrength.Secondary),
                PartialFilterExpression = new BsonDocument("is_deleted", false)
            }), cancellationToken: cancellationToken);
}
