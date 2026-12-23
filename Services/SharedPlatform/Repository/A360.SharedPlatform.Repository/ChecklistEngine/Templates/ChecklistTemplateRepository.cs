using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.ChecklistEngine.Templates;

public sealed class ChecklistTemplateRepository(IMongoDatabase database)
    : MongoRepository<ChecklistTemplate>(database.GetCollection<ChecklistTemplate>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_checklist_templates";

    private static FilterDefinitionBuilder<ChecklistTemplate> F => Builders<ChecklistTemplate>.Filter;

    public static FilterDefinition<ChecklistTemplate> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & (F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null));
    }

    /// <param name="module">Templates meant for this module (or for any module).</param>
    public async Task<IReadOnlyList<ChecklistTemplate>> SearchAsync(
        string? clientId, string? module, string? category, string? assetCategory, string? status, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(module)) query &= F.Size(x => x.Modules, 0) | F.Regex("modules", MongoText.Exactly(module));
        if (!string.IsNullOrWhiteSpace(assetCategory)) query &= F.Size(x => x.AssetCategories, 0) | F.Regex("asset_categories", MongoText.Exactly(assetCategory));
        if (!string.IsNullOrWhiteSpace(category)) query &= F.Regex(x => x.Category, MongoText.Exactly(category));
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Name, pattern) | F.Regex(x => x.Code, pattern) | F.Regex(x => x.Description, pattern)
                     | F.Regex(x => x.Category, pattern) | F.Regex("tags", pattern);
        }

        return await Find(query).SortBy(x => x.Name).Limit(2000).ToListAsync(cancellationToken);
    }

    /// <summary>Every visible template: for the summary cards and the per-category counts.</summary>
    public async Task<IReadOnlyList<ChecklistTemplate>> AllVisibleAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId)).ToListAsync(cancellationToken);

    /// <summary>
    /// Reusable Across Modules: templates mapped to modules (all templates when <paramref name="includeUnmapped"/>),
    /// newest change first.
    /// </summary>
    public async Task<IReadOnlyList<ChecklistTemplate>> MappingsAsync(
        string? clientId, string? module, string? category, string? status, string? search, bool includeUnmapped, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!includeUnmapped) query &= F.SizeGt(x => x.Modules, 0);
        if (!string.IsNullOrWhiteSpace(module)) query &= F.Regex("modules", MongoText.Exactly(module));
        if (!string.IsNullOrWhiteSpace(category)) query &= F.Regex(x => x.Category, MongoText.Exactly(category));
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Name, pattern) | F.Regex(x => x.Code, pattern) | F.Regex("modules", pattern);
        }

        return await Find(query).SortByDescending(x => x.UpdatedAt).Limit(1000).ToListAsync(cancellationToken);
    }

    /// <summary>How many templates (drafts) use each library item id (the "Used In" column).</summary>
    public async Task<Dictionary<string, int>> ItemUsageAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var templates = await Find(Visible(clientId) & F.Exists("draft.sections.items.library_item_id"))
            .Project(x => x.Draft).ToListAsync(cancellationToken);
        return templates
            .SelectMany(draft => draft.AllItems().Select(x => x.Item.LibraryItemId).Where(id => id is not null).Distinct())
            .GroupBy(id => id!).ToDictionary(g => g.Key, g => g.Count());
    }

    /// <summary>Templates (the client's own) of this category.</summary>
    public async Task<long> CountInCategoryAsync(string category, string? clientId, CancellationToken cancellationToken = default) =>
        await Collection.CountDocumentsAsync(Visible(clientId) & F.Regex(x => x.Category, MongoText.Exactly(category)), cancellationToken: cancellationToken);

    /// <summary>Gives the templates of one category another name (a category was renamed).</summary>
    public async Task RenameCategoryAsync(string from, string to, string? clientId, CancellationToken cancellationToken = default) =>
        await Collection.UpdateManyAsync(
            F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Category, MongoText.Exactly(from)),
            Builders<ChecklistTemplate>.Update.Set(x => x.Category, to), cancellationToken: cancellationToken);

    public async Task<ChecklistTemplate?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>The client's own template with this code before a shared one.</summary>
    public async Task<ChecklistTemplate?> GetByCodeAsync(string code, string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId) & F.Regex(x => x.Code, MongoText.Exactly(code))).SortByDescending(x => x.ClientId).FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> CodeTakenAsync(string code, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Code, MongoText.Exactly(code));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    /// <summary>Codes of templates whose draft uses this library item.</summary>
    public async Task<IReadOnlyList<string>> CodesUsingItemAsync(string libraryItemId, CancellationToken cancellationToken = default) =>
        (await Find(F.Eq(x => x.IsDeleted, false) & F.Eq("draft.sections.items.library_item_id", libraryItemId))
            .Project(x => x.Code).ToListAsync(cancellationToken));

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<ChecklistTemplate>(
                Builders<ChecklistTemplate>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
                new CreateIndexOptions<ChecklistTemplate> { Name = "ux_platform_checklist_template_code", Unique = true, PartialFilterExpression = F.Eq(x => x.IsDeleted, false) }),
            new CreateIndexModel<ChecklistTemplate>(
                Builders<ChecklistTemplate>.IndexKeys.Ascending("draft.sections.items.library_item_id"),
                new CreateIndexOptions { Name = "ix_platform_checklist_template_library_item" })
        ], cancellationToken);
}

public sealed class ChecklistTemplateVersionRepository(IMongoDatabase database)
    : MongoRepository<ChecklistTemplateVersion>(database.GetCollection<ChecklistTemplateVersion>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_checklist_template_versions";

    public async Task<ChecklistTemplateVersion?> GetAsync(string templateId, int version, CancellationToken cancellationToken = default) =>
        await Find(x => x.TemplateId == templateId && x.Version == version).FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<ChecklistTemplateVersion>> ListAsync(string templateId, CancellationToken cancellationToken = default) =>
        await Find(x => x.TemplateId == templateId).SortByDescending(x => x.Version).ToListAsync(cancellationToken);

    /// <summary>Every version of these templates, newest first, with an empty <see cref="ChecklistTemplateVersion.Content"/>.</summary>
    public async Task<IReadOnlyList<ChecklistTemplateVersion>> ListWithoutContentAsync(
        IEnumerable<string> templateIds, CancellationToken cancellationToken = default) =>
        await Find(Builders<ChecklistTemplateVersion>.Filter.In(x => x.TemplateId, templateIds))
            .Project<ChecklistTemplateVersion>(Builders<ChecklistTemplateVersion>.Projection.Exclude(x => x.Content))
            .SortByDescending(x => x.PublishedAt).ToListAsync(cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<ChecklistTemplateVersion>(
                Builders<ChecklistTemplateVersion>.IndexKeys.Ascending(x => x.TemplateId).Ascending(x => x.Version),
                new CreateIndexOptions { Name = "ux_platform_checklist_template_version", Unique = true }),
            cancellationToken: cancellationToken);
}
