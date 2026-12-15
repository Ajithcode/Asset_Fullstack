using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.ChecklistEngine.Categories;

public sealed class ChecklistCategoryRepository(IMongoDatabase database)
    : MongoRepository<ChecklistCategory>(database.GetCollection<ChecklistCategory>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_checklist_categories";

    private static FilterDefinitionBuilder<ChecklistCategory> F => Builders<ChecklistCategory>.Filter;

    /// <summary>Not deleted; the client's own and the shared ones (no client).</summary>
    public static FilterDefinition<ChecklistCategory> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & (F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null));
    }

    public async Task<IReadOnlyList<ChecklistCategory>> SearchAsync(string? clientId, string? status, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(search)) query &= F.Regex(x => x.Name, MongoText.Containing(search)) | F.Regex(x => x.Description, MongoText.Containing(search));
        // A client's own category hides a shared one of the same name.
        return (await Find(query).ToListAsync(cancellationToken))
            .GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(c => c.ClientId is not null).First())
            .OrderBy(c => c.Name)
            .ToList();
    }

    public async Task<ChecklistCategory?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>By name, ignoring case: the client's own before a shared one.</summary>
    public async Task<ChecklistCategory?> GetByNameAsync(string name, string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId) & F.Regex(x => x.Name, MongoText.Exactly(name))).SortByDescending(x => x.ClientId).FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> NameTakenAsync(string name, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Name, MongoText.Exactly(name));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    /// <summary>Adds the shared categories that don't exist yet (by name); returns how many were added.</summary>
    public async Task<int> SeedSharedAsync(IEnumerable<(string Name, string Description)> categories, CancellationToken cancellationToken = default)
    {
        var added = 0;
        var now = DateTime.UtcNow;
        foreach (var (name, description) in categories)
        {
            var result = await Collection.UpdateOneAsync(
                F.Eq(x => x.ClientId, null) & F.Eq(x => x.IsDeleted, false) & F.Regex(x => x.Name, MongoText.Exactly(name)),
                Builders<ChecklistCategory>.Update
                    .SetOnInsert(x => x.Id, MongoObjectId.Create())
                    .SetOnInsert(x => x.Name, name)
                    .SetOnInsert(x => x.Description, description)
                    .SetOnInsert(x => x.Status, ChecklistCategoryStatus.Active)
                    .SetOnInsert(x => x.ClientId, null)
                    .SetOnInsert(x => x.IsDeleted, false)
                    .SetOnInsert(x => x.CreatedAt, now)
                    .SetOnInsert(x => x.CreatedBy, "system"),
                new UpdateOptions { IsUpsert = true },
                cancellationToken);
            if (result.UpsertedId is not null) added++;
        }

        return added;
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<ChecklistCategory>(
                Builders<ChecklistCategory>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Name),
                new CreateIndexOptions<ChecklistCategory>
                {
                    Name = "ux_platform_checklist_category_name", Unique = true, PartialFilterExpression = F.Eq(x => x.IsDeleted, false),
                    Collation = new Collation("en", strength: CollationStrength.Secondary)
                }),
            cancellationToken: cancellationToken);
}
