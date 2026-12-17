using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.DocumentEngine.AccessControl;

public sealed class DocumentGroupRepository(IMongoDatabase database)
    : MongoRepository<DocumentUserGroup>(database.GetCollection<DocumentUserGroup>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_document_groups";

    private static readonly Collation IgnoreCase = new("en", strength: CollationStrength.Secondary);

    private static FilterDefinitionBuilder<DocumentUserGroup> F => Builders<DocumentUserGroup>.Filter;

    public static FilterDefinition<DocumentUserGroup> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<DocumentUserGroup>> SearchAsync(string? clientId, string? search, string? status, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(search)) query &= F.Regex(x => x.Name, MongoText.Containing(search)) | F.Regex(x => x.Code, MongoText.Containing(search));
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        return await Find(query).SortBy(x => x.Name).Limit(2000).ToListAsync(cancellationToken);
    }

    public async Task<DocumentUserGroup?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>Active groups with one of these member keys.</summary>
    public async Task<IReadOnlyList<DocumentUserGroup>> OfMemberAsync(string? clientId, IReadOnlyCollection<string> keys, CancellationToken cancellationToken = default) =>
        keys.Count == 0
            ? []
            : await Find(Visible(clientId) & F.Eq(x => x.Status, DocumentGroupStatus.Active) & F.AnyIn(x => x.MemberKeys, keys)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<DocumentUserGroup>> ByIdsAsync(IEnumerable<string> ids, CancellationToken cancellationToken = default)
    {
        var valid = ids.Where(MongoObjectId.IsValid).Distinct().ToList();
        return valid.Count == 0 ? [] : await Find(F.Eq(x => x.IsDeleted, false) & F.In(x => x.Id, valid)).ToListAsync(cancellationToken);
    }

    public async Task<bool> NameTakenAsync(string? clientId, string name, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId) & F.Regex(x => x.Name, MongoText.Exactly(name));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    /// <summary>Groups whose matrix names the folder.</summary>
    public async Task<bool> UsesFolderAsync(string folderId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.ElemMatch(x => x.Permissions, p => p.Scope == folderId)).AnyAsync(cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<DocumentUserGroup>(Builders<DocumentUserGroup>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Name),
                new CreateIndexOptions<DocumentUserGroup>
                {
                    Name = "ux_platform_document_group_name", Unique = true, Collation = IgnoreCase, PartialFilterExpression = new BsonDocument("is_deleted", false)
                }),
            new CreateIndexModel<DocumentUserGroup>(Builders<DocumentUserGroup>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.MemberKeys),
                new CreateIndexOptions { Name = "ix_platform_document_group_members" })
        ], cancellationToken);
}

public sealed class DocumentPolicyRepository(IMongoDatabase database)
    : MongoRepository<DocumentPolicy>(database.GetCollection<DocumentPolicy>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_document_policies";

    private static FilterDefinitionBuilder<DocumentPolicy> F => Builders<DocumentPolicy>.Filter;

    public static FilterDefinition<DocumentPolicy> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<DocumentPolicy>> SearchAsync(
        string? clientId, string? search, string? groupId, string? status, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(search)) query &= F.Regex(x => x.Name, MongoText.Containing(search)) | F.Regex(x => x.Code, MongoText.Containing(search));
        if (!string.IsNullOrWhiteSpace(groupId)) query &= F.Eq(x => x.GroupId, groupId.Trim());
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        return await Find(query).SortBy(x => x.Name).Limit(2000).ToListAsync(cancellationToken);
    }

    public async Task<DocumentPolicy?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<IReadOnlyList<DocumentPolicy>> ActiveForGroupsAsync(IReadOnlyCollection<string> groupIds, CancellationToken cancellationToken = default) =>
        groupIds.Count == 0
            ? []
            : await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.Status, DocumentGroupStatus.Active) & F.In(x => x.GroupId, groupIds)).ToListAsync(cancellationToken);

    public async Task<long> CountForGroupAsync(string groupId, CancellationToken cancellationToken = default) =>
        await Collection.CountDocumentsAsync(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.GroupId, groupId), cancellationToken: cancellationToken);

    /// <summary>Policies naming the folder or group in their scope.</summary>
    public async Task<bool> UsesScopeAsync(string type, string value, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.ElemMatch(x => x.Scopes, s => s.Type == type && s.Value == value)).AnyAsync(cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<DocumentPolicy>(Builders<DocumentPolicy>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.GroupId),
                new CreateIndexOptions { Name = "ix_platform_document_policy_group" }),
            cancellationToken: cancellationToken);
}
