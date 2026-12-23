using A360.Domain.Notifications;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.NotificationEngine.EmailSms;

/// <summary>Send a message now: with a template (and data for its placeholders) or a subject and text written here.</summary>
public sealed record SendNotificationRequest(
    List<string>? Channels, string? TemplateCode, string? Subject, string? Text, Dictionary<string, string>? Data, List<string>? Users, List<string>? Roles,
    List<string>? Addresses, string? Severity, string? Reference, string? Link, string? SourceModule);

public sealed record TestChannelRequest(string? Channel, string? To);

public sealed record NotificationDeliveryResponse(
    string Id, string Channel, string To, string? Recipient, string? Subject, string Body, string Origin, string Status, int Attempts, int Retries,
    string? LastError, string? Provider, DateTime QueuedAt, DateTime? SentAt, string? EventId, string? EventType, string? SourceModule, string? Reference,
    string? RuleName, string? AlertId, int? EscalationLevel, string? TemplateCode, string Number, string? RuleId, DateTime? HoldUntil, DateTime? NextAttemptAt,
    bool Combined)
{
    public static NotificationDeliveryResponse From(NotificationDelivery d) => new(
        d.Id, d.Channel, d.To, d.Recipient, d.Subject, A360.SharedPlatform.Api.RbacSecurityEngine.Users.RbacLinks.Hide(d.Body), d.Origin, d.Status ?? NotificationDeliveryStatus.Queued, d.Attempts, d.Retries, d.LastError,
        d.Provider, d.QueuedAt, d.SentAt, d.EventId, d.EventType, d.SourceModule, d.Reference, d.RuleName, d.AlertId, d.EscalationLevel, d.TemplateCode,
        d.Number, d.RuleId, d.HoldUntil, d.NextAttemptAt, d.CombinedInto is not null);
}

/// <summary>
/// Email / SMS: the delivery log (every email and SMS and what became of it), sending a message directly, sending again,
/// and the state of the channels. Everything here needs the Shared Platform Services permission.
/// </summary>
public static class NotificationMessageEndpoints
{
    private const string EntityName = "NotificationMessage";

    public static void MapNotificationMessageEndpoints(this IEndpointRouteBuilder routes)
    {
        var messages = routes.MapGroup("/api/notification-engine/messages").WithTags("Notification Engine · Email / SMS");
        messages.MapGet("", SearchAsync).WithName("GetNotificationMessages");
        messages.MapGet("/summary", SummaryAsync).WithName("GetNotificationMessageSummary");
        messages.MapGet("/daily", DailyAsync).WithName("GetNotificationMessagesByDay");
        messages.MapGet("/{id}", GetAsync).WithName("GetNotificationMessage");
        messages.MapPost("/send", SendAsync).WithName("SendNotificationMessage");
        messages.MapPost("/{id}/retry", RetryAsync).WithName("RetryNotificationMessage");

        var channels = routes.MapGroup("/api/notification-engine/channels").WithTags("Notification Engine · Email / SMS");
        channels.MapGet("", ChannelsAsync).WithName("GetNotificationChannels");
        channels.MapPost("/test", TestAsync).WithName("TestNotificationChannel");
    }

