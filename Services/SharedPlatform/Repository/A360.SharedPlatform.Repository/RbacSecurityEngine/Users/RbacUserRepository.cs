using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.RbacSecurityEngine.Users;

public sealed record RbacUserQuery(
    string? ClientId, string? Status = null, string? RoleCode = null, string? Department = null, string? SiteId = null, string? Search = null, int Limit = 500,
    int Skip = 0, string? Sort = null, bool Descending = false, IReadOnlyCollection<string>? Ids = null, bool? MfaRequired = null, string? Invitation = null);

/// <summary>The Users tiles.</summary>
public sealed record RbacUserStats(long Total, long Active, long Inactive, long Locked, long PendingInvitations, long MfaRequired, long NewLast30Days = 0);

public sealed class RbacUserRepository(IMongoDatabase database)
    : MongoRepository<RbacUser>(database.GetCollection<RbacUser>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_rbac_users";

    private static readonly Collation IgnoreCase = new("en", strength: CollationStrength.Secondary);

    private static FilterDefinitionBuilder<RbacUser> F => Builders<RbacUser>.Filter;

    /// <summary>Columns the list can be sorted by.</summary>
    public static readonly string[] SortFields = ["full_name", "user_name", "email", "department", "status", "number", "last_login_at", "created_at"];

    public static FilterDefinition<RbacUser> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<RbacUser>> SearchAsync(RbacUserQuery query, CancellationToken cancellationToken = default)
    {
        var field = SortFields.FirstOrDefault(f => f.Equals(query.Sort?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "full_name";
        var sort = Builders<RbacUser>.Sort;
        return await Find(Filter(query), new FindOptions { Collation = IgnoreCase })
            .Sort(sort.Combine(query.Descending ? sort.Descending(field) : sort.Ascending(field), sort.Ascending(x => x.Id)))
            .Skip(Math.Max(0, query.Skip)).Limit(Math.Clamp(query.Limit, 1, 5000)).ToListAsync(cancellationToken);
    }

    public async Task<(IReadOnlyList<RbacUser> Items, long Total)> PageAsync(RbacUserQuery query, CancellationToken cancellationToken = default) =>
        (await SearchAsync(query, cancellationToken), await Collection.CountDocumentsAsync(Filter(query), cancellationToken: cancellationToken));

    private static FilterDefinition<RbacUser> Filter(RbacUserQuery query)
    {
        var filter = Visible(query.ClientId);
        if (query.Ids is { Count: > 0 } ids) filter &= F.In(x => x.Id, ids.Where(MongoObjectId.IsValid));
        if (query.MfaRequired is { } mfa) filter &= F.Eq(x => x.MfaRequired, mfa);
        if (!string.IsNullOrWhiteSpace(query.Invitation)) filter &= F.Eq(x => x.Invitation!.Status, query.Invitation.Trim());
        if (!string.IsNullOrWhiteSpace(query.Status)) filter &= F.Regex(x => x.Status, MongoText.Exactly(query.Status));
        if (!string.IsNullOrWhiteSpace(query.RoleCode)) filter &= F.Regex(x => x.RoleCodes, MongoText.Exactly(query.RoleCode));
        if (!string.IsNullOrWhiteSpace(query.Department)) filter &= F.Regex(x => x.Department, MongoText.Exactly(query.Department));
        if (!string.IsNullOrWhiteSpace(query.SiteId)) filter &= F.AnyEq(x => x.SiteIds, query.SiteId.Trim()) | F.Eq(x => x.AllSites, true);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = MongoText.Containing(query.Search);
            // "Search by name, email, username or department…"
            filter &= F.Regex(x => x.Number, pattern) | F.Regex(x => x.UserName, pattern) | F.Regex(x => x.FullName, pattern) | F.Regex(x => x.Email, pattern)
                | F.Regex(x => x.Department, pattern);
        }

        return filter;
    }

    /// <summary>The departments users are in (for the Department list and filter).</summary>
    public async Task<IReadOnlyList<string>> DepartmentsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var values = await (await Collection.DistinctAsync<string?>("department", Visible(clientId), cancellationToken: cancellationToken)).ToListAsync(cancellationToken);
        return values.OfType<string>().Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<RbacUserStats> StatsAsync(string? clientId, CancellationToken cancellationToken = default, DateTime? now = null)
    {
        Task<long> Count(FilterDefinition<RbacUser> extra) => Collection.CountDocumentsAsync(Visible(clientId) & extra, cancellationToken: cancellationToken);
        return new RbacUserStats(
            await Count(F.Empty), await Count(F.Eq(x => x.Status, RbacUserStatus.Active)), await Count(F.Eq(x => x.Status, RbacUserStatus.Inactive)),
            await Count(F.Eq(x => x.Status, RbacUserStatus.Locked)), await Count(F.Eq(x => x.Invitation!.Status, RbacInvitationStatus.Pending)),
            await Count(F.Eq(x => x.MfaRequired, true)), await Count(F.Gte(x => x.CreatedAt, (now ?? DateTime.UtcNow).AddDays(-30))));
    }

    /// <summary>The user an invitation token (its hash) was sent to, in any client.</summary>
    public async Task<RbacUser?> ByInvitationAsync(string tokenHash, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.Invitation!.TokenHash, tokenHash)).FirstOrDefaultAsync(cancellationToken);

    public async Task<RbacUser?> ByPasswordResetAsync(string tokenHash, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.PasswordReset!.TokenHash, tokenHash)).FirstOrDefaultAsync(cancellationToken);

    /// <summary>Role assignments in all (a user with three roles counts three).</summary>
    public async Task<long> CountAssignmentsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var row = await Collection.Aggregate().Match(Visible(clientId))
            .Group(new BsonDocument { ["_id"] = BsonNull.Value, ["n"] = new BsonDocument("$sum", new BsonDocument("$size", new BsonDocument("$ifNull", new BsonArray { "$role_codes", new BsonArray() }))) })
            .FirstOrDefaultAsync(cancellationToken);
        return row?["n"].ToInt64() ?? 0;
    }

    /// <summary>Holders per role code (upper case).</summary>
    public async Task<Dictionary<string, long>> CountByRoleAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var rows = await Collection.Aggregate().Match(Visible(clientId)).Unwind("role_codes")
            .Group(new BsonDocument { ["_id"] = new BsonDocument("$toUpper", "$role_codes"), ["n"] = new BsonDocument("$sum", 1) }).ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r["_id"].AsString, r => r["n"].ToInt64());
    }

    /// <summary>Records a sign-in (and clears failures and an expired automatic lock).</summary>
    public Task<bool> SaveSecurityStateAsync(RbacUser user, CancellationToken cancellationToken = default) => UpdateAsync(user.Id, user, cancellationToken);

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
            new CreateIndexModel<RbacUser>(Builders<RbacUser>.IndexKeys.Ascending(x => x.RoleCodes), new CreateIndexOptions { Name = "ix_platform_rbac_user_roles" }),
            new CreateIndexModel<RbacUser>(Builders<RbacUser>.IndexKeys.Ascending("invitation.token_hash"),
                new CreateIndexOptions<RbacUser> { Name = "ix_platform_rbac_user_invitation", Sparse = true }),
            new CreateIndexModel<RbacUser>(Builders<RbacUser>.IndexKeys.Ascending("password_reset.token_hash"),
                new CreateIndexOptions<RbacUser> { Name = "ix_platform_rbac_user_password_reset", Sparse = true })
        ], cancellationToken);
    }
}
