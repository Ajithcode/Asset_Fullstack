using A360.Domain.Notifications;
using A360.Notifications.Domain.Entities;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.Notifications.Repository.Repositories;

public interface INotificationRuleRepository : IMongoRepository<NotificationRule>
{
    Task<IReadOnlyList<NotificationRule>> GetAllActiveAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NotificationRule>> SearchAsync(string? clientId, CancellationToken cancellationToken = default);
}

public sealed class NotificationRuleRepository(IMongoDatabase database)
    : MongoRepository<NotificationRule>(database.GetCollection<NotificationRule>(CollectionName)), INotificationRuleRepository
{
    public const string CollectionName = "notification_rules";

    public async Task<IReadOnlyList<NotificationRule>> GetAllActiveAsync(CancellationToken cancellationToken = default) =>
        await Find(Builders<NotificationRule>.Filter.Ne(x => x.IsDeleted, true) & Builders<NotificationRule>.Filter.Eq(x => x.Enabled, true))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<NotificationRule>> SearchAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var filter = Builders<NotificationRule>.Filter;
        var query = filter.Ne(x => x.IsDeleted, true);
        if (!string.IsNullOrWhiteSpace(clientId)) query &= filter.Eq(x => x.ClientId, clientId) | filter.Eq(x => x.ClientId, null);
        return await Find(query).SortBy(x => x.Name).ToListAsync(cancellationToken);
    }

    /// <summary>Whether the rule applies to the event.</summary>
    public static bool Matches(NotificationRule rule, NotificationEvent notificationEvent) =>
        rule.Enabled
        && (rule.EventTypes.Count == 0 || rule.EventTypes.Contains(notificationEvent.EventType, StringComparer.OrdinalIgnoreCase))
        && (rule.SourceModules.Count == 0 || rule.SourceModules.Contains(notificationEvent.SourceModule, StringComparer.OrdinalIgnoreCase))
        && NotificationSeverities.Rank(notificationEvent.Severity) >= NotificationSeverities.Rank(rule.MinSeverity)
        && (rule.ClientId is null || rule.ClientId == notificationEvent.ClientId);
}
