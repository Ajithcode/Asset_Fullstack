using A360.Domain.Notifications;
using A360.Repository.Outbox;

namespace A360.SharedPlatform.Api.NotificationEngine.EmailSms;

/// <summary>
/// What to send, to whom, on which channels. <see cref="Key"/> makes it idempotent: the same key never sends the same
/// channel to the same address twice (and the in-app notification goes once).
/// </summary>
public sealed record NotificationSendRequest(
    string Key,
    string Origin,
    IReadOnlyCollection<string> Channels,
    NotificationTemplate? Template,
    IReadOnlyDictionary<string, string> Values,
    IReadOnlyCollection<string> Users,
    IReadOnlyCollection<string> Roles,
    IReadOnlyCollection<string> Addresses,
    string EventType,
    string SourceModule,
    string Severity,
    string? Reference,
    string? AssetId,
    string? Link,
    string? EventId,
    string? ClientId,
    string? TenantId,
    string? RuleId = null,
    string? RuleName = null,
    string? AlertId = null,
    int? EscalationLevel = null,
    string? Prefix = null,
    IReadOnlyList<int>? RetryDelaysMinutes = null);

/// <param name="Unreachable">People with no address for a chosen channel.</param>
public sealed record NotificationSendResult(int InAppRecipients, int Emails, int Sms, int Skipped, IReadOnlyList<string> Unreachable);

/// <summary>A plan of who gets what, before anything is sent (for dry runs and previews).</summary>
public sealed record NotificationAudience(
    IReadOnlyList<string> InAppUsers, IReadOnlyList<string> InAppRoles, IReadOnlyList<NotificationContact> Email, IReadOnlyList<NotificationContact> Sms,
    IReadOnlyList<string> Unreachable);

