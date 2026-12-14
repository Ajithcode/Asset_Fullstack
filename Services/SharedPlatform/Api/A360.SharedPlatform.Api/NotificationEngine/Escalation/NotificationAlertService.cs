using A360.Domain.Notifications;
using A360.Repository.Repositories;
using A360.Repository.Transactions;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.NotificationEngine.Escalation;

public sealed record NotificationEscalationScanResult(int Due, int Escalations, int Repeats);

/// <summary>
/// Escalation: alerts that must be acknowledged. Raised by a rule with an escalation policy; each level of the policy
/// tells its people once its minutes have passed, then the last level repeats (if set) until someone told about it
/// acknowledges it. Every change is conditional on the alert's revision, so scans running side by side apply it once,
/// and each level's messages are keyed so they go out once.
/// </summary>
public sealed class NotificationAlertService(
    IMongoClient client,
    NotificationAlertRepository alerts,
    NotificationEventRepository events,
    NotificationTemplateRepository templates,
    NotificationSender sender,
    NotificationNumbers numbers,
    NotificationEngineSettings settings,
    TimeProvider? clock = null)
{
    public const string Actor = "system (notification escalation)";
    private const int BatchSize = 500;

    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    /// <summary>Raises the alert for a rule that fired (inside the event's transaction); the rule's people may acknowledge it.</summary>
    public async Task<NotificationAlert> RaiseAsync(NotificationEventRecord record, NotificationRulePlan plan, CancellationToken cancellationToken)
    {
        var policy = plan.Policy!;
        var now = Now();
        var levels = policy.Levels.OrderBy(l => l.AfterMinutes).Select((l, i) => Copy(l, i + 1)).ToList();
        var alert = new NotificationAlert
        {
            Id = MongoObjectId.Create(),
            Number = await numbers.AlertAsync(record.ClientId, cancellationToken),
            EventRecordId = record.Id, EventId = record.EventId, EventType = record.EventType, SourceModule = record.SourceModule, Severity = record.Severity,
            Title = record.Title, Message = record.Message, Reference = record.Reference, AssetId = record.AssetId, Link = record.Link,
            RuleId = plan.Rule.Id, RuleName = plan.Rule.Name, TemplateCode = plan.Template?.Code, PolicyCode = policy.Code, Levels = levels,
            RepeatEveryMinutes = policy.RepeatEveryMinutes, MaxRepeats = policy.MaxRepeats, RaisedAt = now,
            NextEscalationAt = levels.Count > 0 ? now.AddMinutes(levels[0].AfterMinutes) : null,
            Status = NotificationAlertStatus.Open, ClientId = record.ClientId, TenantId = record.TenantId, CreatedAt = now, CreatedBy = record.SourceModule,
            History = [new NotificationAlertEntry { At = now, Action = NotificationAlertActions.Raised, Level = 0, By = record.SourceModule, Remarks = $"Rule \"{plan.Rule.Name}\"" }]
        };
        Remember(alert, plan.Users, plan.Roles, plan.Addresses);
        await alerts.CreateAsync(alert, cancellationToken);
        return alert;
    }

    public async Task<NotificationEscalationScanResult> ScanAsync(CancellationToken cancellationToken)
    {
        var now = Now();
        var due = await alerts.DueAsync(now, BatchSize, cancellationToken);
        int escalations = 0, repeats = 0;
        foreach (var alert in due)
        {
            var (escalated, repeated) = await EscalateAsync(alert, now, cancellationToken);
            escalations += escalated;
            repeats += repeated;
        }

        return new NotificationEscalationScanResult(due.Count, escalations, repeats);
    }

    private async Task<(int Escalated, int Repeated)> EscalateAsync(NotificationAlert alert, DateTime now, CancellationToken cancellationToken)
    {
        var expected = alert.Revision;
        var steps = new List<(EscalationLevel Level, string Key, string Action)>();
        while (alert.NextEscalationAt is { } next && next <= now)
        {
            if (alert.Level < alert.Levels.Count)
            {
                var level = alert.Levels[alert.Level];
                alert.Level++;
                steps.Add((level, $"nta:{alert.Id}:L{level.Level}", NotificationAlertActions.Escalated));
                alert.NextEscalationAt = alert.Level < alert.Levels.Count ? alert.RaisedAt.AddMinutes(alert.Levels[alert.Level].AfterMinutes)
                    : alert.RepeatEveryMinutes is > 0 && alert.MaxRepeats > 0 ? next.AddMinutes(alert.RepeatEveryMinutes.Value)
                    : null;
            }
            else if (alert.RepeatEveryMinutes is > 0 && alert.Repeats < alert.MaxRepeats && alert.Levels.Count > 0)
            {
                alert.Repeats++;
                steps.Add((alert.Levels[^1], $"nta:{alert.Id}:R{alert.Repeats}", NotificationAlertActions.Repeated));
                alert.NextEscalationAt = alert.Repeats < alert.MaxRepeats ? next.AddMinutes(alert.RepeatEveryMinutes.Value) : null;
            }
            else
            {
                alert.NextEscalationAt = null;
            }
        }

        if (steps.Count == 0 && alert.Revision == expected && alert.NextEscalationAt is not null)
        {
            return (0, 0);
        }

        var record = await events.GetByIdAsync(alert.EventRecordId, cancellationToken);
        try
        {
            await MongoTransactions.RunAsync(client, async token =>
            {
                foreach (var (level, key, action) in steps)
                {
                    var users = level.Users.Concat(level.NotifyPrevious ? alert.NotifiedUsers : []).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    var roles = level.Roles.Concat(level.NotifyPrevious ? alert.NotifiedRoles : []).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    var addresses = level.Addresses.Concat(level.NotifyPrevious ? alert.NotifiedAddresses : []).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    var template = await TemplateAsync(level.TemplateCode ?? alert.TemplateCode, alert.ClientId, token);
                    var values = record is null ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : NotificationText.Values(record, settings.AppBaseUrl);
                    values["alert.number"] = alert.Number;
                    values["escalation.level"] = level.Level.ToString();
                    values.TryAdd("title", alert.Title);
                    var prefix = level.TemplateCode is not null && template is not null ? null
                        : action == NotificationAlertActions.Repeated ? $"[Reminder · not acknowledged] " : $"[Escalation L{level.Level}] ";
                    var sent = await sender.SendAsync(new NotificationSendRequest(
                        key, NotificationDeliveryOrigins.Escalation, level.Channels, template, values, users, roles, addresses,
                        NotificationEventTypes.NotificationAlertEscalated, alert.SourceModule, alert.Severity, alert.Reference, alert.AssetId,
                        settings.AlertLink.Replace("{id}", alert.Id), alert.EventId, alert.ClientId, alert.TenantId, alert.RuleId, alert.RuleName, alert.Id,
                        level.Level, prefix), token);
                    Remember(alert, users, roles, addresses);
                    alert.History.Add(new NotificationAlertEntry
                    {
                        At = now, Action = action, Level = level.Level, By = Actor,
                        Remarks = $"{string.Join(", ", users.Concat(roles.Select(r => $"role {r}")).Concat(addresses))}: "
                                  + $"{sent.InAppRecipients} in-app, {sent.Emails} email(s), {sent.Sms} SMS"
                                  + (sent.Skipped > 0 ? $", {sent.Skipped} skipped" : "")
                    });
                }

                alert.Revision = expected + 1;
                alert.UpdatedAt = now;
                alert.UpdatedBy = Actor;
                if (!await alerts.ReplaceIfRevisionAsync(alert, expected, token))
                {
                    throw new AlertChangedException();
                }
            }, cancellationToken);
        }
        catch (AlertChangedException)
        {
            return (0, 0);  // acknowledged, resolved or escalated by another scan meanwhile
        }

        return (steps.Count(s => s.Action == NotificationAlertActions.Escalated), steps.Count(s => s.Action == NotificationAlertActions.Repeated));
    }

    /// <summary>Stops the escalation: someone told about the alert has it in hand.</summary>
    public async Task<NotificationAlert> AcknowledgeAsync(string id, string? remarks, PlatformActor actor, bool canManage, string? clientId, CancellationToken cancellationToken)
    {
        var alert = await ForActorAsync(id, actor, canManage, clientId, cancellationToken);
        if (alert.Status != NotificationAlertStatus.Open)
        {
            throw PlatformException.Conflict($"{alert.Number} is already {alert.Status?.ToLowerInvariant()}.");
        }

        var now = Now();
        alert.Status = NotificationAlertStatus.Acknowledged;
        alert.AcknowledgedBy = actor.Name;
        alert.AcknowledgedAt = now;
        alert.NextEscalationAt = null;
        alert.History.Add(new NotificationAlertEntry { At = now, Action = NotificationAlertActions.Acknowledged, Level = alert.Level, By = actor.Name, Remarks = Clean(remarks) });
        await SaveAsync(alert, actor, now, cancellationToken);
        return alert;
    }

    public async Task<NotificationAlert> ResolveAsync(string id, string resolution, PlatformActor actor, bool canManage, string? clientId, CancellationToken cancellationToken)
    {
        var alert = await ForActorAsync(id, actor, canManage, clientId, cancellationToken);
        if (alert.Status == NotificationAlertStatus.Resolved)
        {
            throw PlatformException.Conflict($"{alert.Number} is already resolved.");
        }

        Resolve(alert, resolution, actor.Name, Now());
        await SaveAsync(alert, actor, alert.ResolvedAt!.Value, cancellationToken);
        return alert;
    }

    /// <summary>The module fixed the cause: resolves the event's open alerts (none: nothing to do).</summary>
    public async Task<IReadOnlyList<NotificationAlert>> ResolveForEventAsync(string eventId, string resolution, PlatformActor actor, string? clientId, CancellationToken cancellationToken)
    {
        var resolved = new List<NotificationAlert>();
        foreach (var alert in await alerts.OpenForEventAsync(clientId, eventId.Trim(), cancellationToken))
        {
            Resolve(alert, resolution, actor.Name, Now());
            try
            {
                await SaveAsync(alert, actor, alert.ResolvedAt!.Value, cancellationToken);
                resolved.Add(alert);
            }
            catch (PlatformException)
            {
                // Changed meanwhile (e.g. resolved by a person): leave it.
            }
        }

        return resolved;
    }

    /// <summary>The person may act on the alert: they (or a role of theirs) were told about it, or they manage notifications.</summary>
    public static bool IsRecipient(NotificationAlert alert, PlatformActor actor, bool canManage) =>
        canManage || actor.FullAccess || alert.RecipientKeys.Intersect(actor.AssigneeKeys, StringComparer.OrdinalIgnoreCase).Any();

    private async Task<NotificationAlert> ForActorAsync(string id, PlatformActor actor, bool canManage, string? clientId, CancellationToken cancellationToken)
    {
        var alert = await alerts.GetVisibleAsync(id, clientId, cancellationToken) ?? throw PlatformException.NotFound("Alert not found.");
        return IsRecipient(alert, actor, canManage) ? alert : throw PlatformException.Forbidden($"{alert.Number} wasn't sent to you.");
    }

    private static void Resolve(NotificationAlert alert, string resolution, string by, DateTime now)
    {
        alert.Status = NotificationAlertStatus.Resolved;
        alert.ResolvedBy = by;
        alert.ResolvedAt = now;
        alert.Resolution = resolution;
        alert.NextEscalationAt = null;
        alert.History.Add(new NotificationAlertEntry { At = now, Action = NotificationAlertActions.Resolved, Level = alert.Level, By = by, Remarks = resolution });
    }

    private async Task SaveAsync(NotificationAlert alert, PlatformActor actor, DateTime now, CancellationToken cancellationToken)
    {
        var expected = alert.Revision;
        alert.Revision = expected + 1;
        alert.UpdatedAt = now;
        alert.UpdatedBy = actor.Name;
        if (!await alerts.ReplaceIfRevisionAsync(alert, expected, cancellationToken))
        {
            throw PlatformException.Conflict($"{alert.Number} was changed at the same time (escalated or acknowledged); reload it.");
        }
    }

    private async Task<NotificationTemplate?> TemplateAsync(string? code, string? clientId, CancellationToken cancellationToken) =>
        code is null ? null
        : await templates.GetByCodeAsync(code, clientId, cancellationToken) is { } template && template.Status != NotificationTemplateStatus.Inactive ? template
        : null;

    private static void Remember(NotificationAlert alert, IEnumerable<string> users, IEnumerable<string> roles, IEnumerable<string> addresses)
    {
        var userList = users.ToList();
        var roleList = roles.ToList();
        alert.NotifiedUsers = alert.NotifiedUsers.Concat(userList).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        alert.NotifiedRoles = alert.NotifiedRoles.Concat(roleList).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        alert.NotifiedAddresses = alert.NotifiedAddresses.Concat(addresses).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        alert.RecipientKeys = alert.RecipientKeys
            .Concat(userList.Select(u => "user:" + u.ToLowerInvariant())).Concat(roleList.Select(r => "role:" + r.ToLowerInvariant()))
            .Distinct().ToList();
    }

    private static EscalationLevel Copy(EscalationLevel level, int number) => new()
    {
        Level = number, AfterMinutes = level.AfterMinutes, Users = [.. level.Users], Roles = [.. level.Roles], Addresses = [.. level.Addresses],
        Channels = [.. level.Channels], TemplateCode = level.TemplateCode, NotifyPrevious = level.NotifyPrevious
    };

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed class AlertChangedException : Exception;
}

public sealed class NotificationEscalationWorker(IServiceScopeFactory scopes, NotificationEngineSettings settings, ILogger<NotificationEscalationWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.EscalationWorkerEnabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var result = await scope.ServiceProvider.GetRequiredService<NotificationAlertService>().ScanAsync(stoppingToken);
                if (result.Escalations + result.Repeats > 0)
                {
                    logger.LogInformation("Notification escalation scan: {Escalations} escalations, {Repeats} reminders.", result.Escalations, result.Repeats);
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Notification escalation scan failed; retrying next run.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(10, settings.EscalationScanSeconds)), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
