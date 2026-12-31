using A360.AuditCompliance.Domain.AssetAudit;
using A360.AuditCompliance.Repository.AssetAudit;
using A360.Domain.Notifications;
using A360.Repository.Outbox;

namespace A360.AuditCompliance.Api.AssetAudit.Shared;

/// <summary>Queues notifications for the Notifications service; the outbox retries them and never sends one twice.</summary>
public sealed class AuditNotifier(IOutbox outbox, RegisterSource source, AuditCampaignRepository campaigns, AssetAuditSettingsRepository settings, TimeProvider clock)
{
    public const string MessageType = "notifications.event";
    public const string CampaignDue = "audit-compliance.campaign-due";
    public const string VariancesApproved = "audit-compliance.variances-approved";
    private const string Module = "Audit & Compliance";

    /// <summary>One message per person with approved variances on assets assigned to them.</summary>
    public async Task VariancesApprovedAsync(AuditCampaign campaign, IEnumerable<CampaignAsset> approved, CancellationToken cancellationToken)
    {
        foreach (var group in approved.Where(a => a.AssignedToUserId is not null).GroupBy(a => a.AssignedToUserId!, StringComparer.OrdinalIgnoreCase))
        {
            var rows = group.ToList();
            var list = string.Join(", ", rows.Take(5).Select(a => $"{a.AssetTag ?? a.RegistrationId} ({ApprovalRules.TypeOf(a)})")) + (rows.Count > 5 ? $" and {rows.Count - 5} more" : "");
            await SendAsync($"audit-variances:{campaign.Id}:{group.Key}".ToLowerInvariant(), VariancesApproved, $"Audit {campaign.Code}: {AuditText.Count(rows.Count, "variance")} approved on your assets",
                list, NotificationSeverities.Medium, campaign, "/audit-compliance/asset-audit/approval-closure", group.Key, cancellationToken);
        }
    }

    /// <summary>Reminds owners of campaigns ending within two days, and once more when one is overdue.</summary>
    public async Task RemindAsync(CancellationToken cancellationToken)
    {
        var today = clock.GetUtcNow().UtcDateTime.Date;
        foreach (var campaign in await campaigns.EndingAsync(today.AddDays(2), cancellationToken))
        {
            if (AuditText.Clean(campaign.Owner) is not { } owner || !(await settings.GetAsync(campaign.ClientId, cancellationToken)).Reminders) continue;

            // The form keeps the owner's name; a name shared by two users can't be told apart, so nobody is reminded.
            var users = (await source.UsersAsync(campaign.ClientId, cancellationToken)).Where(u => AuditText.Same(u.UserName, owner) || AuditText.Same(u.Name, owner)).ToList();
            if (users.Count != 1) continue;
            var overdue = campaign.End.Date < today;
            await SendAsync($"audit-due:{campaign.Id}:{AuditText.Day(campaign.End)}:{(overdue ? "overdue" : "soon")}", CampaignDue,
                overdue ? $"Audit {campaign.Code} is overdue" : $"Audit {campaign.Code} ends on {campaign.End:dd MMM yyyy}", campaign.Name,
                overdue ? NotificationSeverities.High : NotificationSeverities.Info, campaign, "/audit-compliance/asset-audit/physical-verification", users[0].UserName, cancellationToken);
        }
    }

    private Task SendAsync(string id, string type, string title, string message, string severity, AuditCampaign campaign, string link, string user, CancellationToken cancellationToken) =>
        outbox.EnqueueAsync(MessageType, id, new NotificationEvent(id, type, Module, title, message, severity, null, campaign.Code, link, [user], null, campaign.ClientId, clock.GetUtcNow().UtcDateTime), cancellationToken);
}

public sealed class NotificationsOutboxHandler(IHttpClientFactory factory) : IOutboxHandler
{
    public const string ClientName = "Notifications";

    public string Type => AuditNotifier.MessageType;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/notifications/events") { Content = JsonContent.Create(message.PayloadAs<NotificationEvent>()) };
        request.Headers.Add("Idempotency-Key", message.Id);
        using var response = await factory.CreateClient(ClientName).SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException($"Notifications answered {(int)response.StatusCode}", null, response.StatusCode);
    }
}

public sealed class AuditReminderWorker(IServiceScopeFactory scopes, ILogger<AuditReminderWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        try
        {
            do
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<AuditNotifier>().RemindAsync(stoppingToken);
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning(exception, "Audit reminders failed; trying again in an hour.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // Stopping.
        }
    }
}
