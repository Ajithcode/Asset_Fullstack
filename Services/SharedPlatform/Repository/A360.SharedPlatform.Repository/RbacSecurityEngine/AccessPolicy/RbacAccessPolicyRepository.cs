using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.RbacSecurityEngine.AccessPolicy;

public sealed class RbacAccessPolicyRepository(IMongoDatabase database)
    : MongoRepository<RbacAccessPolicy>(database.GetCollection<RbacAccessPolicy>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_rbac_access_policies";

    private static FilterDefinitionBuilder<RbacAccessPolicy> F => Builders<RbacAccessPolicy>.Filter;

    public static FilterDefinition<RbacAccessPolicy> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    /// <summary>In code order (PR-01, PR-02, …).</summary>
    public async Task<IReadOnlyList<RbacAccessPolicy>> SearchAsync(
        string? clientId, string? type, string? effect, bool? enabled, string? roleCode, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(type)) query &= F.Regex(x => x.Type, MongoText.Exactly(type));
        if (!string.IsNullOrWhiteSpace(effect)) query &= F.Regex(x => x.Effect, MongoText.Exactly(effect));
        if (enabled is { } on) query &= F.Eq(x => x.Enabled, on);
        if (!string.IsNullOrWhiteSpace(roleCode)) query &= F.Eq(x => x.AllRoles, true) | F.Regex(x => x.RoleCodes, MongoText.Exactly(roleCode));
        if (!string.IsNullOrWhiteSpace(search))
        {
            // "Search rules or roles…"
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Name, pattern) | F.Regex(x => x.Code, pattern) | F.Regex(x => x.RoleCodes, pattern) | F.Regex(x => x.Description, pattern);
        }

        return await Find(query).SortBy(x => x.CreatedAt).ThenBy(x => x.Code).ToListAsync(cancellationToken);
    }

    /// <summary>Enabled rules of the client, for deciding access.</summary>
    public async Task<IReadOnlyList<RbacAccessPolicy>> EnabledAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId) & F.Eq(x => x.Enabled, true)).ToListAsync(cancellationToken);

    public async Task<RbacAccessPolicy?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<(long Total, long Enabled)> CountAsync(string? clientId, CancellationToken cancellationToken = default) =>
        (await Collection.CountDocumentsAsync(Visible(clientId), cancellationToken: cancellationToken),
         await Collection.CountDocumentsAsync(Visible(clientId) & F.Eq(x => x.Enabled, true), cancellationToken: cancellationToken));

    /// <summary>Rules naming a role (to stop deleting a role still used by a rule).</summary>
    public Task<long> CountNamingRoleAsync(string roleCode, string? clientId, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(Visible(clientId) & F.Regex(x => x.RoleCodes, MongoText.Exactly(roleCode)), cancellationToken: cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<RbacAccessPolicy>(
                Builders<RbacAccessPolicy>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
                new CreateIndexOptions<RbacAccessPolicy> { Name = "ux_platform_rbac_policy_code", Unique = true, PartialFilterExpression = new BsonDocument("is_deleted", false) }),
            new CreateIndexModel<RbacAccessPolicy>(
                Builders<RbacAccessPolicy>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Enabled),
                new CreateIndexOptions { Name = "ix_platform_rbac_policy_enabled" })
        ], cancellationToken);
}
