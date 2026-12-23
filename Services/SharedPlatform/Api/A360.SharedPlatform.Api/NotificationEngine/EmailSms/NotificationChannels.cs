using A360.Email;
using A360.Repository.Outbox;

namespace A360.SharedPlatform.Api.NotificationEngine.EmailSms;

/// <summary>Sends one email or SMS through a provider. Throw to have it retried.</summary>
public interface INotificationChannelSender
{
    /// <summary>Email or Sms.</summary>
    string Channel { get; }

    /// <summary>The provider is set up; otherwise deliveries are recorded as skipped.</summary>
    bool Configured { get; }

    string Provider { get; }

    Task SendAsync(NotificationDelivery delivery, CancellationToken cancellationToken);
}

/// <summary>Email through SMTP (the "Smtp" settings section; email is off while it is incomplete).</summary>
public sealed class SmtpEmailSender(IServiceScopeFactory scopes, SmtpSettings? smtp = null) : INotificationChannelSender
{
    public string Channel => NotificationChannelNames.Email;
    public bool Configured => smtp is not null;
    public string Provider => "SMTP";

    public async Task SendAsync(NotificationDelivery delivery, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        // The client's own sender name / address (Channels & Settings); the mail server and its sign-in stay the configured ones.
        var service = smtp is null || (delivery.SenderName is null && delivery.SenderAddress is null)
            ? scope.ServiceProvider.GetRequiredService<IEmailService>()
            : new EmailService(new SmtpSettings
            {
                Host = smtp.Host, Port = smtp.Port, Username = smtp.Username, Password = smtp.Password,
                FromAddress = delivery.SenderAddress ?? smtp.FromAddress, FromName = delivery.SenderName ?? smtp.FromName
            });
        await service
            .SendEmailAsync(delivery.To, delivery.Subject ?? "", delivery.Body, cancellationToken, isHtml: true);
    }

    /// <summary>The "Smtp" section when complete; null (email off) otherwise.</summary>
    public static SmtpSettings? Read(IConfiguration configuration)
    {
        var section = configuration.GetSection(SmtpSettings.SectionName);
        var settings = new SmtpSettings
        {
            Host = section["Host"] ?? string.Empty,
            Port = int.TryParse(section["Port"], out var port) ? port : 0,
            Username = section["Username"] ?? string.Empty,
            Password = section["Password"] ?? string.Empty,
            FromAddress = section["FromAddress"] ?? string.Empty,
            FromName = section["FromName"] ?? "Asset360"
        };
        try
        {
            settings.Validate();
            return settings;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}

/// <summary>SMS through the gateway in <see cref="NotificationSmsSettings"/> (Http), or only to the log (Log).</summary>
public sealed class SmsGatewaySender(IHttpClientFactory httpClientFactory, NotificationEngineSettings settings, ILogger<SmsGatewaySender> logger)
    : INotificationChannelSender
{
    public const string ClientName = "NotificationEngine.Sms";

    public string Channel => NotificationChannelNames.Sms;

    public bool Configured => settings.Sms.Provider.Equals(NotificationSmsSettings.Log, StringComparison.OrdinalIgnoreCase)
                              || (settings.Sms.Provider.Equals(NotificationSmsSettings.Http, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(settings.Sms.Url));

    public string Provider => settings.Sms.Provider;

    public async Task SendAsync(NotificationDelivery delivery, CancellationToken cancellationToken)
    {
        if (settings.Sms.Provider.Equals(NotificationSmsSettings.Log, StringComparison.OrdinalIgnoreCase))
        {
            logger.LogInformation("SMS to {To}: {Text}", delivery.To, delivery.Body);
            return;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, settings.Sms.Url)
        {
            Content = JsonContent.Create(new { to = delivery.To, from = delivery.SenderAddress ?? settings.Sms.From, text = delivery.Body })
        };
        if (!string.IsNullOrWhiteSpace(settings.Sms.ApiKey))
        {
            request.Headers.TryAddWithoutValidation(settings.Sms.ApiKeyHeader, settings.Sms.ApiKey);
        }

        request.Headers.TryAddWithoutValidation("Idempotency-Key", delivery.Id);
        using var response = await httpClientFactory.CreateClient(ClientName).SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"The SMS gateway answered {(int)response.StatusCode} {response.ReasonPhrase}", null, response.StatusCode);
        }
    }
}

/// <summary>Sends a queued email / SMS and records the outcome on its delivery; a failure is retried by the outbox.</summary>
public sealed class NotificationDeliveryHandler(IServiceScopeFactory scopes, IEnumerable<INotificationChannelSender> senders, OutboxSettings outboxSettings)
    : IOutboxHandler
{
    public const string MessageType = "notification-engine.delivery";

    public string Type => MessageType;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var deliveryId = message.PayloadAs<NotificationDeliveryMessage>().DeliveryId;
        using var scope = scopes.CreateScope();
        var deliveries = scope.ServiceProvider.GetRequiredService<NotificationDeliveryRepository>();
        await DeliverAsync(deliveryId, message.Attempts, deliveries, senders, outboxSettings.MaxAttempts, cancellationToken);
    }

    /// <param name="attempt">1 for the first try.</param>
    public static async Task DeliverAsync(
        string deliveryId, int attempt, NotificationDeliveryRepository deliveries, IEnumerable<INotificationChannelSender> senders, int maxAttempts,
        CancellationToken cancellationToken, TimeProvider? clock = null)
    {
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var delivery = await deliveries.GetByIdAsync(deliveryId, cancellationToken);
        if (delivery is null || delivery.Status is NotificationDeliveryStatus.Sent or NotificationDeliveryStatus.Skipped)
        {
            return;
        }

        var sender = senders.FirstOrDefault(s => s.Channel == delivery.Channel);
        if (sender is not { Configured: true })
        {
            await deliveries.MarkAsync(delivery.Id, NotificationDeliveryStatus.Skipped, attempt, $"{delivery.Channel} isn't set up.", null, null, cancellationToken);
            return;
        }

        // Under a rule's retry policy the delivery counts its own attempts and waits as the policy says (see NotificationSender.RetryDueAsync).
        var policy = delivery.RetryDelaysMinutes;
        if (policy is not null)
        {
            attempt = delivery.Attempts + 1;
        }

        try
        {
            await sender.SendAsync(delivery, cancellationToken);
            await deliveries.MarkAsync(delivery.Id, NotificationDeliveryStatus.Sent, attempt, null, now, sender.Provider, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException && policy is not null)
        {
            DateTime? next = attempt <= policy.Count ? now.AddMinutes(Math.Max(0, policy[attempt - 1])) : null;
            await deliveries.ScheduleRetryAsync(delivery.Id, attempt, exception.Message, next, sender.Provider, CancellationToken.None);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var status = attempt >= Math.Max(1, maxAttempts) ? NotificationDeliveryStatus.Failed : NotificationDeliveryStatus.Retrying;
            await deliveries.MarkAsync(delivery.Id, status, attempt, exception.Message, null, sender.Provider, CancellationToken.None);
            throw;
        }
    }
}

public sealed record NotificationDeliveryMessage(string DeliveryId);
