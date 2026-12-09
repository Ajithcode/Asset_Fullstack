using A360.Domain.Notifications;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Repository.Repositories;
using A360.Repository.Outbox;
using MongoDB.Driver;

namespace A360.MovementCustody.Api.Integration;

public sealed class MovementCustodyNotificationSettings
{
    public const string SectionName = "Notifications";

    public bool Enabled { get; set; } = true;

    /// <summary>How often open check-outs are scanned for overdue returns.</summary>
    public int OverdueScanMinutes { get; set; } = 15;

    /// <summary>Roles told about every exception besides the notification rules (none by default: rules decide).</summary>
    public List<string> ExceptionRoles { get; set; } = [];
}

/// <summary>
/// Publishes Movement &amp; Custody events to the Notifications module: queued in the outbox (so a send that fails is
/// retried and never doubled), then posted to Notifications (POST /api/notifications/events, service token).
/// </summary>
public sealed class NotificationPublisher(IOutbox outbox, MovementCustodyNotificationSettings settings)
{
    public const string MessageType = "notifications.event";

    public Task PublishAsync(NotificationEvent notificationEvent, CancellationToken cancellationToken) =>
        settings.Enabled
            ? outbox.EnqueueAsync(MessageType, notificationEvent.EventId, notificationEvent, cancellationToken)
            : Task.CompletedTask;

    public Task ExceptionRaisedAsync(string id, MovementCustodyException exception, CancellationToken cancellationToken) =>
        PublishAsync(new NotificationEvent(
            $"mc-exception:{id}",
            NotificationEventTypes.ExceptionRaised,
            MovementCustodyIntegration.Module,
            $"{exception.ExceptionType}: {exception.Title}",
            exception.Details,
            exception.Severity,
            exception.AssetCode ?? exception.AssetId,
            exception.SourceReference,
            $"/movement-custody/exceptions/{id}",
            null,
            settings.ExceptionRoles,
            exception.ClientId,
            exception.DetectedAt), cancellationToken);

    public Task OwnershipChangeDecidedAsync(OwnershipChangeRequest change, CancellationToken cancellationToken) =>
        PublishAsync(new NotificationEvent(
            $"mc-ownership-change:{change.Id}:{change.Status}".ToLowerInvariant(),
            NotificationEventTypes.OwnershipChangeDecided,
            MovementCustodyIntegration.Module,
            $"Ownership change {change.RequestNumber} {change.Status?.ToLowerInvariant()}",
            $"{change.AssetTag ?? change.AssetId}: {change.FromOwner} → {change.ToOwner}"
            + (string.IsNullOrWhiteSpace(change.DecisionRemarks) ? "" : $". {change.DecisionRemarks}"),
            NotificationSeverities.Info,
            change.AssetId,
            change.RequestNumber,
            $"/movement-custody/ownership-changes/{change.Id}",
            string.IsNullOrWhiteSpace(change.RequestedBy) ? null : [change.RequestedBy],
            null,
            change.ClientId,
            change.DecidedAt ?? DateTime.UtcNow), cancellationToken);
}

/// <summary>Posts queued notification events to the Notifications module (HttpClient "Notifications", service token).</summary>
public sealed class NotificationsOutboxHandler(IHttpClientFactory httpClientFactory) : IOutboxHandler
{
    public const string ClientName = "Notifications";

    public string Type => NotificationPublisher.MessageType;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/notifications/events")
        {
            Content = JsonContent.Create(message.PayloadAs<NotificationEvent>())
        };
        request.Headers.Add("Idempotency-Key", message.Id);
        using var response = await httpClientFactory.CreateClient(ClientName).SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Notifications answered {(int)response.StatusCode} {response.ReasonPhrase}", null, response.StatusCode);
        }
    }
}

/// <summary>
/// Tells the person who checked an asset out (and the custodian) when it is past its expected return: once per
/// check-out and due date, so an extension that is missed again notifies again.
/// </summary>
public sealed class OverdueCheckOutNotifier(IMongoDatabase database, NotificationPublisher publisher, TimeProvider? clock = null)
{
    public async Task<int> ScanAsync(CancellationToken cancellationToken)
    {
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var filter = Builders<AssetCheckOut>.Filter;
        var overdue = await database.GetCollection<AssetCheckOut>(AssetCheckOutRepository.CollectionName)
            .Find(filter.Eq(x => x.Status, CheckOutStatus.CheckedOut) & filter.Eq(x => x.IsDeleted, false) & filter.Lt(x => x.ExpectedReturnAt, now))
            .Limit(1000).ToListAsync(cancellationToken);

        foreach (var checkOut in overdue)
        {
            var recipients = new[] { checkOut.CheckedOutBy, checkOut.CheckedOutTo.CustodianId }
                .Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var days = Math.Max(0, (int)(now - checkOut.ExpectedReturnAt).TotalDays);
            await publisher.PublishAsync(new NotificationEvent(
                $"mc-checkout-overdue:{checkOut.Id}:{checkOut.ExpectedReturnAt.Ticks}",
                NotificationEventTypes.CheckOutOverdue,
                MovementCustodyIntegration.Module,
                $"{checkOut.AssetTag ?? checkOut.AssetCode ?? checkOut.AssetId} is overdue for return",
                $"Checked out to {checkOut.CheckedOutTo.CustodianName} ({checkOut.TransactionNumber}); due {checkOut.ExpectedReturnAt:dd MMM yyyy HH:mm} UTC"
                + (days > 0 ? $", {days} day(s) late" : ""),
                days >= 7 ? NotificationSeverities.High : NotificationSeverities.Medium,
                checkOut.AssetCode ?? checkOut.AssetId,
                checkOut.TransactionNumber,
                $"/movement-custody/check-outs/{checkOut.Id}",
                recipients,
                null,
                checkOut.ClientId,
                checkOut.ExpectedReturnAt), cancellationToken);
        }

        return overdue.Count;
    }
}

public sealed class OverdueCheckOutWorker(IServiceScopeFactory scopes, MovementCustodyNotificationSettings settings, ILogger<OverdueCheckOutWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.Enabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<OverdueCheckOutNotifier>().ScanAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Scanning for overdue check-outs failed; retrying next run.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromMinutes(Math.Max(1, settings.OverdueScanMinutes)), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
