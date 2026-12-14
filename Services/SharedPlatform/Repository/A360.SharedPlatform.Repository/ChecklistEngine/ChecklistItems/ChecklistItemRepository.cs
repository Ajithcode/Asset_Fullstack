using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.ChecklistEngine.ChecklistItems;

public sealed record ChecklistItemQuery(
    string? ClientId, string? Category = null, string? ResponseType = null, string? Status = null, string? Module = null, string? Tag = null,
    string? Search = null, int Limit = 500);

public sealed class ChecklistItemRepository(IMongoDatabase database)
    : MongoRepository<ChecklistItem>(database.GetCollection<ChecklistItem>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_checklist_items";

    private static FilterDefinitionBuilder<ChecklistItem> F => Builders<ChecklistItem>.Filter;

    /// <summary>Not deleted; the client's own and shared (no client) items when a client is given.</summary>
    public static FilterDefinition<ChecklistItem> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & (F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null));
    }

    public async Task<IReadOnlyList<ChecklistItem>> SearchAsync(ChecklistItemQuery query, CancellationToken cancellationToken = default)
    {
        var filter = Visible(query.ClientId);
        if (!string.IsNullOrWhiteSpace(query.Category)) filter &= F.Regex(x => x.Category, MongoText.Exactly(query.Category));
        if (!string.IsNullOrWhiteSpace(query.ResponseType)) filter &= F.Regex("definition.response_type", MongoText.Exactly(query.ResponseType));
        if (!string.IsNullOrWhiteSpace(query.Status)) filter &= F.Regex(x => x.Status, MongoText.Exactly(query.Status));
        if (!string.IsNullOrWhiteSpace(query.Module)) filter &= F.Size(x => x.Modules, 0) | F.Regex("modules", MongoText.Exactly(query.Module));
        if (!string.IsNullOrWhiteSpace(query.Tag)) filter &= F.Regex("tags", MongoText.Exactly(query.Tag));
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = MongoText.Containing(query.Search);
            filter &= F.Regex(x => x.Code, pattern) | F.Regex("definition.text", pattern) | F.Regex(x => x.Category, pattern) | F.Regex("tags", pattern);
        }

        return await Find(filter).SortBy(x => x.Category).ThenBy(x => x.Code).Limit(Math.Clamp(query.Limit, 1, 2000)).ToListAsync(cancellationToken);
    }

    public async Task<ChecklistItem?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<IReadOnlyList<ChecklistItem>> GetManyAsync(IEnumerable<string> ids, string? clientId, CancellationToken cancellationToken = default)
    {
        var valid = ids.Where(MongoObjectId.IsValid).Distinct().ToList();
        return valid.Count == 0 ? [] : await Find(Visible(clientId) & F.In(x => x.Id, valid)).ToListAsync(cancellationToken);
    }

    public async Task<bool> CodeTakenAsync(string code, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Code, MongoText.Exactly(code));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<ChecklistItem>(
                Builders<ChecklistItem>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
                new CreateIndexOptions<ChecklistItem> { Name = "ux_platform_checklist_item_code", Unique = true, PartialFilterExpression = F.Eq(x => x.IsDeleted, false) }),
            new CreateIndexModel<ChecklistItem>(
                Builders<ChecklistItem>.IndexKeys.Ascending(x => x.Category).Ascending(x => x.Status),
                new CreateIndexOptions { Name = "ix_platform_checklist_item_category" })
        ], cancellationToken);
}
