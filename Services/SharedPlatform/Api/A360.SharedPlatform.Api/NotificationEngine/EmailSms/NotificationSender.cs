using A360.Domain.Notifications;
using A360.Repository.Outbox;
using A360.Repository.Transactions;
using MongoDB.Driver;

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
    IReadOnlyList<int>? RetryDelaysMinutes = null,
    string? Execution = null);

/// <param name="Unreachable">People with no address for a chosen channel.</param>
public sealed record NotificationSendResult(int InAppRecipients, int Emails, int Sms, int Skipped, IReadOnlyList<string> Unreachable);

/// <summary>A plan of who gets what, before anything is sent (for dry runs and previews).</summary>
public sealed record NotificationAudience(
    IReadOnlyList<string> InAppUsers, IReadOnlyList<string> InAppRoles, IReadOnlyList<NotificationContact> Email, IReadOnlyList<NotificationContact> Sms,
    IReadOnlyList<string> Unreachable);

/// <summary>
/// Email / SMS: turns a send request into deliveries, one per address and channel, queued in the outbox and sent with
/// retries by <see cref="NotificationDeliveryHandler"/>; in-app notifications go to the Notifications module's inbox.
/// Channels that aren't set up or are switched off, and SMS over the day's limit, are recorded as skipped (and can be sent
/// again from the log). Messages of a batch or daily rule, and in-app ones in quiet hours, are held and released later.
/// </summary>
public sealed class NotificationSender(
    IMongoClient client,
    NotificationDirectory directory,
    NotificationDeliveryRepository deliveries,
    IOutbox outbox,
    IEnumerable<INotificationChannelSender> senders,
    NotificationEngineSettings settings,
    NotificationChannelRules channelRules,
    TimeProvider? clock = null)
{
    private const int MaxCombined = 50;

    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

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
        var now = Now();
        var setup = await channelRules.InForceAsync(request.ClientId, cancellationToken);
        var zone = await channelRules.ZoneAsync(request.ClientId, cancellationToken);
        var audience = await AudienceAsync(request.Channels, request.Users, request.Roles, request.Addresses, cancellationToken);
        var shared = NotificationWording.For(request.Template, request.Values, request.Prefix);

        int emails = 0, sms = 0, skipped = 0;
        var inApp = audience.InAppUsers.Count + audience.InAppRoles.Count;
        if (inApp > 0)
        {
            var (until, reason) = NotificationChannelRules.Hold(request.Execution, NotificationChannelNames.InApp, request.Origin, request.Severity, setup, zone, now);
            DateTime? expires = setup.RetentionDays is { } days ? now.AddDays(days) : null;
            var outboxId = $"{request.Key}:inapp";
            if (setup.InAppEnabled && until is null)
            {
                await outbox.EnqueueAsync(PlatformNotifications.MessageType, outboxId, new NotificationEvent(
                    outboxId, request.EventType, request.SourceModule, shared.Title, shared.Message, request.Severity, request.AssetId,
                    request.Reference, request.Link, audience.InAppUsers, audience.InAppRoles, request.ClientId, now) { ExpiresAt = expires }, cancellationToken);
            }

            // One line of the log per person or role.
            foreach (var (type, to) in audience.InAppUsers.Select(u => ("User", u)).Concat(audience.InAppRoles.Select(r => ("Role", r))))
            {
                var key = $"{outboxId}:{type.ToLowerInvariant()}:{to.ToLowerInvariant()}";
                if (await deliveries.ExistsAsync(key, cancellationToken)) continue;
                var row = New(request, key, NotificationChannelNames.InApp, to, to, shared.Title, shared.Message ?? "", shared.TemplateCode, now);
                row.RecipientType = type;
                row.ExpiresAt = expires;
                row.Provider = "Notifications module";
                if (!setup.InAppEnabled) Skip(row, NotificationChannelRules.DisabledText(NotificationChannelNames.InApp));
                else if (until is not null) Hold(row, until.Value, reason!);
                else row.OutboxId = outboxId;
                await deliveries.CreateAsync(row, cancellationToken);
            }

            if (!setup.InAppEnabled)
            {
                skipped += inApp;
                inApp = 0;
            }
        }

        long? smsToday = null;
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
                var isEmail = channel == NotificationChannelNames.Email;
                var delivery = New(request, key, channel, to, contact.Name ?? contact.Key, isEmail ? wording.EmailSubject : null, isEmail ? wording.EmailBody : wording.SmsText,
                    wording.TemplateCode, now);
                delivery.Provider = sender?.Provider;
                delivery.RetryDelaysMinutes = request.RetryDelaysMinutes is null ? null : [.. request.RetryDelaysMinutes];
                delivery.SenderName = isEmail ? setup.SenderName : null;
                delivery.SenderAddress = isEmail ? setup.SenderAddress : setup.SmsSenderId;
                if (sender is not { Configured: true }) Skip(delivery, $"{channel} isn't set up.");
                else if (!NotificationChannelRules.Enabled(setup, channel)) Skip(delivery, NotificationChannelRules.DisabledText(channel));
                else if (!isEmail && setup.SmsDailyLimit is { } limit)
                {
                    smsToday ??= await deliveries.CountSmsAsync(request.ClientId, DayStart(now, zone), cancellationToken);
                    if (smsToday >= limit) Skip(delivery, $"The daily limit of {limit} SMS was reached.");
                    else smsToday++;
                }

                if (delivery.Status == NotificationDeliveryStatus.Queued
                    && NotificationChannelRules.Hold(request.Execution, channel, request.Origin, request.Severity, setup, zone, now) is { Until: { } until, Reason: { } reason })
                {
                    Hold(delivery, until, reason);
                }

                delivery = await deliveries.CreateAsync(delivery, cancellationToken);
                if (delivery.Status == NotificationDeliveryStatus.Skipped)
                {
                    skipped++;
                    continue;
                }

                if (delivery.Status == NotificationDeliveryStatus.Queued) await QueueAsync(delivery, cancellationToken);
                if (channel == NotificationChannelNames.Email) emails++;
                else sms++;
            }
        }

        return new NotificationSendResult(inApp, emails, sms, skipped, audience.Unreachable);
    }

    private static NotificationDelivery New(
        NotificationSendRequest request, string key, string channel, string to, string recipient, string? subject, string body, string? templateCode, DateTime now) => new()
    {
        DedupKey = key, Channel = channel, To = to, Recipient = recipient, Subject = subject, Body = body, Origin = request.Origin, EventId = request.EventId,
        EventType = request.EventType, SourceModule = request.SourceModule, Reference = request.Reference, Severity = request.Severity, AssetId = request.AssetId,
        Link = request.Link, RuleId = request.RuleId, RuleName = request.RuleName, AlertId = request.AlertId, EscalationLevel = request.EscalationLevel,
        TemplateCode = templateCode, QueuedAt = now, Status = NotificationDeliveryStatus.Queued, ClientId = request.ClientId, TenantId = request.TenantId, CreatedAt = now,
        CreatedBy = request.SourceModule
    };

    private static void Skip(NotificationDelivery delivery, string reason)
    {
        delivery.Status = NotificationDeliveryStatus.Skipped;
        delivery.LastError = reason;
        delivery.HoldUntil = null;
    }

    private static void Hold(NotificationDelivery delivery, DateTime until, string reason)
    {
        delivery.Status = NotificationDeliveryStatus.Held;
        delivery.LastError = reason;
        delivery.HoldUntil = until;
    }

    private static DateTime DayStart(DateTime now, TimeZoneInfo zone) => NotificationChannelRules.ToUtc(NotificationChannelRules.Local(now, zone).Date, zone);

    private static string OutboxIdOf(NotificationDelivery delivery) => $"ned:{delivery.Id}:{delivery.Retries}";

    /// <summary>Hands a delivery to the outbox: an email / SMS to its channel, an in-app notification to the Notifications module.</summary>
    public async Task QueueAsync(NotificationDelivery delivery, CancellationToken cancellationToken)
    {
        var outboxId = OutboxIdOf(delivery);
        if (delivery.Channel != NotificationChannelNames.InApp)
        {
            await outbox.EnqueueAsync(NotificationDeliveryHandler.MessageType, outboxId, new NotificationDeliveryMessage(delivery.Id), cancellationToken);
            return;
        }

        // The same event id as the first time, so a person who did get it isn't told twice.
        var eventId = delivery.DedupKey[..(delivery.DedupKey.IndexOf(":inapp:", StringComparison.Ordinal) + ":inapp".Length)];
        var user = delivery.RecipientType != "Role";
        await outbox.EnqueueAsync(PlatformNotifications.MessageType, outboxId, new NotificationEvent(
            eventId, delivery.EventType ?? "notification-engine.message", delivery.SourceModule ?? "Notification Engine", delivery.Subject ?? "",
            string.IsNullOrEmpty(delivery.Body) ? null : delivery.Body, delivery.Severity ?? NotificationSeverities.Info, delivery.AssetId, delivery.Reference, delivery.Link,
            user ? [delivery.To] : [], user ? [] : [delivery.To], delivery.ClientId, Now()) { ExpiresAt = delivery.ExpiresAt }, cancellationToken);
        if (delivery.OutboxId != outboxId)
        {
            await deliveries.SetOutboxIdAsync(delivery.Id, outboxId, cancellationToken);
            delivery.OutboxId = outboxId;
        }
    }

    /// <summary>Why a delivery can't go out again now (channel off or not set up, SMS limit reached); null when it can.</summary>
    public async Task<string?> BlockedAsync(NotificationDelivery delivery, CancellationToken cancellationToken)
    {
        var setup = await channelRules.InForceAsync(delivery.ClientId, cancellationToken);
        if (!NotificationChannelRules.Enabled(setup, delivery.Channel)) return NotificationChannelRules.DisabledText(delivery.Channel);
        if (delivery.Channel == NotificationChannelNames.InApp) return null;
        if (senders.FirstOrDefault(s => s.Channel == delivery.Channel) is not { Configured: true }) return $"{delivery.Channel} isn't set up.";
        if (delivery.Channel != NotificationChannelNames.Sms || setup.SmsDailyLimit is not { } limit || delivery.Status != NotificationDeliveryStatus.Skipped) return null;
        var zone = await channelRules.ZoneAsync(delivery.ClientId, cancellationToken);
        return await deliveries.CountSmsAsync(delivery.ClientId, DayStart(Now(), zone), cancellationToken) >= limit ? $"The daily limit of {limit} SMS was reached." : null;
    }

    /// <summary>
    /// Sends the held messages whose time has come. What one rule has for one address goes as one email / SMS; in-app
    /// notifications stay separate, each with its own link. Returns how many messages went to the outbox.
    /// </summary>
    public async Task<int> ReleaseDueAsync(CancellationToken cancellationToken)
    {
        var due = await deliveries.DueHeldAsync(Now(), 1000, cancellationToken);
        var sent = 0;
        foreach (var group in due.GroupBy(d => d.Channel == NotificationChannelNames.InApp || d.RuleId is null
                     ? d.Id : $"{d.ClientId}|{d.RuleId}|{d.Channel}|{d.To.ToLowerInvariant()}"))
        {
            foreach (var part in group.Chunk(MaxCombined))
            {
                if (await ReleaseAsync(part, cancellationToken)) sent++;
            }
        }

        return sent;
    }

    /// <summary>Sends held messages now, as one; false when they were released meanwhile or can't go out.</summary>
    public async Task<bool> ReleaseAsync(IReadOnlyList<NotificationDelivery> held, CancellationToken cancellationToken)
    {
        var lead = held[0];
        if (await BlockedAsync(lead, cancellationToken) is { } blocked)
        {
            foreach (var delivery in held)
            {
                Skip(delivery, blocked);
                await deliveries.ReleaseAsync(delivery, cancellationToken);
            }

            return false;
        }

        if (held.Count > 1)
        {
            var title = $"{lead.RuleName}: {held.Count} notifications";
            lead.Body = lead.Channel == NotificationChannelNames.Email
                ? string.Join("<hr>", held.Select(d => $"<h3>{System.Net.WebUtility.HtmlEncode(d.Subject)}</h3>{d.Body}"))
                : $"{title}\n{string.Join("\n", held.Select(d => "- " + d.Body))}";
            if (lead.Channel == NotificationChannelNames.Email) lead.Subject = title;
            else if (lead.Body.Length > 1000) lead.Body = lead.Body[..997] + "...";
        }

        foreach (var delivery in held)
        {
            delivery.Status = NotificationDeliveryStatus.Queued;
            delivery.LastError = null;
            delivery.HoldUntil = null;
            delivery.CombinedInto = delivery == lead ? null : lead.Id;
            delivery.OutboxId = delivery.Channel == NotificationChannelNames.InApp ? OutboxIdOf(delivery) : null;
        }

        try
        {
            await MongoTransactions.RunAsync(client, async token =>
            {
                foreach (var delivery in held)
                {
                    if (!await deliveries.ReleaseAsync(delivery, token)) throw new AlreadyReleasedException();
                }

                await QueueAsync(lead, token);
            }, cancellationToken);
            return true;
        }
        catch (AlreadyReleasedException)
        {
            return false;
        }
    }

    /// <summary>Notes on in-app deliveries what became of their outbox message (delivered to the inbox, being retried, given up).</summary>
    public async Task<int> SyncInAppAsync(CancellationToken cancellationToken)
    {
        var underWay = await deliveries.InAppUnderWayAsync(1000, cancellationToken);
        var ids = underWay.Select(d => d.OutboxId!).Distinct().ToList();
        var marked = 0;
        foreach (var message in await deliveries.OutboxMessagesAsync(ids, cancellationToken))
        {
            var status = message.Status switch
            {
                OutboxStatus.Done => NotificationDeliveryStatus.Sent,
                OutboxStatus.Failed => NotificationDeliveryStatus.Failed,
                _ => message.LastError is null ? null : NotificationDeliveryStatus.Retrying
            };
            if (status is null) continue;
            await deliveries.MarkInAppAsync(message.Id, status, message.Attempts, message.LastError, status == NotificationDeliveryStatus.Sent ? message.ProcessedAt : null, cancellationToken);
            marked++;
        }

        return marked;
    }

    private sealed class AlreadyReleasedException : Exception;

    /// <summary>
    /// Hands the retries due under their rule's retry policy to the outbox (one message per attempt, so a scan that runs
    /// twice queues it once). Returns how many were queued.
    /// </summary>
    public async Task<int> RetryDueAsync(CancellationToken cancellationToken)
    {
        var due = await deliveries.DueRetriesAsync(Now(), 500, cancellationToken);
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
