using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.NotificationEngine.EmailSms;

public sealed class NotificationChannelSetupRepository(IMongoDatabase database)
    : MongoRepository<NotificationChannelSetup>(database.GetCollection<NotificationChannelSetup>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_notification_channel_setup";

    /// <summary>The client's own settings; null until first saved.</summary>
    public async Task<NotificationChannelSetup?> GetForAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Builders<NotificationChannelSetup>.Filter.Eq(x => x.ClientId, clientId)).FirstOrDefaultAsync(cancellationToken);

    /// <summary>The settings in force: the client's own, else the shared ones, else every channel on without limits.</summary>
    public async Task<NotificationChannelSetup> InForceAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await GetForAsync(clientId, cancellationToken)
        ?? (clientId is null ? null : await GetForAsync(null, cancellationToken))
        ?? new NotificationChannelSetup();

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<NotificationChannelSetup>(Builders<NotificationChannelSetup>.IndexKeys.Ascending(x => x.ClientId),
                new CreateIndexOptions { Name = "ux_platform_notification_channel_setup_client", Unique = true }),
            cancellationToken: cancellationToken);
}
