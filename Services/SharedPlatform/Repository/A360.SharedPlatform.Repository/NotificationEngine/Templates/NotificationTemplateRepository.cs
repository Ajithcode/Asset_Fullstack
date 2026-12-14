using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.NotificationEngine.Templates;

public sealed class NotificationTemplateRepository(IMongoDatabase database)
    : MongoRepository<NotificationTemplate>(database.GetCollection<NotificationTemplate>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_notification_templates";

    private static FilterDefinitionBuilder<NotificationTemplate> F => Builders<NotificationTemplate>.Filter;

    /// <summary>The client's own templates and shared ones (no client).</summary>
    public static FilterDefinition<NotificationTemplate> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & (F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null));
    }

    public async Task<IReadOnlyList<NotificationTemplate>> SearchAsync(
        string? clientId, string? eventType, string? channel, string? status, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(eventType)) query &= F.Regex(x => x.EventType, MongoText.Exactly(eventType));
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        switch (NotificationChannelNames.Canonical(channel))
        {
            case NotificationChannelNames.Email: query &= F.Ne(x => x.Email, null); break;
            case NotificationChannelNames.Sms: query &= F.Ne(x => x.Sms, null); break;
            case NotificationChannelNames.InApp: query &= F.Ne(x => x.InApp, null); break;
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Code, pattern) | F.Regex(x => x.Name, pattern) | F.Regex(x => x.EventType, pattern) | F.Regex(x => x.Category, pattern);
        }

        return await Find(query).SortBy(x => x.Code).ToListAsync(cancellationToken);
    }

    public async Task<NotificationTemplate?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>The client's own template with this code before a shared one.</summary>
    public async Task<NotificationTemplate?> GetByCodeAsync(string code, string? clientId, CancellationToken cancellationToken = default) =>
        (await Find(Visible(clientId) & F.Regex(x => x.Code, MongoText.Exactly(code))).ToListAsync(cancellationToken))
        .OrderByDescending(t => t.ClientId is not null).FirstOrDefault();

    public async Task<bool> CodeTakenAsync(string code, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Code, MongoText.Exactly(code));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<NotificationTemplate>(
                Builders<NotificationTemplate>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
                new CreateIndexOptions<NotificationTemplate>
                {
                    Name = "ux_platform_notification_template_code",
                    Unique = true,
                    Collation = new Collation("en", strength: CollationStrength.Secondary),
                    PartialFilterExpression = new BsonDocument("is_deleted", false)
                }),
            cancellationToken: cancellationToken);
}
