using A360.Notifications.Domain.Entities;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.Notifications.Repository.Repositories;

/// <summary>Who is asking: their user id and name (either may be a user recipient) and their roles.</summary>
public sealed record NotificationReader(IReadOnlyCollection<string> UserKeys, IReadOnlyCollection<string> Roles, string? ClientId)
{
    /// <summary>The key read state is kept under.</summary>
    public string ReadKey => UserKeys.First();
}

public interface INotificationRepository : IMongoRepository<Notification>
{
    /// <summary>Adds the notification unless one with its key exists; true when added.</summary>
    Task<bool> AddAsync(Notification notification, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Notification>> GetForAsync(NotificationReader reader, bool unreadOnly, int limit, CancellationToken cancellationToken = default);

    Task<long> CountUnreadAsync(NotificationReader reader, CancellationToken cancellationToken = default);

    /// <summary>Marks one (when <paramref name="id"/> is set) or all of the reader's notifications read; returns how many changed.</summary>
    Task<long> MarkReadAsync(NotificationReader reader, string? id, CancellationToken cancellationToken = default);
}

public sealed class NotificationRepository(IMongoDatabase database)
    : MongoRepository<Notification>(database.GetCollection<Notification>(CollectionName)), INotificationRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "notifications";

    public async Task<bool> AddAsync(Notification notification, CancellationToken cancellationToken = default)
    {
        try
        {
            await Collection.InsertOneAsync(notification, cancellationToken: cancellationToken);
            return true;
        }
        catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    private static FilterDefinition<Notification> For(NotificationReader reader)
    {
        var filter = Builders<Notification>.Filter;
        var query = filter.Ne(x => x.IsDeleted, true) & (
            (filter.Eq(x => x.RecipientType, NotificationRecipientTypes.User) & filter.In(x => x.Recipient, reader.UserKeys))
            | (filter.Eq(x => x.RecipientType, NotificationRecipientTypes.Role) & filter.In(x => x.Recipient, reader.Roles)));
        if (!string.IsNullOrWhiteSpace(reader.ClientId))
        {
            query &= filter.Eq(x => x.ClientId, reader.ClientId) | filter.Eq(x => x.ClientId, null);
        }

        return query;
    }

    private static FilterDefinition<Notification> Unread(NotificationReader reader) =>
        Builders<Notification>.Filter.Nin("read_by", reader.UserKeys);

    private static readonly Collation IgnoreCase = new("en", strength: CollationStrength.Secondary);

    public async Task<IReadOnlyList<Notification>> GetForAsync(NotificationReader reader, bool unreadOnly, int limit, CancellationToken cancellationToken = default)
    {
        var query = For(reader);
        if (unreadOnly) query &= Unread(reader);
        return await Collection.Find(query, new FindOptions { Collation = IgnoreCase })
            .SortByDescending(x => x.OccurredAt).Limit(Math.Clamp(limit, 1, 200)).ToListAsync(cancellationToken);
    }

    public Task<long> CountUnreadAsync(NotificationReader reader, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(For(reader) & Unread(reader), new CountOptions { Collation = IgnoreCase }, cancellationToken);

    public async Task<long> MarkReadAsync(NotificationReader reader, string? id, CancellationToken cancellationToken = default)
    {
        var query = For(reader) & Unread(reader);
        if (id is not null) query &= Builders<Notification>.Filter.Eq(x => x.Id, id);
        var result = await Collection.UpdateManyAsync(query, Builders<Notification>.Update.AddToSet(x => x.ReadBy, reader.ReadKey),
            new UpdateOptions { Collation = IgnoreCase }, cancellationToken);
        return result.ModifiedCount;
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<Notification>(Builders<Notification>.IndexKeys.Ascending(x => x.NotificationKey),
                new CreateIndexOptions { Name = "ux_notification_key", Unique = true }),
            new CreateIndexModel<Notification>(Builders<Notification>.IndexKeys.Ascending(x => x.RecipientType).Ascending(x => x.Recipient).Descending(x => x.OccurredAt),
                new CreateIndexOptions { Name = "ix_notification_recipient", Collation = IgnoreCase }),
            // Removes notifications whose ExpiresAt has passed; those without one are kept.
            new CreateIndexModel<Notification>(Builders<Notification>.IndexKeys.Ascending(x => x.ExpiresAt),
                new CreateIndexOptions { Name = "ttl_notification_expires", ExpireAfter = TimeSpan.Zero })
        ], cancellationToken);
}
