using A360.Domain.Notifications;
using A360.Repository.Repositories;
using A360.Repository.Transactions;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.IotEngine.EventManagement;

/// <param name="Severity">Info, Low, Medium, High or Critical.</param>
public sealed record ReportIotEventCommand(
    string? DeviceId, string? Title, string? Message, string? Severity, string? MetricKey, string? Value, string? AssetId, string? Link,
    List<string>? NotifyUsers, List<string>? NotifyRoles, DateTime? OccurredAt, string? EventType = null);

/// <summary>
/// Event Management: turns processed readings into events with the active rules (threshold held for N readings in a row;
/// one open event per rule and device, later breaks counted as occurrences), raises Offline events when a device goes
/// silent, closes AutoResolve events once values are normal again or the device is back, and lets the people told
/// acknowledge and resolve. Raising an event and queuing its notifications share one transaction.
/// </summary>
public sealed class IotEventService(
    IMongoClient client,
    IotEventRepository events,
    IotEventRuleRepository rules,
    IotRuleStateRepository states,
    IotNumbers numbers,
    IotNotifier notifier,
    TimeProvider? clock = null,
    IotSettingsService? options = null)
{
    public const string Actor = "system (IoT engine)";

    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    private async Task<IotClientSettings> OptionsAsync(string? clientId, CancellationToken cancellationToken) =>
        options is null ? new IotClientSettings { ClientId = clientId } : await options.GetAsync(clientId, cancellationToken);

    /// <summary>
    /// Runs the threshold rules over a device's new readings (oldest first). Returns the events raised.
    /// </summary>
    public async Task<List<IotEvent>> EvaluateAsync(
        IotDevice device, IReadOnlyList<IotReading> readings, IReadOnlyList<IotEventRule> thresholdRules, CancellationToken cancellationToken)
    {
        var raised = new List<IotEvent>();
        IotClientSettings? client = null;
        foreach (var rule in thresholdRules.Where(r => r.MetricKey is not null && IotRuleEvaluator.AppliesTo(r, device)))
        {
            IotEvent? open = null;
            var openKnown = false;
            foreach (var reading in readings)
            {
                var value = reading.Values.FirstOrDefault(v => string.Equals(v.Key, rule.MetricKey, StringComparison.OrdinalIgnoreCase));
                if (value is null || IotRuleEvaluator.Breaks(rule, value) is not { } breaks)
                {
                    continue;
                }

                if (!openKnown)
                {
                    open = await events.GetOpenAsync(rule.Id, device.Id, cancellationToken);
                    openKnown = true;
                }

                var shown = IotText.WithUnit(IotText.Format(value.Number, value.Flag, value.Text), value.Unit);
                if (breaks)
                {
                    var hits = await states.HitAsync(rule.Id, device.Id, reading.Timestamp, cancellationToken);
                    if (hits < Math.Max(1, rule.ConsecutiveReadings))
                    {
                        continue;
                    }

                    if (open is not null && await events.AddOccurrenceAsync(open.Id, shown, reading.Timestamp, cancellationToken))
                    {
                        continue;
                    }

                    client ??= await OptionsAsync(device.ClientId, cancellationToken);
                    var (iotEvent, created) = await RaiseForRuleAsync(rule, device, IotEventKinds.Threshold, value.Unit, shown, reading.Timestamp, null, client, cancellationToken);
                    open = iotEvent;
                    if (created)
                    {
                        raised.Add(iotEvent!);
                    }
                }
                else
                {
                    await states.ResetAsync(rule.Id, device.Id, reading.Timestamp, cancellationToken);
                    // (An event of another device this one was counted on closes with that device.)
                    if (open is not null && rule.AutoResolve && open.RuleId == rule.Id && open.DeviceId == device.Id
                        && (client ??= await OptionsAsync(device.ClientId, cancellationToken)).Events.AutoClose)
                    {
                        await AutoResolveAsync(open, $"Back to normal: {rule.MetricKey} {shown}", reading.Timestamp, cancellationToken);
                        open = null;
                    }
                }
            }
        }

        return raised;
    }

    /// <summary>The device went silent: one Offline event per Offline rule watching it.</summary>
    public async Task<List<IotEvent>> DeviceOfflineAsync(IotDevice device, CancellationToken cancellationToken)
    {
        var raised = new List<IotEvent>();
        var client = await OptionsAsync(device.ClientId, cancellationToken);
        foreach (var rule in (await rules.ActiveAsync(device.ClientId, IotRuleKinds.Offline, cancellationToken)).Where(r => IotRuleEvaluator.AppliesTo(r, device)))
        {
            if (await events.GetOpenAsync(rule.Id, device.Id, cancellationToken) is not null)
            {
                continue;
            }

            var lastSeen = device.LastSeenAt is { } seen ? $"last seen {seen:dd MMM yyyy HH:mm} UTC" : "never seen";
            var (iotEvent, created) = await RaiseForRuleAsync(rule, device, IotEventKinds.Offline, null, lastSeen, Now(), device.OfflineAfterMinutes, client, cancellationToken);
            if (created)
            {
                raised.Add(iotEvent!);
            }
        }

        return raised;
    }

    /// <summary>The device is heard from again: its AutoResolve Offline events close.</summary>
    public async Task<int> DeviceOnlineAsync(IotDevice device, DateTime at, CancellationToken cancellationToken)
    {
        var resolved = 0;
        if (!(await OptionsAsync(device.ClientId, cancellationToken)).Events.AutoClose) return resolved;
        foreach (var open in await events.OpenAutoResolvingAsync(device.Id, IotEventKinds.Offline, cancellationToken))
        {
            if (await AutoResolveAsync(open, $"Device back online at {at:dd MMM yyyy HH:mm} UTC", at, cancellationToken))
            {
                resolved++;
            }
        }

        return resolved;
    }

    /// <summary>An event a module or person reports about a device (or none), told to the people they name.</summary>
    public async Task<IotEvent> ReportAsync(ReportIotEventCommand command, IotDevice? device, PlatformActor actor, string? clientId, string? tenantId, CancellationToken cancellationToken)
    {
        var now = Now();
        var users = IotText.List(command.NotifyUsers);
        var roles = IotText.List(command.NotifyRoles);
        var at = command.OccurredAt?.ToUniversalTime() ?? now;
        var settings = await OptionsAsync(device?.ClientId ?? clientId, cancellationToken);
        if (users.Count + roles.Count == 0) (users, roles) = ([.. settings.Events.Recipients.Users], [.. settings.Events.Recipients.Roles]);
        var iotEvent = new IotEvent
        {
            Id = MongoObjectId.Create(),
            Kind = IotEventKinds.Reported,
            Severity = command.Severity!,
            EventType = IotText.Clean(command.EventType),
            Title = command.Title!.Trim(),
            Message = IotText.Clean(command.Message),
            MetricKey = IotText.Clean(command.MetricKey),
            TriggerValue = IotText.Clean(command.Value),
            LastValue = IotText.Clean(command.Value),
            Link = IotText.Clean(command.Link),
            AssetId = IotText.Clean(command.AssetId) ?? device?.AssetId,
            FirstOccurredAt = at, LastOccurredAt = at, RaisedAt = now,
            NotifiedUsers = users, NotifiedRoles = roles, RecipientKeys = IotText.Keys(users, roles),
            Status = IotEventStatus.Open, ClientId = device?.ClientId ?? clientId, TenantId = device?.TenantId ?? tenantId, CreatedAt = now, CreatedBy = actor.Name,
            History = [new IotEventEntry { At = now, Action = IotEventActions.Raised, By = actor.Name, Remarks = "Reported" }]
        };
        if (device is not null)
        {
            CopyDevice(iotEvent, device);
        }

        await MongoTransactions.RunAsync(client, async token =>
        {
            iotEvent.Number ??= await numbers.EventAsync(iotEvent.ClientId, token);
            await events.CreateAsync(iotEvent, token);
            await notifier.EventRaisedAsync(iotEvent, token, settings);
        }, cancellationToken);
        return iotEvent;
    }

    public async Task<IotEvent> AcknowledgeAsync(string id, string? remarks, PlatformActor actor, bool canManage, string? clientId, CancellationToken cancellationToken)
    {
        var iotEvent = await ForActorAsync(id, actor, canManage, clientId, cancellationToken);
        if (!IotEventStatus.Waiting.Contains(iotEvent.Status))
        {
            throw PlatformException.Conflict($"{iotEvent.Number} is already {iotEvent.Status?.ToLowerInvariant()}.");
        }

        var now = Now();
        iotEvent.Status = IotEventStatus.Acknowledged;
        iotEvent.AcknowledgedBy = actor.Name;
        iotEvent.AcknowledgedAt = now;
        iotEvent.History.Add(new IotEventEntry { At = now, Action = IotEventActions.Acknowledged, By = actor.Name, Remarks = IotText.Clean(remarks) });
        await SaveOrConflictAsync(iotEvent, actor.Name, now, cancellationToken);
        return iotEvent;
    }

    /// <summary>Someone is working on it (acknowledges it too).</summary>
    public async Task<IotEvent> StartAsync(string id, string? remarks, PlatformActor actor, bool canManage, string? clientId, CancellationToken cancellationToken)
    {
        var iotEvent = await ForActorAsync(id, actor, canManage, clientId, cancellationToken);
        if (iotEvent.Status is IotEventStatus.InProgress or IotEventStatus.Resolved)
        {
            throw PlatformException.Conflict($"{iotEvent.Number} is already {iotEvent.Status.ToLowerInvariant()}.");
        }

        var now = Now();
        iotEvent.Status = IotEventStatus.InProgress;
        iotEvent.StartedBy = actor.Name;
        iotEvent.StartedAt = now;
        if (iotEvent.AcknowledgedAt is null)
        {
            iotEvent.AcknowledgedBy = actor.Name;
            iotEvent.AcknowledgedAt = now;
        }

        iotEvent.History.Add(new IotEventEntry { At = now, Action = IotEventActions.Started, By = actor.Name, Remarks = IotText.Clean(remarks) });
        await SaveOrConflictAsync(iotEvent, actor.Name, now, cancellationToken);
        return iotEvent;
    }

    /// <summary>Hands it to the next escalation level (their people are told and may act on it).</summary>
    public async Task<IotEvent> EscalateAsync(string id, string? remarks, PlatformActor actor, bool canManage, string? clientId, CancellationToken cancellationToken)
    {
        var iotEvent = await ForActorAsync(id, actor, canManage, clientId, cancellationToken);
        if (iotEvent.Status == IotEventStatus.Resolved)
        {
            throw PlatformException.Conflict($"{iotEvent.Number} is already resolved.");
        }

        var settings = await OptionsAsync(iotEvent.ClientId, cancellationToken);
        var next = iotEvent.EscalationLevel + 1;
        if (settings.Events.Escalation.Count > 0 && next > settings.Events.Escalation.Count)
        {
            throw PlatformException.Conflict($"{iotEvent.Number} already reached the last level.");
        }

        return await EscalateToAsync(iotEvent, next, actor.Name, IotText.Clean(remarks), settings, cancellationToken)
            ? iotEvent
            : throw PlatformException.Conflict($"{iotEvent.Number} was changed at the same time; reload it.");
    }

    /// <summary>Marks the event escalated up to <paramref name="level"/> and tells the people of each level it passed; false when it changed meanwhile.</summary>
    public async Task<bool> EscalateToAsync(IotEvent iotEvent, int level, string by, string? remarks, IotClientSettings settings, CancellationToken cancellationToken)
    {
        var now = Now();
        var from = iotEvent.EscalationLevel;
        iotEvent.Status = IotEventStatus.Escalated;
        iotEvent.EscalationLevel = level;
        iotEvent.EscalatedAt = now;
        var told = settings.Events.Escalation.Skip(from).Take(level - from).ToList();
        foreach (var people in told.Select(l => l.Notify))
        {
            iotEvent.RecipientKeys = iotEvent.RecipientKeys.Union(IotText.Keys(people.Users, people.Roles)).ToList();
        }

        var names = told.SelectMany(l => l.Notify.Users.Concat(l.Notify.Roles).Concat(l.Notify.Addresses)).Distinct().ToList();
        iotEvent.History.Add(new IotEventEntry
        {
            At = now, Action = IotEventActions.Escalated, By = by,
            Remarks = string.Join(" ", new[] { $"Level {level}" + (names.Count > 0 ? $", told {string.Join(", ", names)}." : "."), remarks }.Where(t => t is not null))
        });
        var saved = false;
        await MongoTransactions.RunAsync(client, async token =>
        {
            var expected = iotEvent.Revision;
            iotEvent.UpdatedAt = now;
            iotEvent.UpdatedBy = by;
            iotEvent.Revision = expected + 1;
            saved = await events.ReplaceIfRevisionAsync(iotEvent, expected, token);
            iotEvent.Revision = saved ? expected + 1 : expected;
            for (var i = 0; saved && i < told.Count; i++) await notifier.EscalatedAsync(iotEvent, from + i + 1, told[i].Notify, settings, token);
        }, cancellationToken);
        return saved;
    }

    /// <summary>Maintenance (or whoever made it) records the work order or incident a rule asked for.</summary>
    public async Task<IotEvent> CompleteFollowUpAsync(string id, string reference, PlatformActor actor, bool canManage, string? clientId, CancellationToken cancellationToken)
    {
        var iotEvent = await ForActorAsync(id, actor, canManage, clientId, cancellationToken);
        if (iotEvent.FollowUp is not { } followUp) throw PlatformException.Conflict($"{iotEvent.Number} asks for no follow-up.");
        if (followUp.Status == IotFollowUpStatus.Done) throw PlatformException.Conflict($"{iotEvent.Number} already has {followUp.Reference}.");
        var now = Now();
        followUp.Status = IotFollowUpStatus.Done;
        followUp.Reference = reference;
        followUp.Note = null;
        followUp.HandledBy = actor.Name;
        followUp.HandledAt = now;
        await events.SetFollowUpAsync(iotEvent.Id, followUp, new IotEventEntry { At = now, Action = IotEventActions.FollowUp, By = actor.Name, Remarks = reference }, cancellationToken);
        return (await events.GetByIdAsync(iotEvent.Id, cancellationToken))!;
    }

    /// <summary>Closes the event by hand; a rule then needs fresh readings in a row before it raises again.</summary>
    public async Task<IotEvent> ResolveAsync(string id, string resolution, PlatformActor actor, bool canManage, string? clientId, CancellationToken cancellationToken)
    {
        var iotEvent = await ForActorAsync(id, actor, canManage, clientId, cancellationToken);
        if (iotEvent.Status == IotEventStatus.Resolved)
        {
            throw PlatformException.Conflict($"{iotEvent.Number} is already resolved.");
        }

        var now = Now();
        Resolve(iotEvent, IotEventActions.Resolved, resolution, actor.Name, now);
        await SaveOrConflictAsync(iotEvent, actor.Name, now, cancellationToken);
        if (iotEvent is { RuleId: { } ruleId, DeviceId: { } deviceId })
        {
            await states.ResetAsync(ruleId, deviceId, now, cancellationToken);
        }

        return iotEvent;
    }

    /// <summary>The person may act on the event: they (or a role of theirs) were told about it, or they manage the engine.</summary>
    public static bool IsRecipient(IotEvent iotEvent, PlatformActor actor, bool canManage) =>
        canManage || actor.FullAccess || iotEvent.RecipientKeys.Intersect(actor.AssigneeKeys, StringComparer.OrdinalIgnoreCase).Any();

    /// <summary>Raises the rule's event for the device; when another batch just raised it, counts an occurrence on that one instead.</summary>
    private async Task<(IotEvent? Event, bool Created)> RaiseForRuleAsync(
        IotEventRule rule, IotDevice device, string kind, string? unit, string? value, DateTime occurredAt, int? offlineMinutes,
        IotClientSettings settings, CancellationToken cancellationToken)
    {
        var now = Now();
        var type = rule.EventType ?? (kind == IotEventKinds.Offline ? IotEventType.DeviceOffline : null);
        if (type is not null && rule is { CorrelateBy: { } by, CorrelateMinutes: { } minutes and > 0 }
            && await events.RelatedAsync(device.ClientId, type, by, device.Id, device.AssetId, device.SiteId, occurredAt.AddMinutes(-minutes), cancellationToken) is { } related
            && await events.AddOccurrenceAsync(related.Id, value, occurredAt, cancellationToken))
        {
            if (related.DeviceId != device.Id) await events.AddRelatedDeviceAsync(related.Id, device.Number, cancellationToken);
            return (related, false);
        }

        if (settings.Events.DedupeMinutes > 0
            && await events.LastResolvedAsync(rule.Id, device.Id, now.AddMinutes(-settings.Events.DedupeMinutes), cancellationToken) is { } last
            && await ReopenAsync(last, rule, device, value, occurredAt, now, cancellationToken))
        {
            return (last, false);
        }

        var users = IotText.List(rule.NotifyUsers);
        var roles = IotText.List(rule.NotifyRoles);
        if (users.Count + roles.Count == 0) (users, roles) = ([.. settings.Events.Recipients.Users], [.. settings.Events.Recipients.Roles]);
        var acknowledged = settings.Events.AutoAcknowledgeLow && (rule.Severity is NotificationSeverities.Low or NotificationSeverities.Info);
        var condition = IotRuleEvaluator.Describe(rule, unit, offlineMinutes);
        var iotEvent = new IotEvent
        {
            Id = MongoObjectId.Create(),
            Kind = kind,
            Severity = rule.Severity,
            Title = kind == IotEventKinds.Offline ? $"Device offline: {device.Name} ({device.Number})" : $"{rule.Name}: {device.Name} ({device.Number})",
            Message = kind == IotEventKinds.Offline ? $"{device.Name} sent nothing for {device.OfflineAfterMinutes} min ({value})." : $"{condition}: {value}.",
            EventType = type, Action = rule.Action,
            FollowUp = rule.Action is not (IotRuleActions.RaiseIncident or IotRuleActions.CreateWorkOrder) ? null : settings.Processing.ModulesOutput
                ? new IotFollowUp { Action = rule.Action, AssignTo = rule.AssignTo }
                : new IotFollowUp { Action = rule.Action, AssignTo = rule.AssignTo, Status = IotFollowUpStatus.Failed, Note = "Not passed on: the Platform Modules output was paused." },
            RuleId = rule.Id, RuleCode = rule.Code, RuleName = rule.Name, AutoResolve = rule.AutoResolve, OpenKey = IotEventRepository.OpenKeyOf(rule.Id, device.Id),
            MetricKey = rule.MetricKey, Unit = unit, Condition = condition, TriggerValue = value, LastValue = value,
            FirstOccurredAt = occurredAt, LastOccurredAt = occurredAt, RaisedAt = now,
            NotifiedUsers = users, NotifiedRoles = roles, RecipientKeys = IotText.Keys(users, roles),
            Status = acknowledged ? IotEventStatus.Acknowledged : IotEventStatus.Open, AcknowledgedBy = acknowledged ? Actor : null, AcknowledgedAt = acknowledged ? now : null,
            ClientId = device.ClientId, TenantId = device.TenantId, CreatedAt = now, CreatedBy = Actor,
            History = [new IotEventEntry { At = now, Action = IotEventActions.Raised, By = Actor, Remarks = $"{rule.Code}: {condition}" }]
        };
        if (acknowledged) iotEvent.History.Add(new IotEventEntry { At = now, Action = IotEventActions.Acknowledged, By = Actor, Remarks = "Low severity events are acknowledged automatically" });
        CopyDevice(iotEvent, device);

        try
        {
            await MongoTransactions.RunAsync(client, async token =>
            {
                iotEvent.Number ??= await numbers.EventAsync(device.ClientId, token);
                await events.CreateAsync(iotEvent, token);
                await notifier.EventRaisedAsync(iotEvent, token, settings);
            }, cancellationToken);
            return (iotEvent, true);
        }
        catch (MongoException exception) when (IsDuplicate(exception))
        {
            // Another batch raised it first: count this break on that event instead.
            var existing = await events.GetOpenAsync(rule.Id, device.Id, cancellationToken);
            if (existing is not null)
            {
                await events.AddOccurrenceAsync(existing.Id, value, occurredAt, cancellationToken);
            }

            return (existing, false);
        }
    }

    /// <summary>The condition is back soon after the event was resolved: that event is open again instead of a new one.</summary>
    private async Task<bool> ReopenAsync(IotEvent last, IotEventRule rule, IotDevice device, string? value, DateTime occurredAt, DateTime now, CancellationToken cancellationToken)
    {
        last.History.Add(new IotEventEntry { At = now, Action = IotEventActions.Reopened, By = Actor, Remarks = $"Again: {value}" });
        last.Status = IotEventStatus.Open;
        last.OpenKey = IotEventRepository.OpenKeyOf(rule.Id, device.Id);
        last.ResolvedBy = null;
        last.ResolvedAt = null;
        last.Resolution = null;
        last.LastValue = value;
        last.Occurrences++;
        if (occurredAt > last.LastOccurredAt) last.LastOccurredAt = occurredAt;
        try
        {
            return await SaveAsync(last, Actor, now, cancellationToken);
        }
        catch (MongoException exception) when (IsDuplicate(exception))
        {
            return false;   // another batch just raised one
        }
    }

    private async Task<bool> AutoResolveAsync(IotEvent open, string resolution, DateTime at, CancellationToken cancellationToken)
    {
        var current = open;
        for (var attempt = 0; attempt < 3 && current is { Status: not IotEventStatus.Resolved }; attempt++)
        {
            var now = Now();
            Resolve(current, IotEventActions.AutoResolved, resolution, Actor, now);
            if (await SaveAsync(current, Actor, now, cancellationToken))
            {
                return true;
            }

            current = await events.GetByIdAsync(open.Id, cancellationToken);  // acknowledged meanwhile: try again
        }

        return false;
    }

    private static void CopyDevice(IotEvent iotEvent, IotDevice device)
    {
        iotEvent.DeviceId = device.Id;
        iotEvent.DeviceNumber = device.Number;
        iotEvent.DeviceKey = device.DeviceKey;
        iotEvent.DeviceName = device.Name;
        iotEvent.DeviceType = device.DeviceType;
        iotEvent.AssetId ??= device.AssetId;
        iotEvent.AssetCode = device.AssetCode;
        iotEvent.SiteId = device.SiteId;
        iotEvent.SiteName = device.SiteName;
        iotEvent.Location = device.Location;
        iotEvent.SourceModule = device.SourceModule;
        iotEvent.RecordType = device.RecordType;
        iotEvent.RecordId = device.RecordId;
    }

    private static void Resolve(IotEvent iotEvent, string action, string resolution, string by, DateTime now)
    {
        iotEvent.Status = IotEventStatus.Resolved;
        iotEvent.OpenKey = null;
        iotEvent.ResolvedBy = by;
        iotEvent.ResolvedAt = now;
        iotEvent.Resolution = resolution;
        iotEvent.History.Add(new IotEventEntry { At = now, Action = action, By = by, Remarks = resolution });
    }

    private async Task<IotEvent> ForActorAsync(string id, PlatformActor actor, bool canManage, string? clientId, CancellationToken cancellationToken)
    {
        var iotEvent = await events.GetVisibleAsync(id, clientId, cancellationToken) ?? throw PlatformException.NotFound("Event not found.");
        return IsRecipient(iotEvent, actor, canManage) ? iotEvent : throw PlatformException.Forbidden($"{iotEvent.Number} wasn't sent to you.");
    }

    private async Task<bool> SaveAsync(IotEvent iotEvent, string by, DateTime now, CancellationToken cancellationToken)
    {
        var expected = iotEvent.Revision;
        iotEvent.Revision = expected + 1;
        iotEvent.UpdatedAt = now;
        iotEvent.UpdatedBy = by;
        return await events.ReplaceIfRevisionAsync(iotEvent, expected, cancellationToken);
    }

    private async Task SaveOrConflictAsync(IotEvent iotEvent, string by, DateTime now, CancellationToken cancellationToken)
    {
        if (!await SaveAsync(iotEvent, by, now, cancellationToken))
        {
            throw PlatformException.Conflict($"{iotEvent.Number} was changed at the same time; reload it.");
        }
    }

    private static bool IsDuplicate(MongoException exception) => exception switch
    {
        MongoWriteException write => write.WriteError?.Category == ServerErrorCategory.DuplicateKey,
        MongoCommandException command => command.Code == 11000,
        _ => false
    };
}