    private static Task<IResult> SearchAsync(
        string? channel, string? status, string? origin, string? eventId, string? alertId, string? ruleId, string? sourceModule, string? search, DateTime? from,
        DateTime? to, int? limit, HttpContext context, NotificationDeliveryRepository deliveries, NotificationSender sender, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            await sender.SyncInAppAsync(cancellationToken);
            return Results.Ok((await deliveries.SearchAsync(new NotificationDeliveryQuery(caller.ClientId, channel, status, origin, eventId, alertId, ruleId, sourceModule,
                search, from?.ToUniversalTime(), to?.ToUniversalTime(), limit ?? 200), cancellationToken)).Select(NotificationDeliveryResponse.From));
        }, A360Actions.View);

    /// <summary>Reports tab: messages per day and channel over the last <c>days</c> (7, today included) in the reader's time zone, and by status.</summary>
    private static Task<IResult> DailyAsync(
        int? days, int? utcOffsetMinutes, HttpContext context, NotificationDeliveryRepository deliveries, NotificationSender sender, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            await sender.SyncInAppAsync(cancellationToken);
            var offset = Math.Clamp(utcOffsetMinutes ?? 0, -840, 840);
            var today = DateOnly.FromDateTime(DateTime.UtcNow.AddMinutes(offset));
            var dates = Enumerable.Range(0, Math.Clamp(days ?? 7, 1, 92)).Select(i => today.AddDays(-i)).Reverse().ToList();
            var since = dates[0].ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddMinutes(-offset);
            var counts = await deliveries.DailyAsync(caller.ClientId, since, offset, cancellationToken);
            return Results.Ok(new
            {
                Days = dates,
                Channels = NotificationChannelNames.All.ToDictionary(NotificationCatalog.ChannelLabel,
                    c => dates.Select(d => counts.Where(x => x.Channel == c && x.Day == d).Sum(x => x.Count)).ToList()),
                Statuses = NotificationDeliveryStatus.All.ToDictionary(s => s, s => counts.Where(x => x.Status == s).Sum(x => x.Count))
            });
        }, A360Actions.View);

    /// <summary>Counts by channel and status over the last <c>days</c> (7 by default).</summary>
    private static Task<IResult> SummaryAsync(
        int? days, HttpContext context, NotificationDeliveryRepository deliveries, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var since = DateTime.UtcNow.AddDays(-Math.Clamp(days ?? 7, 1, 365));
            var counts = await deliveries.CountsAsync(caller.ClientId, since, cancellationToken);
            return Results.Ok(new
            {
                Since = since,
                Channels = NotificationChannelNames.All.Select(channel => new
                {
                    Channel = channel,
                    Total = counts.Where(c => c.Channel == channel).Sum(c => c.Count),
                    ByStatus = NotificationDeliveryStatus.All.ToDictionary(s => s, s => counts.Where(c => c.Channel == channel && c.Status == s).Sum(c => c.Count))
                })
            });
        }, A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, NotificationDeliveryRepository deliveries, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await deliveries.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } delivery
                ? Results.Ok(NotificationDeliveryResponse.From(delivery))
                : Results.NotFound(), A360Actions.View);

    private static Task<IResult> SendAsync(
        SendNotificationRequest request, HttpContext context, NotificationSender sender, NotificationTemplateRepository templates,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var errors = new Dictionary<string, string[]>();
            var channels = (request.Channels ?? []).Select(NotificationChannelNames.Canonical).ToList();
            if (channels.Count == 0 || channels.Any(c => c is null)) errors["Channels"] = [$"Channels: one or more of {string.Join(", ", NotificationChannelNames.All)}"];
            if (NotificationText.CheckData(request.Data) is { Count: > 0 } dataErrors) errors["Data"] = [.. dataErrors];
            var users = Clean(request.Users);
            var roles = Clean(request.Roles);
            var addresses = Clean(request.Addresses);
            if (users.Count + roles.Count + addresses.Count == 0) errors["Users"] = ["Name at least one user, role or address"];
            if (addresses.Any(a => !NotificationDirectory.IsEmail(a) && !NotificationDirectory.IsPhone(a))) errors["Addresses"] = ["Addresses are email addresses or phone numbers"];
            NotificationTemplate? template = null;
            if (!string.IsNullOrWhiteSpace(request.TemplateCode))
            {
                template = await templates.GetByCodeAsync(request.TemplateCode, caller.ClientId, cancellationToken);
                if (template is null || !NotificationTemplateStatus.Usable(template.Status)) errors["TemplateCode"] = [$"There is no active template {request.TemplateCode.Trim()}"];
            }
            else if (string.IsNullOrWhiteSpace(request.Subject) || request.Subject.Length > 300)
            {
                errors["Subject"] = ["Give a template, or a subject (at most 300 characters)"];
            }

            if (request.Text?.Length > 10000) errors["Text"] = ["Text is at most 10000 characters"];
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            var severity = NotificationSeverities.All.FirstOrDefault(s => s.Equals(request.Severity?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? NotificationSeverities.Info;
            var values = new Dictionary<string, string>(request.Data ?? [], StringComparer.OrdinalIgnoreCase)
            {
                ["title"] = request.Subject?.Trim() ?? template?.Name ?? "", ["severity"] = severity, ["sourceModule"] = request.SourceModule?.Trim() ?? caller.Actor.Name
            };
            if (!string.IsNullOrWhiteSpace(request.Text)) values["message"] = request.Text.Trim();
            if (!string.IsNullOrWhiteSpace(request.Reference)) values["reference"] = request.Reference.Trim();
            if (!string.IsNullOrWhiteSpace(request.Link)) values["link"] = request.Link.Trim();

            // Idempotency-Key header: sending the same request again does nothing.
            var key = context.Request.Headers["Idempotency-Key"].FirstOrDefault() is { Length: > 0 and <= 100 } idempotencyKey
                ? $"msg:{caller.ClientId}:{idempotencyKey}"
                : $"msg:{Guid.NewGuid():N}";
            var result = await sender.SendAsync(new NotificationSendRequest(
                key, NotificationDeliveryOrigins.Direct, channels!, template, values, users, roles, addresses, "notification-engine.direct-message",
                values["sourceModule"], severity, request.Reference?.Trim(), null, request.Link?.Trim(), null, caller.ClientId, caller.TenantId), cancellationToken);
            await eventLogger.LogAsync(EntityName, key, $"{values["title"]} ({string.Join(", ", channels)})", "Sent", cancellationToken);
            return Results.Ok(result);
        }, A360Actions.Create);

    private static Task<IResult> RetryAsync(
        string id, HttpContext context, NotificationDeliveryRepository deliveries, NotificationSender sender, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await deliveries.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } delivery)
            {
                return Results.NotFound();
            }

            if (delivery.CombinedInto is { } leadId && await deliveries.GetByIdAsync(leadId, cancellationToken) is { } lead)
            {
                delivery = lead;  // it went out inside that message: that one is sent again
            }

            if (delivery.Status is NotificationDeliveryStatus.Failed or NotificationDeliveryStatus.Skipped or NotificationDeliveryStatus.Held
                && await sender.BlockedAsync(delivery, cancellationToken) is { } blocked)
            {
                return Results.Conflict(new { message = blocked });
            }

            if (delivery.Status == NotificationDeliveryStatus.Held)
            {
                // Waiting for a batch, the digest or the end of quiet hours: sent now instead.
                if (!await sender.ReleaseAsync([delivery], cancellationToken)) return Results.Conflict(new { message = "It was sent meanwhile; reload the log." });
            }
            else
            {
                if (!await deliveries.RequeueAsync(delivery.Id, cancellationToken))
                {
                    return Results.Conflict(new { message = $"Only failed, skipped or waiting messages can be sent again; this one is {delivery.Status?.ToLowerInvariant()}." });
                }

                delivery = (await deliveries.GetByIdAsync(delivery.Id, cancellationToken))!;
                await sender.QueueAsync(delivery, cancellationToken);
            }

            await eventLogger.LogAsync(EntityName, delivery.Id, $"{delivery.Channel} to {delivery.To}", "Retried", cancellationToken);
            return Results.Ok(NotificationDeliveryResponse.From(delivery));
        }, A360Actions.Edit);

    private static Task<IResult> ChannelsAsync(
        HttpContext context, IEnumerable<INotificationChannelSender> senders, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, _ => Task.FromResult(Results.Ok(
            new[] { new { Channel = NotificationChannelNames.InApp, Configured = true, Provider = "Notifications module" } }
                .Concat(senders.Select(s => new { s.Channel, s.Configured, s.Provider })))), A360Actions.View);

    /// <summary>
    /// Sends a test email / SMS to an address straight away (not queued) and says whether it worked. Without an address the
    /// test goes to the caller like any other message, on any channel, and shows in the delivery log.
    /// </summary>
    private static Task<IResult> TestAsync(
        TestChannelRequest request, HttpContext context, IEnumerable<INotificationChannelSender> senders, NotificationTester tester, NotificationChannelRules rules, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var channel = NotificationCatalog.Channel(request.Channel);
            if (channel is not null && string.IsNullOrWhiteSpace(request.To))
            {
                var result = await tester.SendAsync("Asset360 test message", [channel], null, caller, cancellationToken);
                var sent = result.InAppRecipients + result.Emails + result.Sms > 0;
                return Results.Ok(new { Sent = sent, Error = sent ? null : result.Unreachable.Count > 0 || result.Skipped == 0
                    ? $"There is no {(channel == NotificationChannelNames.Sms ? "phone number" : "email address")} for you in User Management." : (string?)NotificationTester.Text(result) });
            }

            var sender = senders.FirstOrDefault(s => s.Channel == channel);
            var to = request.To?.Trim();
            if (sender is null || string.IsNullOrWhiteSpace(to)
                || (channel == NotificationChannelNames.Email ? !NotificationDirectory.IsEmail(to) : !NotificationDirectory.IsPhone(to)))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["To"] = ["Channel Email with an email address, or Sms with a phone number"] });
            }

            if (!sender.Configured)
            {
                return Results.Ok(new { Sent = false, Error = $"{channel} isn't set up." });
            }

            var setup = await rules.InForceAsync(caller.ClientId, cancellationToken);
            try
            {
                await sender.SendAsync(new NotificationDelivery
                {
                    SenderName = channel == NotificationChannelNames.Email ? setup.SenderName : null,
                    SenderAddress = channel == NotificationChannelNames.Email ? setup.SenderAddress : setup.SmsSenderId,
                    Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(), Channel = channel!, To = to, Subject = "Asset360 test message",
                    Body = channel == NotificationChannelNames.Email
                        ? $"<p>This is a test email from Asset360 Notification Engine, sent by {System.Net.WebUtility.HtmlEncode(caller.Actor.Name)}.</p>"
                        : "Asset360 test SMS from Notification Engine."
                }, cancellationToken);
                return Results.Ok(new { Sent = true, Error = (string?)null });
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return Results.Ok(new { Sent = false, Error = exception.Message });
            }
        }, A360Actions.Edit);

    private static List<string> Clean(List<string>? values) =>
        (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