/// <summary>
/// Email / SMS: turns a send request into deliveries, one per address and channel, queued in the outbox and sent with
/// retries by <see cref="NotificationDeliveryHandler"/>; in-app notifications go to the Notifications module's inbox.
/// Channels that aren't set up are recorded as skipped (and can be sent again from the log once they are).
/// </summary>
public sealed class NotificationSender(
    NotificationDirectory directory,
    NotificationDeliveryRepository deliveries,
    IOutbox outbox,
    IEnumerable<INotificationChannelSender> senders,
    NotificationEngineSettings settings,
    TimeProvider? clock = null)
{
    public async Task<NotificationAudience> AudienceAsync(
        IReadOnlyCollection<string> channels, IReadOnlyCollection<string> users, IReadOnlyCollection<string> roles, IReadOnlyCollection<string> addresses,
        CancellationToken cancellationToken)
    {
        var inApp = channels.Contains(NotificationChannelNames.InApp);
        var email = channels.Contains(NotificationChannelNames.Email);
        var sms = channels.Contains(NotificationChannelNames.Sms);
        var contacts = email || sms ? await directory.ResolveAsync(users, roles, addresses, cancellationToken) : [];
        var unreachable = contacts.Where(c => !(email && c.Email is not null) && !(sms && c.Phone is not null)).Select(c => c.Key);
        return new NotificationAudience(
            inApp ? users.Where(u => !NotificationDirectory.IsEmail(u) && !NotificationDirectory.IsPhone(u)).Distinct(StringComparer.OrdinalIgnoreCase).ToList() : [],
            inApp ? roles.Distinct(StringComparer.OrdinalIgnoreCase).ToList() : [],
            email ? contacts.Where(c => c.Email is not null).DistinctBy(c => c.Email!.ToLowerInvariant()).Take(settings.MaxRecipients).ToList() : [],
            sms ? contacts.Where(c => c.Phone is not null).DistinctBy(c => Digits(c.Phone!)).Take(settings.MaxRecipients).ToList() : [],
            unreachable.Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    public async Task<NotificationSendResult> SendAsync(NotificationSendRequest request, CancellationToken cancellationToken)
    {
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var audience = await AudienceAsync(request.Channels, request.Users, request.Roles, request.Addresses, cancellationToken);
        var shared = NotificationWording.For(request.Template, request.Values, request.Prefix);

        var inApp = audience.InAppUsers.Count + audience.InAppRoles.Count;
        if (inApp > 0)
        {
            await outbox.EnqueueAsync(PlatformNotifications.MessageType, $"{request.Key}:inapp", new NotificationEvent(
                $"{request.Key}:inapp", request.EventType, request.SourceModule, shared.Title, shared.Message, request.Severity, request.AssetId,
                request.Reference, request.Link, audience.InAppUsers, audience.InAppRoles, request.ClientId, now), cancellationToken);
        }

        int emails = 0, sms = 0, skipped = 0;
        foreach (var (channel, contacts) in new[] { (NotificationChannelNames.Email, audience.Email), (NotificationChannelNames.Sms, audience.Sms) })
        {
            var sender = senders.FirstOrDefault(s => s.Channel == channel);
            foreach (var contact in contacts)
            {
                var to = channel == NotificationChannelNames.Email ? contact.Email! : contact.Phone!;
                var key = $"{request.Key}:{channel.ToLowerInvariant()}:{(channel == NotificationChannelNames.Email ? to.ToLowerInvariant() : Digits(to))}";
                if (await deliveries.ExistsAsync(key, cancellationToken))
                {
                    continue;
                }

                // Filled per person, so a template can greet them by name.
                var values = new Dictionary<string, string>(request.Values, StringComparer.OrdinalIgnoreCase) { ["recipient.name"] = contact.Name ?? contact.Key };
                var wording = NotificationWording.For(request.Template, values, request.Prefix);
                var configured = sender is { Configured: true };
                var delivery = await deliveries.CreateAsync(new NotificationDelivery
                {
                    DedupKey = key, Channel = channel, To = to, Recipient = contact.Name ?? contact.Key,
                    Subject = channel == NotificationChannelNames.Email ? wording.EmailSubject : null,
                    Body = channel == NotificationChannelNames.Email ? wording.EmailBody : wording.SmsText,
                    Origin = request.Origin, EventId = request.EventId, EventType = request.EventType, SourceModule = request.SourceModule, Reference = request.Reference,
                    RuleId = request.RuleId, RuleName = request.RuleName, AlertId = request.AlertId, EscalationLevel = request.EscalationLevel,
                    TemplateCode = wording.TemplateCode, QueuedAt = now, Provider = sender?.Provider,
                    RetryDelaysMinutes = request.RetryDelaysMinutes is null ? null : [.. request.RetryDelaysMinutes],
                    Status = configured ? NotificationDeliveryStatus.Queued : NotificationDeliveryStatus.Skipped,
                    LastError = configured ? null : $"{channel} isn't set up.",
                    ClientId = request.ClientId, TenantId = request.TenantId, CreatedAt = now, CreatedBy = request.SourceModule
                }, cancellationToken);
                if (!configured)
                {
                    skipped++;
                    continue;
                }

                await QueueAsync(delivery, cancellationToken);
                if (channel == NotificationChannelNames.Email) emails++;
                else sms++;
            }
        }

        return new NotificationSendResult(inApp, emails, sms, skipped, audience.Unreachable);
    }

    public Task QueueAsync(NotificationDelivery delivery, CancellationToken cancellationToken) =>
        outbox.EnqueueAsync(NotificationDeliveryHandler.MessageType, $"ned:{delivery.Id}:{delivery.Retries}", new NotificationDeliveryMessage(delivery.Id), cancellationToken);

    /// <summary>
    /// Hands the retries due under their rule's retry policy to the outbox (one message per attempt, so a scan that runs
    /// twice queues it once). Returns how many were queued.
    /// </summary>
    public async Task<int> RetryDueAsync(CancellationToken cancellationToken)
    {
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var due = await deliveries.DueRetriesAsync(now, 500, cancellationToken);
        foreach (var delivery in due)
        {
            await outbox.EnqueueAsync(NotificationDeliveryHandler.MessageType, $"ned:{delivery.Id}:{delivery.Retries}:a{delivery.Attempts + 1}",
                new NotificationDeliveryMessage(delivery.Id), cancellationToken);
            await deliveries.ClearNextAttemptAsync(delivery.Id, delivery.NextAttemptAt!.Value, cancellationToken);
        }

        return due.Count;
    }

    private static string Digits(string phone) => new(phone.Where(c => char.IsDigit(c) || c == '+').ToArray());
}
