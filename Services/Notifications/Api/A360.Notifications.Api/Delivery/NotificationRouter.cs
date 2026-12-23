using System.Net;
using A360.Domain.Notifications;
using A360.Email;
using A360.Notifications.Domain.Entities;
using A360.Notifications.Repository.Repositories;
using A360.Repository.Outbox;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Notifications.Api.Delivery;

public sealed class NotificationSettings
{
    public const string SectionName = "Notifications";

    /// <summary>Told when an event names no one and no rule matches it.</summary>
    public List<string> DefaultRoles { get; set; } = ["Administrator"];

    /// <summary>People an event names directly also get an email (when email is set up).</summary>
    public bool EmailNamedRecipients { get; set; } = true;

    /// <summary>Front-end address, to turn notification links into full links in emails.</summary>
    public string? AppBaseUrl { get; set; }
}

public sealed record NotificationEmail(string To, string Subject, string HtmlBody);

public sealed record DispatchResult(int InApp, int Emails);

/// <summary>
/// Turns an event into notifications: in-app ones for the named users / roles and those the rules add, and emails
/// queued in the outbox (sent with retries). Safe to run again for the same event: nothing is duplicated.
/// </summary>
public sealed class NotificationRouter(
    INotificationRepository notifications,
    INotificationRuleRepository rules,
    IOutbox outbox,
    IMongoDatabase database,
    NotificationSettings settings)
{
    public const string EmailMessageType = "notifications.email";

    public async Task<DispatchResult> DispatchAsync(NotificationEvent notificationEvent, CancellationToken cancellationToken)
    {
        var inApp = new HashSet<(string Type, string Recipient)>(new RecipientComparer());
        var emailUsers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var emailRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var user in Clean(notificationEvent.RecipientUsers))
        {
            inApp.Add((NotificationRecipientTypes.User, user));
            if (settings.EmailNamedRecipients) emailUsers.Add(user);
        }

        foreach (var role in Clean(notificationEvent.RecipientRoles))
        {
            inApp.Add((NotificationRecipientTypes.Role, role));
        }

        var matched = (await rules.GetAllActiveAsync(cancellationToken)).Where(rule => NotificationRuleRepository.Matches(rule, notificationEvent)).ToList();
        foreach (var rule in matched)
        {
            var toInbox = rule.Channels.Contains(NotificationChannels.InApp, StringComparer.OrdinalIgnoreCase);
            var toEmail = rule.Channels.Contains(NotificationChannels.Email, StringComparer.OrdinalIgnoreCase);
            foreach (var role in Clean(rule.RecipientRoles))
            {
                if (toInbox) inApp.Add((NotificationRecipientTypes.Role, role));
                if (toEmail) emailRoles.Add(role);
            }

            foreach (var user in Clean(rule.RecipientUsers))
            {
                if (toInbox) inApp.Add((NotificationRecipientTypes.User, user));
                if (toEmail) emailUsers.Add(user);
            }
        }

        if (inApp.Count == 0 && emailUsers.Count == 0 && emailRoles.Count == 0)
        {
            foreach (var role in Clean(settings.DefaultRoles))
            {
                inApp.Add((NotificationRecipientTypes.Role, role));
            }
        }

        var added = 0;
        foreach (var (type, recipient) in inApp)
        {
            if (await notifications.AddAsync(new Notification
                {
                    NotificationKey = $"{notificationEvent.EventId}:{type}:{recipient}".ToLowerInvariant(),
                    EventId = notificationEvent.EventId,
                    EventType = notificationEvent.EventType,
                    SourceModule = notificationEvent.SourceModule,
                    Title = notificationEvent.Title,
                    Message = notificationEvent.Message,
                    Severity = NotificationSeverities.All.FirstOrDefault(s => s.Equals(notificationEvent.Severity, StringComparison.OrdinalIgnoreCase))
                               ?? NotificationSeverities.Info,
                    AssetId = notificationEvent.AssetId,
                    Reference = notificationEvent.Reference,
                    Link = notificationEvent.Link,
                    RecipientType = type,
                    Recipient = recipient,
                    OccurredAt = notificationEvent.OccurredAt == default ? DateTime.UtcNow : notificationEvent.OccurredAt,
                    ExpiresAt = notificationEvent.ExpiresAt,
                    ClientId = notificationEvent.ClientId,
                    Status = "Active",
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = notificationEvent.SourceModule
                }, cancellationToken))
            {
                added++;
            }
        }

        var emails = 0;
        foreach (var address in await EmailAddressesAsync(emailUsers, emailRoles, cancellationToken))
        {
            await outbox.EnqueueAsync(EmailMessageType, $"{notificationEvent.EventId}:email:{address.ToLowerInvariant()}",
                new NotificationEmail(address, $"[{notificationEvent.Severity}] {notificationEvent.Title}", Body(notificationEvent)), cancellationToken);
            emails++;
        }

        return new DispatchResult(added, emails);
    }

    /// <summary>E-mail addresses of active users (User Management) matching the user ids / names / emails or holding the roles.</summary>
    private async Task<IReadOnlyList<string>> EmailAddressesAsync(
        IReadOnlyCollection<string> users, IReadOnlyCollection<string> roles, CancellationToken cancellationToken)
    {
        if (users.Count == 0 && roles.Count == 0)
        {
            return [];
        }

        var filter = Builders<BsonDocument>.Filter;
        var userList = new BsonArray(users);
        var roleList = new BsonArray(roles);
        var who = filter.In("user_id", userList) | filter.In("username", userList) | filter.In("email", userList) | filter.In("login_account_id", userList)
                  | filter.In("primary_role", roleList) | filter.In("secondary_roles", roleList);
        var documents = await database.GetCollection<BsonDocument>("user_management_users")
            .Find(filter.Ne("is_deleted", true) & filter.Nin("status", new BsonArray { "Suspended", "Inactive" }) & who,
                new FindOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) })
            .Project(Builders<BsonDocument>.Projection.Include("email"))
            .ToListAsync(cancellationToken);
        var addresses = documents
            .Select(document => document.TryGetValue("email", out var email) && email.IsString ? email.AsString.Trim() : null)
            .OfType<string>().Where(email => email.Contains('@'));
        // A named recipient may already be an address.
        return addresses.Concat(users.Where(user => user.Contains('@'))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private string Body(NotificationEvent e)
    {
        var link = e.Link is null ? null : (Uri.TryCreate(e.Link, UriKind.Absolute, out _) || string.IsNullOrWhiteSpace(settings.AppBaseUrl)
            ? e.Link
            : $"{settings.AppBaseUrl!.TrimEnd('/')}/{e.Link.TrimStart('/')}");
        return $"""
            <p><strong>{WebUtility.HtmlEncode(e.Title)}</strong></p>
            {(e.Message is null ? "" : $"<p>{WebUtility.HtmlEncode(e.Message)}</p>")}
            <p>{WebUtility.HtmlEncode(e.SourceModule)} · {WebUtility.HtmlEncode(e.Severity)}{(e.Reference is null ? "" : $" · {WebUtility.HtmlEncode(e.Reference)}")}</p>
            {(link is null ? "" : $"<p><a href=\"{WebUtility.HtmlEncode(link)}\">Open in Asset360</a></p>")}
            """;
    }

    private static IEnumerable<string> Clean(IEnumerable<string>? values) =>
        (values ?? []).Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value.Trim());

    private sealed class RecipientComparer : IEqualityComparer<(string Type, string Recipient)>
    {
        public bool Equals((string Type, string Recipient) x, (string Type, string Recipient) y) =>
            x.Type == y.Type && string.Equals(x.Recipient, y.Recipient, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string Type, string Recipient) value) =>
            HashCode.Combine(value.Type, value.Recipient.ToLowerInvariant());
    }
}

/// <summary>Sends a queued notification email (only registered when SMTP is set up; otherwise emails wait in the outbox).</summary>
public sealed class NotificationEmailHandler(IServiceScopeFactory scopes) : IOutboxHandler
{
    public string Type => NotificationRouter.EmailMessageType;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var email = message.PayloadAs<NotificationEmail>();
        using var scope = scopes.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IEmailService>().SendEmailAsync(email.To, email.Subject, email.HtmlBody, cancellationToken, isHtml: true);
    }
}
