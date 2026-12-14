using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.RbacSecurityEngine.Users;

public sealed record RbacUserQuery(string? ClientId, string? Status = null, string? RoleCode = null, string? Department = null, string? SiteId = null, string? Search = null, int Limit = 500);

public sealed class RbacUserRepository(IMongoDatabase database)
    : MongoRepository<RbacUser>(database.GetCollection<RbacUser>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_rbac_users";

    private static readonly Collation IgnoreCase = new("en", strength: CollationStrength.Secondary);

    private static FilterDefinitionBuilder<RbacUser> F => Builders<RbacUser>.Filter;

    public static FilterDefinition<RbacUser> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<RbacUser>> SearchAsync(RbacUserQuery query, CancellationToken cancellationToken = default)
    {
        var filter = Visible(query.ClientId);
        if (!string.IsNullOrWhiteSpace(query.Status)) filter &= F.Regex(x => x.Status, MongoText.Exactly(query.Status));
        if (!string.IsNullOrWhiteSpace(query.RoleCode)) filter &= F.Regex(x => x.RoleCodes, MongoText.Exactly(query.RoleCode));
        if (!string.IsNullOrWhiteSpace(query.Department)) filter &= F.Regex(x => x.Department, MongoText.Exactly(query.Department));
        if (!string.IsNullOrWhiteSpace(query.SiteId)) filter &= F.AnyEq(x => x.SiteIds, query.SiteId.Trim()) | F.Eq(x => x.AllSites, true);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = MongoText.Containing(query.Search);
            filter &= F.Regex(x => x.Number, pattern) | F.Regex(x => x.UserName, pattern) | F.Regex(x => x.FullName, pattern) | F.Regex(x => x.Email, pattern);
        }

        return await Find(filter).SortBy(x => x.FullName).Limit(Math.Clamp(query.Limit, 1, 2000)).ToListAsync(cancellationToken);
    }

    public async Task<RbacUser?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>The user known by this id, user name or email (ignoring case).</summary>
    public async Task<RbacUser?> FindAsync(string key, string? clientId, CancellationToken cancellationToken = default)
    {
        var value = key.Trim();
        var match = F.Eq(x => x.UserName, value) | F.Eq(x => x.Email, value) | F.Eq(x => x.Number, value);
        if (MongoObjectId.IsValid(value)) match |= F.Eq(x => x.Id, value);
        return await Find(Visible(clientId) & match, new FindOptions { Collation = IgnoreCase }).FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> TakenAsync(string field, string value, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Eq(field, value.Trim());
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query, new FindOptions { Collation = IgnoreCase }).AnyAsync(cancellationToken);
    }

    public Task<long> CountWithRoleAsync(string roleCode, string? clientId, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(Visible(clientId) & F.Regex(x => x.RoleCodes, MongoText.Exactly(roleCode)), cancellationToken: cancellationToken);

    public async Task<IReadOnlyList<RbacUser>> WithRoleAsync(string roleCode, string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId) & F.Regex(x => x.RoleCodes, MongoText.Exactly(roleCode))).SortBy(x => x.FullName).Limit(2000).ToListAsync(cancellationToken);

    public async Task<Dictionary<string, long>> CountByStatusAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var rows = await Collection.Aggregate().Match(Visible(clientId)).Group(x => x.Status, g => new { Status = g.Key, Count = g.LongCount() }).ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.Status ?? "", r => r.Count);
    }

    public Task NoteAccessAsync(string id, DateTime at, CancellationToken cancellationToken = default) =>
        Collection.UpdateOneAsync(F.Eq(x => x.Id, id), Builders<RbacUser>.Update.Max(x => x.LastAccessAt, at), cancellationToken: cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        CreateIndexModel<RbacUser> Unique(string name, IndexKeysDefinition<RbacUser> keys) => new(keys, new CreateIndexOptions<RbacUser>
        {
            Name = name, Unique = true, Collation = IgnoreCase, PartialFilterExpression = new BsonDocument("is_deleted", false)
        });

        return Collection.Indexes.CreateManyAsync(
        [
            Unique("ux_platform_rbac_user_name", Builders<RbacUser>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.UserName)),
            Unique("ux_platform_rbac_user_email", Builders<RbacUser>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Email)),
            new CreateIndexModel<RbacUser>(Builders<RbacUser>.IndexKeys.Ascending(x => x.RoleCodes), new CreateIndexOptions { Name = "ix_platform_rbac_user_roles" })
        ], cancellationToken);
    }
}
