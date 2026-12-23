using A360.Repository.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.NotificationEngine.Templates;

public sealed class NotificationTemplateVersionRepository(IMongoDatabase database)
    : MongoRepository<NotificationTemplateVersion>(database.GetCollection<NotificationTemplateVersion>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_notification_template_versions";

    private static FilterDefinitionBuilder<NotificationTemplateVersion> F => Builders<NotificationTemplateVersion>.Filter;

    /// <summary>The latest versions of every template the client sees, newest first.</summary>
    public async Task<IReadOnlyList<NotificationTemplateVersion>> SearchAsync(string? clientId, int limit, CancellationToken cancellationToken = default)
    {
        var query = string.IsNullOrWhiteSpace(clientId) ? F.Empty : F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null);
        return await Find(query).SortByDescending(x => x.CreatedAt).ThenByDescending(x => x.Version).Limit(Math.Clamp(limit, 1, 1000)).ToListAsync(cancellationToken);
    }

    public async Task<NotificationTemplateVersion?> GetAsync(string templateId, int version, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.TemplateId, templateId) & F.Eq(x => x.Version, version)).FirstOrDefaultAsync(cancellationToken);

    /// <summary>Writes a version unless it is there already.</summary>
    public async Task AddAsync(NotificationTemplateVersion version, CancellationToken cancellationToken = default)
    {
        if (await GetAsync(version.TemplateId, version.Version, cancellationToken) is not null) return;
        try
        {
            await CreateAsync(version, cancellationToken);
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            // Written at the same moment by another save.
        }
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<NotificationTemplateVersion>(Builders<NotificationTemplateVersion>.IndexKeys.Ascending(x => x.TemplateId).Ascending(x => x.Version),
                new CreateIndexOptions { Name = "ux_platform_notification_template_version", Unique = true }),
            new CreateIndexModel<NotificationTemplateVersion>(Builders<NotificationTemplateVersion>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.CreatedAt),
                new CreateIndexOptions { Name = "ix_platform_notification_template_version_recent" })
        ], cancellationToken);
}

public sealed class NotificationTemplateCategoryRepository(IMongoDatabase database)
    : MongoRepository<NotificationTemplateCategory>(database.GetCollection<NotificationTemplateCategory>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_notification_template_categories";

    /// <summary>The client's own list, removed ones included; empty until the list is first changed.</summary>
    public async Task<IReadOnlyList<NotificationTemplateCategory>> AllAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Builders<NotificationTemplateCategory>.Filter.Eq(x => x.ClientId, clientId)).SortBy(x => x.CreatedAt).ThenBy(x => x.Id).ToListAsync(cancellationToken);

    /// <summary>Puts the standard list in place before its first change (twice at once: written once).</summary>
    public async Task SeedAsync(IReadOnlyList<NotificationTemplateCategory> standard, CancellationToken cancellationToken = default)
    {
        try
        {
            await Collection.InsertManyAsync(standard, new InsertManyOptions { IsOrdered = false }, cancellationToken);
        }
        catch (MongoBulkWriteException<NotificationTemplateCategory> exception) when (exception.WriteErrors.All(e => e.Category == ServerErrorCategory.DuplicateKey))
        {
            // Seeded at the same moment by another change.
        }
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<NotificationTemplateCategory>(Builders<NotificationTemplateCategory>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Name),
                new CreateIndexOptions
                {
                    Name = "ux_platform_notification_template_category_name", Unique = true, Collation = new Collation("en", strength: CollationStrength.Secondary)
                }),
            cancellationToken: cancellationToken);
}
