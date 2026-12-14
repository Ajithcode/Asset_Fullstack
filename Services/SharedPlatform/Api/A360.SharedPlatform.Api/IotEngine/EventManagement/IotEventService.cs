using A360.Repository.Repositories;
using A360.Repository.Transactions;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.IotEngine.EventManagement;

/// <param name="Severity">Info, Low, Medium, High or Critical.</param>
public sealed record ReportIotEventCommand(
    string? DeviceId, string? Title, string? Message, string? Severity, string? MetricKey, string? Value, string? AssetId, string? Link,
    List<string>? NotifyUsers, List<string>? NotifyRoles, DateTime? OccurredAt);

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
    TimeProvider? clock = null)
{
    public const string Actor = "system (IoT engine)";

    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    /// <summary>
    /// Runs the threshold rules over a device's new readings (oldest first). Returns the events raised.
    /// </summary>
    public async Task<List<IotEvent>> EvaluateAsync(
        IotDevice device, IReadOnlyList<IotReading> readings, IReadOnlyList<IotEventRule> thresholdRules, CancellationToken cancellationToken)
    {
        var raised = new List<IotEvent>();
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

                    var (iotEvent, created) = await RaiseForRuleAsync(rule, device, IotEventKinds.Threshold, value.Unit, shown, reading.Timestamp, null, cancellationToken);
                    open = iotEvent;
                    if (created)
                    {
                        raised.Add(iotEvent!);
                    }
                }
                else
                {
                    await states.ResetAsync(rule.Id, device.Id, reading.Timestamp, cancellationToken);
                    if (open is not null && rule.AutoResolve)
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
        foreach (var rule in (await rules.ActiveAsync(device.ClientId, IotRuleKinds.Offline, cancellationToken)).Where(r => IotRuleEvaluator.AppliesTo(r, device)))
        {
            if (await events.GetOpenAsync(rule.Id, device.Id, cancellationToken) is not null)
            {
                continue;
            }

            var lastSeen = device.LastSeenAt is { } seen ? $"last seen {seen:dd MMM yyyy HH:mm} UTC" : "never seen";
            var (iotEvent, created) = await RaiseForRuleAsync(rule, device, IotEventKinds.Offline, null, lastSeen, Now(), device.OfflineAfterMinutes, cancellationToken);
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
        var iotEvent = new IotEvent
        {
            Id = MongoObjectId.Create(),
            Kind = IotEventKinds.Reported,
            Severity = command.Severity!,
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
            await notifier.EventRaisedAsync(iotEvent, token);
        }, cancellationToken);
        return iotEvent;
    }

    public async Task<IotEvent> AcknowledgeAsync(string id, string? remarks, PlatformActor actor, bool canManage, string? clientId, CancellationToken cancellationToken)
    {
        var iotEvent = await ForActorAsync(id, actor, canManage, clientId, cancellationToken);
        if (iotEvent.Status != IotEventStatus.Open)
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
        IotEventRule rule, IotDevice device, string kind, string? unit, string? value, DateTime occurredAt, int? offlineMinutes, CancellationToken cancellationToken)
    {
        var now = Now();
        var users = IotText.List(rule.NotifyUsers);
        var roles = IotText.List(rule.NotifyRoles);
        var condition = IotRuleEvaluator.Describe(rule, unit, offlineMinutes);
        var iotEvent = new IotEvent
        {
            Id = MongoObjectId.Create(),
            Kind = kind,
            Severity = rule.Severity,
            Title = kind == IotEventKinds.Offline ? $"Device offline: {device.Name} ({device.Number})" : $"{rule.Name}: {device.Name} ({device.Number})",
            Message = kind == IotEventKinds.Offline ? $"{device.Name} sent nothing for {device.OfflineAfterMinutes} min ({value})." : $"{condition}: {value}.",
            RuleId = rule.Id, RuleCode = rule.Code, RuleName = rule.Name, AutoResolve = rule.AutoResolve, OpenKey = IotEventRepository.OpenKeyOf(rule.Id, device.Id),
            MetricKey = rule.MetricKey, Unit = unit, Condition = condition, TriggerValue = value, LastValue = value,
            FirstOccurredAt = occurredAt, LastOccurredAt = occurredAt, RaisedAt = now,
            NotifiedUsers = users, NotifiedRoles = roles, RecipientKeys = IotText.Keys(users, roles),
            Status = IotEventStatus.Open, ClientId = device.ClientId, TenantId = device.TenantId, CreatedAt = now, CreatedBy = Actor,
            History = [new IotEventEntry { At = now, Action = IotEventActions.Raised, By = Actor, Remarks = $"{rule.Code}: {condition}" }]
        };
        CopyDevice(iotEvent, device);

        try
        {
            await MongoTransactions.RunAsync(client, async token =>
            {
                iotEvent.Number ??= await numbers.EventAsync(device.ClientId, token);
                await events.CreateAsync(iotEvent, token);
                await notifier.EventRaisedAsync(iotEvent, token);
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
