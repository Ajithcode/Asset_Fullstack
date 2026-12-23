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
    SlaSetupRepository setups,
    SlaTimeSource times,
    SlaEngineSettings settings,
    TimeProvider? clock = null)
{
    public const string Actor = "system (SLA monitor)";

    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    /// <summary>
    /// Raises the alert for a timer that became At Risk / Breached (inside the clock's transaction) and tells the level of
    /// the escalation matrix it has reached; null when neither the SLA nor the matrix wants a warning.
    /// </summary>
    public async Task<SlaBreach?> RaiseAsync(SlaTracker tracker, SlaTimer timer, string kind, DateTime now, CancellationToken cancellationToken)
    {
        var levels = (await setups.InForceAsync(tracker.ClientId, cancellationToken))?.Escalation ?? [];
        if (kind == SlaBreachKinds.AtRisk && !tracker.Alerts.WarnAtRisk && !levels.Any(l => l.Trigger < 100))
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
        if (kind == SlaBreachKinds.Breached || tracker.Alerts.WarnAtRisk)  // else only the matrix asked for this warning
        {
            await notifier.AlertRaisedAsync(breach, cancellationToken);
        }

        var gone = kind == SlaBreachKinds.Breached ? 100 : timer.AtRiskPercent;
        if (levels.LastOrDefault(l => l.Trigger <= gone) is { } reached) await ApplyLevelAsync(breach, reached, tracker, Actor, now, cancellationToken);
        breach.NextEscalationAt = NextEscalation(breach, levels, tracker, timer, now, await times.ForTrackerAsync(tracker, cancellationToken));
        await breaches.CreateAsync(breach, cancellationToken);
        return breach;
    }

    // ----- escalation matrix -----

    /// <summary>The level after <paramref name="current"/>; refuses when there is none.</summary>
    public static SlaEscalationLevel NextLevel(SlaSetup? setup, int current, string number)
    {
        if (setup is not { Escalation.Count: > 0 }) throw PlatformException.Conflict("The escalation matrix has no levels yet.");
        return setup.Escalation.FirstOrDefault(l => l.Level > current) ?? throw PlatformException.Conflict($"{number} is already at the top escalation level.");
    }

    public static string Describe(SlaEscalationLevel level) => $"Level {level.Level} – {level.Notify} ({level.Channel}): {level.Action}";

    /// <summary>The clock's unresolved alert to act on: a breach before a warning, then the one escalated furthest.</summary>
    public async Task<SlaBreach?> WorstUnresolvedAsync(string trackerId, CancellationToken cancellationToken) =>
        (await breaches.UnresolvedForTrackerAsync(trackerId, null, cancellationToken))
        .OrderByDescending(b => b.Kind == SlaBreachKinds.Breached).ThenByDescending(b => b.EscalationLevel).ThenBy(b => b.DueAt).FirstOrDefault();

    /// <summary>Escalates an alert to the next level by hand.</summary>
    public async Task<(SlaBreach Breach, SlaEscalationLevel Level)> EscalateAsync(
        string id, PlatformActor actor, bool canManage, string? clientId, CancellationToken cancellationToken)
    {
        var breach = await ForActorAsync(id, actor, canManage, clientId, cancellationToken);
        if (breach.Status == SlaBreachStatus.Resolved) throw PlatformException.Conflict($"{breach.Number} is resolved.");
        var setup = await setups.InForceAsync(breach.ClientId, cancellationToken);
        var level = NextLevel(setup, breach.EscalationLevel, breach.Number);
        var tracker = await trackers.GetByIdAsync(breach.TrackerId, cancellationToken);
        if (!await SaveLevelAsync(breach, level, setup!.Escalation, tracker, actor.Name, Now(), cancellationToken))
        {
            throw PlatformException.Conflict($"{breach.Number} was changed at the same time; reload it.");
        }

        return (breach, level);
    }

    /// <summary>
    /// Moves unresolved alerts on to the level whose share of the target's time has gone. A paused clock holds its alerts
    /// back; resolved ones are left alone.
    /// </summary>
    public async Task<int> EscalateDueAsync(CancellationToken cancellationToken)
    {
        var now = Now();
        var escalated = 0;
        foreach (var breach in await breaches.EscalationsDueAsync(now, 500, cancellationToken))
        {
            var levels = (await setups.InForceAsync(breach.ClientId, cancellationToken))?.Escalation ?? [];
            var tracker = await trackers.GetByIdAsync(breach.TrackerId, cancellationToken);
            var timer = tracker?.Timers.FirstOrDefault(t => t.Key == breach.TargetKey);
            var due = tracker is null || timer is null ? null
                : NextEscalation(breach, levels, tracker, timer, now, await times.ForTrackerAsync(tracker, cancellationToken));
            if (due is { } at && at <= now)
            {
                if (await SaveLevelAsync(breach, levels.First(l => l.Level > breach.EscalationLevel), levels, tracker, Actor, now, cancellationToken)) escalated++;
                continue;
            }

            breach.NextEscalationAt = due;  // the clock was paused, or the matrix changed
            await SaveAsync(breach, Actor, now, cancellationToken);
        }

        return escalated;
    }

    /// <summary>Tells a level about a record that has no alert.</summary>
    public Task TellLevelAsync(SlaTracker tracker, SlaEscalationLevel level, CancellationToken cancellationToken)
    {
        var (users, roles) = PeopleOf(level, tracker, null);
        return notifier.EscalatedAsync(
            $"sla-tracker:{tracker.Id}:L{level.Level}:{tracker.Revision}", level, users, roles, $"SLA escalated — {tracker.Reference ?? tracker.Number} {tracker.Title}".TrimEnd(),
            $"{tracker.DefinitionName}: {SlaStatistics.StatusOf(tracker)}. {tracker.Number}.", NotificationEventTypes.SlaAtRisk, NotificationSeverities.Medium,
            tracker.Reference ?? tracker.Number, tracker.AssetId, tracker.Link ?? settings.TrackerLink.Replace("{id}", tracker.Id), tracker.ClientId, tracker.TenantId,
            cancellationToken);
    }

    private async Task<bool> SaveLevelAsync(
        SlaBreach breach, SlaEscalationLevel level, IReadOnlyList<SlaEscalationLevel> levels, SlaTracker? tracker, string by, DateTime now, CancellationToken cancellationToken)
    {
        var timer = tracker?.Timers.FirstOrDefault(t => t.Key == breach.TargetKey);
        var time = tracker is null ? SlaTime.AllHours : await times.ForTrackerAsync(tracker, cancellationToken);
        var revision = breach.Revision;
        var history = breach.History.Count;
        try
        {
            await MongoTransactions.RunAsync(client, async token =>
            {
                breach.Revision = revision;  // the work may run again when the driver retries the transaction
                breach.History.RemoveRange(history, breach.History.Count - history);
                await ApplyLevelAsync(breach, level, tracker, by, now, token);
                breach.NextEscalationAt = tracker is null || timer is null ? null : NextEscalation(breach, levels, tracker, timer, now, time);
                if (!await SaveAsync(breach, by, now, token)) throw new BreachChangedException();  // rolls back: nobody is told
            }, cancellationToken);
            return true;
        }
        catch (BreachChangedException)
        {
            return false;
        }
    }

    /// <summary>Puts the level on the alert and tells its people, who may then act on the alert.</summary>
    private async Task ApplyLevelAsync(SlaBreach breach, SlaEscalationLevel level, SlaTracker? tracker, string by, DateTime now, CancellationToken cancellationToken)
    {
        var (users, roles) = PeopleOf(level, tracker, breach);
        breach.EscalationLevel = level.Level;
        breach.EscalatedAt = now;
        breach.NotifiedUsers = SlaText.List(breach.NotifiedUsers.Concat(users));
        breach.NotifiedRoles = SlaText.List(breach.NotifiedRoles.Concat(roles));
        breach.RecipientKeys = breach.RecipientKeys.Union(SlaText.Keys(users, roles)).ToList();
        breach.History.Add(new SlaBreachEntry { At = now, Action = SlaBreachActions.Escalated, By = by, Remarks = Describe(level) });
        await notifier.EscalatedAsync($"sla-breach:{breach.Id}:L{level.Level}", level, users, roles, SlaNotifier.TitleOf(breach), SlaNotifier.MessageOf(breach),
            SlaNotifier.EventTypeOf(breach), breach.Severity, breach.Reference ?? breach.TrackerNumber, breach.AssetId, SlaNotifier.LinkOf(breach, settings),
            breach.ClientId, breach.TenantId, cancellationToken);
    }

    private static (List<string> Users, List<string> Roles) PeopleOf(SlaEscalationLevel level, SlaTracker? tracker, SlaBreach? breach) =>
        level.Notify != SlaEscalationLevel.Assignees ? ([], [level.Notify])
            : (SlaText.List((tracker?.AssignedUsers ?? []).Concat(breach?.AssignedTo is { } worker ? [worker] : [])), SlaText.List(tracker?.AssignedRoles));

    /// <summary>
    /// When the next level's share of the target's time has gone, counted as the clock counts; none after the last level,
    /// when the target no longer runs, or for a warning once its level would be a breach (that raises its own alert).
    /// </summary>
    private static DateTime? NextEscalation(
        SlaBreach breach, IReadOnlyList<SlaEscalationLevel> levels, SlaTracker tracker, SlaTimer timer, DateTime now, SlaTime time)
    {
        var next = levels.FirstOrDefault(l => l.Level > breach.EscalationLevel);
        if (next is null || timer.Status != SlaTimerStatus.Running || (breach.Kind == SlaBreachKinds.AtRisk && next.Trigger >= 100)) return null;
        var minutes = timer.TargetMinutes * next.Trigger / 100.0 - SlaClock.ElapsedMinutes(tracker, timer, now, time);  // pauses not counted
        return minutes <= 0.1 ? now : time.Add(now, minutes);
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
    /// The alert's details panel: its status (Acknowledged, then In Progress; Resolved resolves it and needs remarks; an
    /// alert can't go back), its description and who works on it (they may then see and act on it).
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
            : SlaBreachBoardStatus.All.FirstOrDefault(s => s.Equals(update.Status.Trim(), StringComparison.OrdinalIgnoreCase))
              ?? throw PlatformException.Invalid("Status is Open, Acknowledged, In Progress or Resolved.");
        if (status is not null && status != SlaBreachBoardStatus.Of(breach))
        {
            if (breach.Status == SlaBreachStatus.Resolved)
            {
                throw PlatformException.Conflict($"{breach.Number} is resolved.");
            }

            switch (status)
            {
                case SlaBreachBoardStatus.Acknowledged when breach.Status == SlaBreachStatus.Open:
                case SlaBreachBoardStatus.InProgress:
                    breach.Status = status;
                    breach.AcknowledgedBy ??= actor.Name;
                    breach.AcknowledgedAt ??= now;
                    breach.History.Add(new SlaBreachEntry { At = now, Action = status, By = actor.Name, Remarks = SlaText.Clean(update.Remarks) });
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

    private sealed class BreachChangedException : Exception;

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
