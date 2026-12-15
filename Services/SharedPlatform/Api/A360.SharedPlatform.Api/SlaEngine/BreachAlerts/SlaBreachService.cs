using A360.Domain.Notifications;
using A360.Repository.Repositories;
using A360.Repository.Transactions;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.SlaEngine.BreachAlerts;

/// <summary>
/// Breach Alerts: raised by the clock when a target becomes At Risk (if the SLA asks for a warning) or is breached, told
/// to the SLA's people and the record's assignees, acknowledged by one of them, and resolved when the target is met or the
/// clock stops (or by hand). A breach can be excluded from compliance with a reason (and reinstated). Every change is
/// conditional on the alert's revision.
/// </summary>
public sealed class SlaBreachService(
    IMongoClient client,
    SlaBreachRepository breaches,
    SlaTrackerRepository trackers,
    SlaNumbers numbers,
    SlaNotifier notifier,
    TimeProvider? clock = null)
{
    public const string Actor = "system (SLA monitor)";

    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    /// <summary>Raises the alert for a timer that became At Risk / Breached (inside the clock's transaction); null when the SLA wants no warning.</summary>
    public async Task<SlaBreach?> RaiseAsync(SlaTracker tracker, SlaTimer timer, string kind, DateTime now, CancellationToken cancellationToken)
    {
        if (kind == SlaBreachKinds.AtRisk && !tracker.Alerts.WarnAtRisk)
        {
            return null;
        }

        var users = SlaText.List(tracker.Alerts.Users.Concat(tracker.Alerts.NotifyAssignees ? tracker.AssignedUsers : []));
        var roles = SlaText.List(tracker.Alerts.Roles.Concat(tracker.Alerts.NotifyAssignees ? tracker.AssignedRoles : []));
        var breach = new SlaBreach
        {
            Id = MongoObjectId.Create(),
            Number = await numbers.BreachAsync(tracker.ClientId, cancellationToken),
            Kind = kind,
            Severity = kind == SlaBreachKinds.Breached ? tracker.Alerts.BreachSeverity : NotificationSeverities.Medium,
            TrackerId = tracker.Id, TrackerNumber = tracker.Number, SourceModule = tracker.SourceModule, RecordType = tracker.RecordType, RecordId = tracker.RecordId,
            Reference = tracker.Reference, Title = tracker.Title, AssetId = tracker.AssetId, Link = tracker.Link,
            DefinitionCode = tracker.DefinitionCode, DefinitionName = tracker.DefinitionName,
            BusinessService = tracker.BusinessService ?? tracker.SourceModule, PriorityLevel = tracker.PriorityLevel, AssignedTo = tracker.AssignedUsers.FirstOrDefault(),
            TargetKey = timer.Key, TargetName = timer.Name, TargetMinutes = timer.TargetMinutes, CalendarCode = tracker.CalendarCode, DueAt = timer.DueAt, RaisedAt = now,
            NotifiedUsers = users, NotifiedRoles = roles, RecipientKeys = SlaText.Keys(users, roles),
            Status = SlaBreachStatus.Open, ClientId = tracker.ClientId, TenantId = tracker.TenantId, CreatedAt = now, CreatedBy = Actor,
            History = [new SlaBreachEntry { At = now, Action = SlaBreachActions.Raised, By = Actor, Remarks = $"{timer.Name} due {timer.DueAt:dd MMM yyyy HH:mm} UTC" }]
        };
        await breaches.CreateAsync(breach, cancellationToken);
        await notifier.AlertRaisedAsync(breach, cancellationToken);
        return breach;
    }

    /// <summary>Resolves the clock's unresolved alerts (of one target, or all) because the target was met or the clock stopped.</summary>
    public async Task<int> ResolveForTrackerAsync(string trackerId, string? targetKey, Func<SlaBreach, string> resolution, string by, DateTime now, CancellationToken cancellationToken)
    {
        var resolved = 0;
        foreach (var breach in await breaches.UnresolvedForTrackerAsync(trackerId, targetKey, cancellationToken))
        {
            var current = breach;
            for (var attempt = 0; attempt < 3 && current is { Status: not SlaBreachStatus.Resolved }; attempt++)
            {
                Resolve(current, resolution(current), by, now);
                if (await SaveAsync(current, by, now, cancellationToken))
                {
                    resolved++;
                    break;
                }

                current = await breaches.GetByIdAsync(breach.Id, cancellationToken);  // acknowledged meanwhile: try again
            }
        }

        return resolved;
    }

    public async Task<SlaBreach> AcknowledgeAsync(string id, string? remarks, PlatformActor actor, bool canManage, string? clientId, CancellationToken cancellationToken)
    {
        var breach = await ForActorAsync(id, actor, canManage, clientId, cancellationToken);
        if (breach.Status != SlaBreachStatus.Open)
        {
            throw PlatformException.Conflict($"{breach.Number} is already {breach.Status?.ToLowerInvariant()}.");
        }

        var now = Now();
        breach.Status = SlaBreachStatus.Acknowledged;
        breach.AcknowledgedBy = actor.Name;
        breach.AcknowledgedAt = now;
        breach.History.Add(new SlaBreachEntry { At = now, Action = SlaBreachActions.Acknowledged, By = actor.Name, Remarks = SlaText.Clean(remarks) });
        await SaveOrConflictAsync(breach, actor.Name, now, cancellationToken);
        return breach;
    }

    public async Task<SlaBreach> ResolveAsync(string id, string resolution, PlatformActor actor, bool canManage, string? clientId, CancellationToken cancellationToken)
    {
        var breach = await ForActorAsync(id, actor, canManage, clientId, cancellationToken);
        if (breach.Status == SlaBreachStatus.Resolved)
        {
            throw PlatformException.Conflict($"{breach.Number} is already resolved.");
        }

        var now = Now();
        Resolve(breach, resolution, actor.Name, now);
        await SaveOrConflictAsync(breach, actor.Name, now, cancellationToken);
        return breach;
    }

    /// <summary>
    /// The alert's details panel: its status (In Progress acknowledges it, Resolved resolves it and needs remarks; an alert
    /// can't go back to Open), its description and who works on it (they may then see and act on it).
    /// </summary>
    public async Task<SlaBreach> UpdateAsync(
        string id, SlaBreachUpdate update, PlatformActor actor, bool canManage, string? clientId, CancellationToken cancellationToken)
    {
        var breach = await ForActorAsync(id, actor, canManage, clientId, cancellationToken);
        var now = Now();
        var changed = false;

        if (update.Description is not null)
        {
            var description = SlaText.Clean(update.Description);
            if (description?.Length > 2000) throw PlatformException.Invalid("Description is at most 2000 characters.");
            if (description is null) throw PlatformException.Invalid("Description is required.");
            if (description != breach.Description)
            {
                breach.Description = description;
                breach.History.Add(new SlaBreachEntry { At = now, Action = "Updated", By = actor.Name, Remarks = "Description changed" });
                changed = true;
            }
        }

        if (update.AssigneeKey is { } assignee && !assignee.Equals(breach.AssignedTo, StringComparison.OrdinalIgnoreCase))
        {
            breach.AssignedTo = assignee;
            breach.AssignedToName = update.AssigneeName;
            var key = "user:" + assignee.Trim().ToLowerInvariant();
            if (!breach.RecipientKeys.Contains(key)) breach.RecipientKeys.Add(key);
            breach.History.Add(new SlaBreachEntry { At = now, Action = "Assigned", By = actor.Name, Remarks = update.AssigneeName ?? assignee });
            changed = true;
        }

        var status = update.Status is null ? null
            : SlaBreachBoardStatus.All.Append(SlaBreachStatus.Acknowledged).FirstOrDefault(s => s.Equals(update.Status.Trim(), StringComparison.OrdinalIgnoreCase))
              ?? throw PlatformException.Invalid("Status is Open, In Progress or Resolved.");
        if (status == SlaBreachStatus.Acknowledged) status = SlaBreachBoardStatus.InProgress;
        var unchanged = status is null
                        || (status == SlaBreachBoardStatus.Open && breach.Status == SlaBreachStatus.Open)
                        || (status == SlaBreachBoardStatus.InProgress && breach.Status == SlaBreachStatus.Acknowledged)
                        || (status == SlaBreachBoardStatus.Resolved && breach.Status == SlaBreachStatus.Resolved)
                        || (status == SlaBreachBoardStatus.AtRisk && SlaBreachBoardStatus.Of(breach) == SlaBreachBoardStatus.AtRisk);
        if (!unchanged)
        {
            if (breach.Status == SlaBreachStatus.Resolved)
            {
                throw PlatformException.Conflict($"{breach.Number} is resolved.");
            }

            switch (status)
            {
                case SlaBreachBoardStatus.InProgress when breach.Status == SlaBreachStatus.Open:
                    breach.Status = SlaBreachStatus.Acknowledged;
                    breach.AcknowledgedBy = actor.Name;
                    breach.AcknowledgedAt = now;
                    breach.History.Add(new SlaBreachEntry { At = now, Action = SlaBreachActions.Acknowledged, By = actor.Name, Remarks = SlaText.Clean(update.Remarks) });
                    break;
                case SlaBreachBoardStatus.Resolved:
                    Resolve(breach, SlaText.Clean(update.Remarks) ?? throw PlatformException.Invalid("Say how it was resolved (Remarks)."), actor.Name, now);
                    break;
                case SlaBreachBoardStatus.AtRisk:
                    throw PlatformException.Invalid("At Risk is set by the SLA monitor.");
                default:
                    throw PlatformException.Conflict($"{breach.Number} can't go back to {status}.");
            }

            changed = true;
        }

        if (changed)
        {
            await SaveOrConflictAsync(breach, actor.Name, now, cancellationToken);
        }

        return breach;
    }

    /// <summary>Leaves the breach out of compliance (reports count the target as met), on the alert and on the clock's timer.</summary>
    public Task<SlaBreach> ExcludeAsync(string id, string reason, PlatformActor actor, string? clientId, CancellationToken cancellationToken) =>
        SetExcludedAsync(id, reason, actor, clientId, true, cancellationToken);

    /// <summary>Counts an excluded breach again.</summary>
    public Task<SlaBreach> ReinstateAsync(string id, string? remarks, PlatformActor actor, string? clientId, CancellationToken cancellationToken) =>
        SetExcludedAsync(id, remarks, actor, clientId, false, cancellationToken);

    private async Task<SlaBreach> SetExcludedAsync(string id, string? reason, PlatformActor actor, string? clientId, bool excluded, CancellationToken cancellationToken)
    {
        var breach = await breaches.GetVisibleAsync(id, clientId, cancellationToken) ?? throw PlatformException.NotFound("Breach alert not found.");
        if (breach.Kind != SlaBreachKinds.Breached)
        {
            throw PlatformException.Conflict($"{breach.Number} is an At Risk warning; only breaches count against compliance.");
        }

        if (breach.Excluded == excluded)
        {
            throw PlatformException.Conflict(excluded ? $"{breach.Number} is already excluded." : $"{breach.Number} isn't excluded.");
        }

        var now = Now();
        breach.Excluded = excluded;
        breach.ExcludedBy = excluded ? actor.Name : null;
        breach.ExclusionReason = excluded ? reason : null;
        breach.History.Add(new SlaBreachEntry
        {
            At = now, Action = excluded ? SlaBreachActions.Excluded : "Reinstated", By = actor.Name, Remarks = reason
        });

        var revision = breach.Revision;
        await MongoTransactions.RunAsync(client, async token =>
        {
            breach.Revision = revision;  // the work may run again when the driver retries the transaction
            await SaveOrConflictAsync(breach, actor.Name, now, token);
            for (var attempt = 0; ; attempt++)
            {
                var tracker = await trackers.GetByIdAsync(breach.TrackerId, token);
                var timer = tracker?.Timers.FirstOrDefault(t => t.Key == breach.TargetKey);
                if (tracker is null || timer is null)
                {
                    return;
                }

                var expected = tracker.Revision;
                timer.Excluded = excluded;
                timer.ExclusionReason = excluded ? reason : null;
                tracker.History.Add(new SlaTrackerEntry
                {
                    At = now, Action = excluded ? SlaTrackerActions.Excluded : "Reinstated", TargetKey = timer.Key, By = actor.Name,
                    Remarks = $"{breach.Number}" + (reason is null ? "" : $": {reason}")
                });
                tracker.Revision = expected + 1;
                tracker.UpdatedAt = now;
                tracker.UpdatedBy = actor.Name;
                if (await trackers.ReplaceIfRevisionAsync(tracker, expected, token))
                {
                    return;
                }

                if (attempt == 2)
                {
                    throw PlatformException.Conflict($"{tracker.Number} is changing right now; try again.");
                }
            }
        }, cancellationToken);
        return breach;
    }

    /// <summary>The person may act on the alert: they (or a role of theirs) were told about it, or they manage SLAs.</summary>
    public static bool IsRecipient(SlaBreach breach, PlatformActor actor, bool canManage) =>
        canManage || actor.FullAccess || breach.RecipientKeys.Intersect(actor.AssigneeKeys, StringComparer.OrdinalIgnoreCase).Any();

    private async Task<SlaBreach> ForActorAsync(string id, PlatformActor actor, bool canManage, string? clientId, CancellationToken cancellationToken)
    {
        var breach = await breaches.GetVisibleAsync(id, clientId, cancellationToken) ?? throw PlatformException.NotFound("Breach alert not found.");
        return IsRecipient(breach, actor, canManage) ? breach : throw PlatformException.Forbidden($"{breach.Number} wasn't sent to you.");
    }

    private static void Resolve(SlaBreach breach, string resolution, string by, DateTime now)
    {
        breach.Status = SlaBreachStatus.Resolved;
        breach.ResolvedBy = by;
        breach.ResolvedAt = now;
        breach.Resolution = resolution;
        breach.History.Add(new SlaBreachEntry { At = now, Action = SlaBreachActions.Resolved, By = by, Remarks = resolution });
    }

    private async Task<bool> SaveAsync(SlaBreach breach, string by, DateTime now, CancellationToken cancellationToken)
    {
        var expected = breach.Revision;
        breach.Revision = expected + 1;
        breach.UpdatedAt = now;
        breach.UpdatedBy = by;
        return await breaches.ReplaceIfRevisionAsync(breach, expected, cancellationToken);
    }

    private async Task SaveOrConflictAsync(SlaBreach breach, string by, DateTime now, CancellationToken cancellationToken)
    {
        if (!await SaveAsync(breach, by, now, cancellationToken))
        {
            throw PlatformException.Conflict($"{breach.Number} was changed at the same time; reload it.");
        }
    }
}

/// <summary>Changes to an alert from its details panel; null: unchanged. The assignee is an active user found by the caller.</summary>
public sealed record SlaBreachUpdate(string? Status, string? Description, string? AssigneeKey, string? AssigneeName, string? Remarks);
