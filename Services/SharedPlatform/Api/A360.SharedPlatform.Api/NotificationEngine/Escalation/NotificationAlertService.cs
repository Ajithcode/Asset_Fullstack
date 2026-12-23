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
/// and each level's messages are keyed so they go out once. The policy's settings say what moves an alert on (time, the event
/// coming again, or both), which hours count, and what stops it.
/// </summary>
public sealed class NotificationAlertService(
    IMongoClient client,
    NotificationAlertRepository alerts,
    NotificationEventRepository events,
    NotificationTemplateRepository templates,
    NotificationSender sender,
    NotificationNumbers numbers,
    NotificationEngineSettings settings,
    EscalationClock escalationClock,
    TimeProvider? clock = null)
{
    public const string Actor = "system (notification escalation)";
    private const int BatchSize = 500;

    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    /// <summary>Raises the alert for a rule that fired (inside the event's transaction); the rule's people may acknowledge it.</summary>
    public Task<NotificationAlert> RaiseAsync(NotificationEventRecord record, NotificationRulePlan plan, CancellationToken cancellationToken) =>
        RaiseAsync(record, plan.Policy!, plan.Rule.Id, plan.Rule.Name, plan.Template?.Code, plan.Users, plan.Roles, plan.Addresses, $"Rule \"{plan.Rule.Name}\"",
            cancellationToken);

    /// <summary>
    /// Raises the alert of an escalation rule whose triggering event came (inside the event's transaction). Nobody is told
    /// yet: its levels tell people, the first one as soon as its time comes.
    /// </summary>
    public Task<NotificationAlert> RaiseForPolicyAsync(NotificationEventRecord record, EscalationPolicy policy, CancellationToken cancellationToken) =>
        RaiseAsync(record, policy, policy.Id, policy.Name, null, [], [], [], $"Escalation rule {policy.Code}", cancellationToken);

    private async Task<NotificationAlert> RaiseAsync(
        NotificationEventRecord record, EscalationPolicy policy, string ruleId, string ruleName, string? templateCode, IReadOnlyList<string> users,
        IReadOnlyList<string> roles, IReadOnlyList<string> addresses, string remarks, CancellationToken cancellationToken)
    {
        var now = Now();
        if (policy.Settings is { } type && type.Type != EscalationTypes.TimeBased
            && await alerts.UnresolvedForRecordAsync(ruleId, record.ClientId, record.Reference, record.AssetId, cancellationToken) is { } running)
        {
            return await AgainAsync(running, record, now, cancellationToken);
        }

        var due = await escalationClock.ForAsync(policy.Settings, record.ClientId, cancellationToken);
        var levels = policy.Levels.OrderBy(l => l.AfterMinutes).Select((l, i) => Copy(l, i + 1)).ToList();
        var alert = new NotificationAlert
        {
            Id = MongoObjectId.Create(),
            Number = await numbers.AlertAsync(record.ClientId, cancellationToken),
            EventRecordId = record.Id, EventId = record.EventId, EventType = record.EventType, SourceModule = record.SourceModule, Severity = record.Severity,
            Title = record.Title, Message = record.Message, Reference = record.Reference, AssetId = record.AssetId, Link = record.Link,
            RuleId = ruleId, RuleName = ruleName, TemplateCode = templateCode, PolicyCode = policy.Code, Levels = levels,
            RepeatEveryMinutes = policy.RepeatEveryMinutes, MaxRepeats = policy.MaxRepeats, RaisedAt = now,
            Settings = policy.Settings,
            NextEscalationAt = levels.Count == 0 ? null : policy.Settings?.Type == EscalationTypes.EventBased ? now : due(now, levels[0].AfterMinutes),
            Status = NotificationAlertStatus.Open, ClientId = record.ClientId, TenantId = record.TenantId, CreatedAt = now, CreatedBy = record.SourceModule,
            History = [new NotificationAlertEntry { At = now, Action = NotificationAlertActions.Raised, Level = 0, By = record.SourceModule, Remarks = remarks }]
        };
        Remember(alert, users, roles, addresses);
        await alerts.CreateAsync(alert, cancellationToken);
        return alert;
    }

    /// <summary>The event came again for a record whose alert isn't resolved: its next level is due now, instead of a second alert.</summary>
    private async Task<NotificationAlert> AgainAsync(NotificationAlert alert, NotificationEventRecord record, DateTime now, CancellationToken cancellationToken)
    {
        var expected = alert.Revision;
        var stopped = alert.Status == NotificationAlertStatus.Acknowledged && StopsOnAcknowledge(alert);
        if (alert.Level < alert.Levels.Count && !stopped) alert.NextEscalationAt = now;
        alert.History.Add(new NotificationAlertEntry
        {
            At = now, Action = NotificationAlertActions.Again, Level = alert.Level, By = record.SourceModule, Remarks = $"The event came again ({record.EventId})"
        });
        alert.Revision = expected + 1;
        alert.UpdatedAt = now;
        alert.UpdatedBy = Actor;
        await alerts.ReplaceIfRevisionAsync(alert, expected, cancellationToken);
        return alert;
    }

    private static bool StopsOnAcknowledge(NotificationAlert alert) => alert.Settings is null || alert.Settings.ResetOn == EscalationResets.Acknowledgement;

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

    /// <summary>Escalates these alerts now if a level is due (e.g. a first level at 0 minutes, right after the alert was raised).</summary>
    public async Task EscalateDueAsync(IEnumerable<string> alertIds, CancellationToken cancellationToken)
    {
        var now = Now();
        foreach (var id in alertIds)
        {
            if (await alerts.GetByIdAsync(id, cancellationToken) is { NextEscalationAt: { } next } alert && next <= now
                && alert.Status != NotificationAlertStatus.Resolved)
            {
                await EscalateAsync(alert, now, cancellationToken);
            }
        }
    }

    private async Task<(int Escalated, int Repeated)> EscalateAsync(NotificationAlert alert, DateTime now, CancellationToken cancellationToken)
    {
        var expected = alert.Revision;
        var steps = new List<(EscalationLevel Level, string Key, string Action)>();
        var due = await escalationClock.ForAsync(alert.Settings, alert.ClientId, cancellationToken);
        var byEvent = alert.Settings?.Type == EscalationTypes.EventBased;  // only the event coming again moves it on
        while (alert.NextEscalationAt is { } next && next <= now)
        {
            if (alert.Level < alert.Levels.Count)
            {
                var level = alert.Levels[alert.Level];
                alert.Level++;
                steps.Add((level, $"nta:{alert.Id}:L{level.Level}", NotificationAlertActions.Escalated));
                alert.NextEscalationAt = byEvent ? null
                    : alert.Level < alert.Levels.Count ? due(alert.RaisedAt, alert.Levels[alert.Level].AfterMinutes)
                    : alert.RepeatEveryMinutes is > 0 && alert.MaxRepeats > 0 ? due(next, alert.RepeatEveryMinutes.Value)
                    : null;
            }
            else if (alert.RepeatEveryMinutes is > 0 && alert.Repeats < alert.MaxRepeats && alert.Levels.Count > 0)
            {
                alert.Repeats++;
                steps.Add((alert.Levels[^1], $"nta:{alert.Id}:R{alert.Repeats}", NotificationAlertActions.Repeated));
                alert.NextEscalationAt = alert.Repeats < alert.MaxRepeats ? due(next, alert.RepeatEveryMinutes.Value) : null;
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
                    var values = record is null ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : NotificationText.Values(record, settings.AppBaseUrl);
                    var (groupUsers, groupRoles) = NotificationRecipientGroups.Expand(level.Groups, values);
                    var copyEarlier = level.NotifyPrevious || alert.Settings?.NotifyPrevious == true;
                    var users = level.Users.Concat(groupUsers).Concat(copyEarlier ? alert.NotifiedUsers : []).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    var roles = level.Roles.Concat(groupRoles).Concat(copyEarlier ? alert.NotifiedRoles : []).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    var addresses = level.Addresses.Concat(copyEarlier ? alert.NotifiedAddresses : []).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    var template = await TemplateAsync(level.TemplateCode ?? alert.TemplateCode, alert.ClientId, token);
                    values["alert.number"] = alert.Number;
                    values["escalation.level"] = level.Level.ToString();
                    values.TryAdd("title", alert.Title);
                    var prefix = level.TemplateCode is not null && template is not null ? null
                        : action == NotificationAlertActions.Repeated ? $"[Reminder · not {(alert.Status == NotificationAlertStatus.Acknowledged ? "resolved" : "acknowledged")}] " : $"[Escalation L{level.Level}] ";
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

    /// <summary>Someone told about the alert has it in hand; this stops the escalation unless its policy goes on until it is resolved.</summary>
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
        if (StopsOnAcknowledge(alert)) alert.NextEscalationAt = null;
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

    /// <summary>The module fixed the cause: resolves the event's open alerts, except those only a person may reset (none: nothing to do).</summary>
    public async Task<IReadOnlyList<NotificationAlert>> ResolveForEventAsync(string eventId, string resolution, PlatformActor actor, string? clientId, CancellationToken cancellationToken)
    {
        var resolved = new List<NotificationAlert>();
        foreach (var alert in await alerts.OpenForEventAsync(clientId, eventId.Trim(), cancellationToken))
        {
            if (alert.Settings?.ResetOn == EscalationResets.Manual) continue;
            Resolve(alert, resolution, actor.Name, Now());
            alert.AutoResolved = true;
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
        : await templates.GetByCodeAsync(code, clientId, cancellationToken) is { } template && NotificationTemplateStatus.Usable(template.Status) ? template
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
        Level = number, AfterMinutes = level.AfterMinutes, UntilMinutes = level.UntilMinutes, Users = [.. level.Users], Roles = [.. level.Roles],
        Addresses = [.. level.Addresses], Groups = [.. level.Groups], EscalateTo = [.. level.EscalateTo], Channels = [.. level.Channels],
        TemplateCode = level.TemplateCode, NotifyPrevious = level.NotifyPrevious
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
            await RunAsync("escalation", async services =>
            {
                var result = await services.GetRequiredService<NotificationAlertService>().ScanAsync(stoppingToken);
                return result.Escalations + result.Repeats;
            }, stoppingToken);
            await RunAsync("schedule", services => services.GetRequiredService<NotificationScheduleService>().RunDueAsync(stoppingToken), stoppingToken);
            // Batches, daily digests and the end of quiet hours; then emails / SMS waiting for their rule's next retry.
            await RunAsync("held message", services => services.GetRequiredService<NotificationSender>().ReleaseDueAsync(stoppingToken), stoppingToken);
            await RunAsync("retry", services => services.GetRequiredService<NotificationSender>().RetryDueAsync(stoppingToken), stoppingToken);
            await RunAsync("in-app", services => services.GetRequiredService<NotificationSender>().SyncInAppAsync(stoppingToken), stoppingToken);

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

    /// <summary>One kind of work; a failure doesn't keep the others from running.</summary>
    private async Task RunAsync(string what, Func<IServiceProvider, Task<int>> work, CancellationToken stoppingToken)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var count = await work(scope.ServiceProvider);
            if (count > 0) logger.LogInformation("Notification {What} scan: {Count}.", what, count);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Notification {What} scan failed; retrying next run.", what);
        }
        catch (OperationCanceledException)
        {
            // Stopping.
        }
    }
}
