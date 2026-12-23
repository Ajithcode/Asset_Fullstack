using A360.Repository.Repositories;
using A360.Repository.Transactions;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.SlaEngine.Monitoring;

/// <summary>A module asks for a record's SLA clock to start.</summary>
public sealed record StartSlaCommand(
    string? SourceModule,
    string? RecordType,
    string? RecordId,
    string? Reference,
    string? Title,
    string? AssetId,
    string? Link,
    Dictionary<string, string>? Data,
    List<string>? AssignedUsers,
    List<string>? AssignedRoles,
    string? DefinitionCode,
    DateTime? StartedAt);

/// <param name="Tracked">False when no active SLA covers the record (nothing was started).</param>
/// <param name="AlreadyRunning">The record already had an open clock, which is returned unchanged.</param>
public sealed record SlaStartResult(bool Tracked, bool AlreadyRunning, SlaTracker? Tracker, string? Message);

/// <summary>
/// Something that happened to the record: Paused (waiting on the customer, parts …), Resumed, Met (a target, or every
/// running one when no target is named), Reassigned, Completed (every running target met now) or Cancelled.
/// <see cref="At"/> lets a module report when a target was really met (not in the future, not before the clock started).
/// </summary>
public sealed record SlaActionCommand(string? Action, string? TargetKey, DateTime? At, string? Reason, List<string>? Users, List<string>? Roles);

public sealed record SlaScanResult(int Due, int Changed, int AtRisk, int Breached, int Escalated = 0);

/// <summary>
/// Monitoring: starts a record's clock under the SLA that covers it, applies what the module reports (pause, resume,
/// met, reassign, complete, cancel) and moves running timers On Track → At Risk → Breached, raising the breach alerts in
/// the same transaction. Every change is conditional on the clock's revision, so the monitor and the module never
/// overwrite each other (a change that loses is retried on a fresh copy).
/// </summary>
public sealed class SlaTrackerService(
    IMongoClient client,
    SlaPolicyRepository definitions,
    SlaTrackerRepository trackers,
    SlaBreachService breaches,
    SlaNumbers numbers,
    SlaTimeSource times,
    SlaEngineSettings settings,
    SlaSetupRepository setups,
    TimeProvider? clock = null)
{
    public const string MonitorActor = SlaBreachService.Actor;
    private const int BatchSize = 500;

    private sealed record Resolution(string? TargetKey, Func<SlaBreach, string> Text);

    private sealed record Change(IReadOnlyList<SlaTransition> Transitions, IReadOnlyList<Resolution> Resolutions);

    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    /// <summary>The SLA named by <paramref name="code"/> (if active), else the best active one whose conditions hold.</summary>
    public async Task<SlaPolicy?> FindDefinitionAsync(
        string? clientId, string sourceModule, string recordType, IReadOnlyDictionary<string, string> data, string? code, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(code))
        {
            return await definitions.GetByCodeAsync(code.Trim(), clientId, cancellationToken) is { Status: SlaPolicyStatus.Active } named ? named : null;
        }

        return (await definitions.CandidatesAsync(clientId, sourceModule, recordType, cancellationToken))
            .FirstOrDefault(d => PriorityMatches(d, data) && SlaConditionMatcher.Matches(d, data))
            ?? DefaultPolicy(await setups.InForceAsync(clientId, cancellationToken), sourceModule, recordType, data);
    }

    public const string DefaultCode = "DEFAULT";

    /// <summary>The saved targets of the record's priority (SLA Rules &amp; Targets) as an SLA, for a record no SLA covers; null when there are none.</summary>
    private SlaPolicy? DefaultPolicy(SlaSetup? setup, string sourceModule, string recordType, IReadOnlyDictionary<string, string> data) =>
        data.TryGetValue("priority", out var priority) && setup?.TargetFor(priority) is { } target
            ? new SlaPolicy
            {
                Id = setup.Id, Code = DefaultCode, Name = $"Default targets – {target.Priority}", Status = SlaPolicyStatus.Active, SourceModule = sourceModule,
                RecordType = recordType, ApplicableTo = [recordType], PriorityLevel = target.Priority, ClientId = setup.ClientId,
                BusinessService = settings.BusinessServices.FirstOrDefault(b => b.StartsWith(recordType, StringComparison.OrdinalIgnoreCase)),
                Targets =
                [
                    new SlaTargetDefinition { Key = SlaTargetKeys.Response, Name = "Response", TargetMinutes = target.ResponseMinutes },
                    new SlaTargetDefinition { Key = SlaTargetKeys.Resolution, Name = "Resolution", TargetMinutes = target.ResolutionMinutes }
                ]
            }
            : null;

    /// <summary>An SLA for one priority covers only records whose data says that priority.</summary>
    public static bool PriorityMatches(SlaPolicy definition, IReadOnlyDictionary<string, string> data) =>
        definition.PriorityLevel is null
        || (data.TryGetValue("priority", out var priority) && string.Equals(priority?.Trim(), definition.PriorityLevel, StringComparison.OrdinalIgnoreCase));

    /// <summary>The record's priority: its data's (in the usual spelling when it is a known level), else the SLA's.</summary>
    public static string? PriorityOf(SlaPolicy definition, IReadOnlyDictionary<string, string> data) =>
        data.TryGetValue("priority", out var priority) && SlaText.Clean(priority) is { } given
            ? SlaPriorityLevels.All.FirstOrDefault(p => p.Equals(given, StringComparison.OrdinalIgnoreCase)) ?? (given.Length > 50 ? given[..50] : given)
            : definition.PriorityLevel;

    public async Task<SlaStartResult> StartAsync(StartSlaCommand command, PlatformActor actor, string? clientId, string? tenantId, CancellationToken cancellationToken)
    {
        var now = Now();
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(command.SourceModule) || command.SourceModule.Trim().Length > 100) errors.Add("SourceModule is required (at most 100 characters).");
        if (string.IsNullOrWhiteSpace(command.RecordType) || command.RecordType.Trim().Length > 100) errors.Add("RecordType is required (at most 100 characters).");
        if (string.IsNullOrWhiteSpace(command.RecordId) || command.RecordId.Trim().Length > 200) errors.Add("RecordId is required (at most 200 characters).");
        if (command.Title?.Length > 300) errors.Add("Title is at most 300 characters.");
        if ((command.AssignedUsers?.Count ?? 0) + (command.AssignedRoles?.Count ?? 0) > 100) errors.Add("At most 100 assigned users and roles.");
        if (command.StartedAt is { } requested && (requested.ToUniversalTime() > now.AddMinutes(5) || requested.ToUniversalTime() < now.AddDays(-90)))
            errors.Add("StartedAt is at most 90 days ago and not in the future.");
        errors.AddRange(SlaText.CheckData(command.Data));
        if (errors.Count > 0)
        {
            throw PlatformException.Invalid(string.Join(" ", errors));
        }

        var module = command.SourceModule!.Trim();
        var recordType = command.RecordType!.Trim();
        var recordId = command.RecordId!.Trim();
        if (await trackers.GetByRecordAsync(clientId, module, recordType, recordId, true, cancellationToken) is { } open)
        {
            return new SlaStartResult(true, true, open, $"{open.Number} is already timing this record.");
        }

        var data = new Dictionary<string, string>((command.Data ?? []).Where(d => d.Value is not null), StringComparer.OrdinalIgnoreCase);
        var definition = await FindDefinitionAsync(clientId, module, recordType, data, command.DefinitionCode, cancellationToken);
        if (definition is null)
        {
            return new SlaStartResult(false, false, null, string.IsNullOrWhiteSpace(command.DefinitionCode)
                ? $"No active SLA covers {module} {recordType} records like this one."
                : $"There is no active SLA {command.DefinitionCode.Trim()}.");
        }

        var start = command.StartedAt?.ToUniversalTime() is { } startedAt && startedAt < now ? startedAt : now;
        var setup = await setups.InForceAsync(clientId, cancellationToken);
        var priority = PriorityOf(definition, data);
        var defaults = setup?.TargetFor(priority);
        var (time, calendarWarning) = await times.ForAsync(SlaTimeSource.CalendarOf(definition, setup), clientId, cancellationToken);
        var users = SlaText.List(command.AssignedUsers);
        var roles = SlaText.List(command.AssignedRoles);
        var tracker = new SlaTracker
        {
            Id = MongoObjectId.Create(),
            Number = await numbers.TrackerAsync(clientId, cancellationToken),
            SourceModule = module, RecordType = recordType, RecordId = recordId, Reference = SlaText.Clean(command.Reference), Title = SlaText.Clean(command.Title),
            AssetId = SlaText.Clean(command.AssetId), Link = SlaText.Clean(command.Link),
            Data = new Dictionary<string, string>(data, StringComparer.Ordinal),
            AssignedUsers = users, AssignedRoles = roles, AssigneeKeys = SlaText.Keys(users, roles),
            DefinitionId = definition.Id, DefinitionCode = definition.Code, DefinitionName = definition.Name, CalendarCode = time.CalendarCode,
            BusinessService = definition.BusinessService ?? module, PriorityLevel = priority, PauseOnHold = defaults?.PauseOnHold ?? true,
            Alerts = new SlaAlertSettings
            {
                NotifyAssignees = definition.Alerts.NotifyAssignees, Users = [.. definition.Alerts.Users], Roles = [.. definition.Alerts.Roles],
                WarnAtRisk = definition.Alerts.WarnAtRisk, BreachSeverity = definition.Alerts.BreachSeverity
            },
            StartedAt = start,
            Timers = definition.Targets.Select(t => SlaClock.NewTimer(t, start, defaults?.AtRiskPercent ?? settings.DefaultAtRiskPercent, time)).ToList(),
            Status = SlaTrackerStatus.Running, IsOpen = true, ClientId = clientId, TenantId = tenantId, CreatedAt = now, CreatedBy = actor.Name,
            UpdatedAt = now, UpdatedBy = actor.Name,
            History =
            [
                new SlaTrackerEntry
                {
                    At = now, Action = SlaTrackerActions.Started, By = actor.Name,
                    Remarks = $"{definition.Code} {definition.Name}" + (time.CalendarCode is { } calendar ? $", working hours of {calendar}" : ", every hour")
                             + (calendarWarning is null ? "" : $" ({calendarWarning})")
                }
            ]
        };
        var transitions = SlaClock.Evaluate(tracker, now);  // started in the past: may already be at risk or late
        Record(tracker, transitions, now);

        try
        {
            await MongoTransactions.RunAsync(client, async token =>
            {
                await trackers.CreateAsync(tracker, token);
                foreach (var transition in transitions)
                {
                    await breaches.RaiseAsync(tracker, transition.Timer, KindOf(transition), now, token);
                }
            }, cancellationToken);
        }
        catch (MongoException exception) when (IsDuplicateKey(exception))
        {
            // Started by a parallel call meanwhile.
            var existing = await trackers.GetByRecordAsync(clientId, module, recordType, recordId, true, cancellationToken)
                           ?? throw PlatformException.Conflict("The record's SLA clock is starting right now; try again.");
            return new SlaStartResult(true, true, existing, $"{existing.Number} is already timing this record.");
        }

        return new SlaStartResult(true, false, tracker, null);
    }

    public Task<SlaTracker> ActAsync(string trackerId, SlaActionCommand command, PlatformActor actor, string? clientId, CancellationToken cancellationToken) =>
        ApplyAsync(token => trackers.GetVisibleAsync(trackerId, clientId, token), command, actor, cancellationToken);

    public Task<SlaTracker> ActOnRecordAsync(
        string sourceModule, string recordType, string recordId, SlaActionCommand command, PlatformActor actor, string? clientId, CancellationToken cancellationToken) =>
        ApplyAsync(token => trackers.GetByRecordAsync(clientId, sourceModule.Trim(), recordType.Trim(), recordId.Trim(), true, token), command, actor, cancellationToken);

    /// <summary>Moves every due clock's timers on and raises their alerts.</summary>
    public async Task<SlaScanResult> ScanAsync(CancellationToken cancellationToken)
    {
        var now = Now();
        var due = await trackers.DueAsync(now, BatchSize, cancellationToken);
        int changed = 0, atRisk = 0, breached = 0;
        foreach (var tracker in due)
        {
            var expected = tracker.Revision;
            var transitions = SlaClock.Evaluate(tracker, now);
            Record(tracker, transitions, now);
            if (await SaveAsync(tracker, expected, new Change(transitions, []), MonitorActor, now, cancellationToken))
            {
                changed++;
                atRisk += transitions.Count(t => t.State == SlaStates.AtRisk);
                breached += transitions.Count(t => t.State == SlaStates.Breached);
            }
        }

        return new SlaScanResult(due.Count, changed, atRisk, breached, await breaches.EscalateDueAsync(cancellationToken));
    }

    /// <summary>
    /// Tells the next level of the escalation matrix about a record: through its worst unresolved alert, or when it has
    /// none (still in time), on the clock itself.
    /// </summary>
    public async Task<(SlaTracker Tracker, SlaEscalationLevel Level)> EscalateAsync(string id, PlatformActor actor, string? clientId, CancellationToken cancellationToken)
    {
        var tracker = await trackers.GetVisibleAsync(id, clientId, cancellationToken) ?? throw PlatformException.NotFound("SLA clock not found.");
        if (!tracker.IsOpen) throw PlatformException.Conflict($"{tracker.Number} is {tracker.Status?.ToLowerInvariant()}.");
        if ((await breaches.WorstUnresolvedAsync(tracker.Id, cancellationToken))?.Id is { } alert)
        {
            return (tracker, (await breaches.EscalateAsync(alert, actor, true, clientId, cancellationToken)).Level);
        }

        var level = SlaBreachService.NextLevel(await setups.InForceAsync(tracker.ClientId, cancellationToken), tracker.EscalationLevel, tracker.Number);
        var now = Now();
        var expected = tracker.Revision;
        var saved = false;
        await MongoTransactions.RunAsync(client, async token =>
        {
            tracker.EscalationLevel = level.Level;
            tracker.Revision = expected + 1;
            tracker.UpdatedAt = now;
            tracker.UpdatedBy = actor.Name;
            if (!tracker.History.Any(h => h.Action == SlaTrackerActions.Escalated && h.At == now))  // the work may run again on a retry
            {
                tracker.History.Add(new SlaTrackerEntry { At = now, Action = SlaTrackerActions.Escalated, By = actor.Name, Remarks = SlaBreachService.Describe(level) });
            }

            saved = await trackers.ReplaceIfRevisionAsync(tracker, expected, token);
            if (saved) await breaches.TellLevelAsync(tracker, level, token);
        }, cancellationToken);
        return saved ? (tracker, level) : throw PlatformException.Conflict($"{tracker.Number} is changing right now; try again.");
    }

    private async Task<SlaTracker> ApplyAsync(
        Func<CancellationToken, Task<SlaTracker?>> load, SlaActionCommand command, PlatformActor actor, CancellationToken cancellationToken)
    {
        var action = SlaTrackerActions.ModuleActions.FirstOrDefault(a => a.Equals(command.Action?.Trim(), StringComparison.OrdinalIgnoreCase))
                     ?? (command.Action?.Trim().ToLowerInvariant() switch { "pause" => SlaTrackerActions.Paused, "resume" => SlaTrackerActions.Resumed,
                         "meet" => SlaTrackerActions.Met, "reassign" => SlaTrackerActions.Reassigned, "complete" => SlaTrackerActions.Completed,
                         "cancel" => SlaTrackerActions.Cancelled, _ => null })
                     ?? throw PlatformException.Invalid($"Action is one of {string.Join(", ", SlaTrackerActions.ModuleActions)}.");

        for (var attempt = 0; attempt < 3; attempt++)
        {
            var tracker = await load(cancellationToken) ?? throw PlatformException.NotFound("There is no open SLA clock for this record.");
            if (!tracker.IsOpen)
            {
                throw PlatformException.Conflict($"{tracker.Number} is {tracker.Status?.ToLowerInvariant()}.");
            }

            var now = Now();
            var expected = tracker.Revision;
            var time = await times.ForTrackerAsync(tracker, cancellationToken);
            var change = Apply(tracker, action, command, actor.Name, now, time);
            if (await SaveAsync(tracker, expected, change, actor.Name, now, cancellationToken))
            {
                return tracker;
            }
        }

        throw PlatformException.Conflict("The SLA clock is changing right now; try again.");
    }

    /// <summary>Applies the action to the clock in memory; throws <see cref="PlatformException"/> when it doesn't fit.</summary>
    private static Change Apply(SlaTracker tracker, string action, SlaActionCommand command, string by, DateTime now, SlaTime time)
    {
        var transitions = new List<SlaTransition>();
        var resolutions = new List<Resolution>();
        var reason = SlaText.Clean(command.Reason);
        string? remarks = reason;
        string? targetKey = null;

        switch (action)
        {
            case SlaTrackerActions.Paused:
                if (tracker.Status == SlaTrackerStatus.Paused) throw PlatformException.Conflict($"{tracker.Number} is already paused.");
                transitions.AddRange(SlaClock.Evaluate(tracker, now));  // what happened up to now still counts
                if (!tracker.PauseOnHold)
                {
                    action = SlaTrackerActions.OnHold;
                    remarks = $"The clock keeps running for {tracker.PriorityLevel} priority" + (reason is null ? "" : $" — {reason}");
                    break;
                }

                SlaClock.Pause(tracker, now, reason);
                break;

            case SlaTrackerActions.Resumed when !tracker.PauseOnHold && tracker.Status != SlaTrackerStatus.Paused:
                action = SlaTrackerActions.OffHold;
                transitions.AddRange(SlaClock.Evaluate(tracker, now));
                break;

            case SlaTrackerActions.Resumed:
                if (tracker.Status != SlaTrackerStatus.Paused) throw PlatformException.Conflict($"{tracker.Number} isn't paused.");
                remarks = $"Paused {SlaText.Duration((now - tracker.PausedAt!.Value).TotalMinutes)}" + (tracker.PauseReason is { } why ? $" ({why})" : "");
                SlaClock.Resume(tracker, now, time);
                transitions.AddRange(SlaClock.Evaluate(tracker, now));
                break;

            case SlaTrackerActions.Met:
            {
                var at = command.At?.ToUniversalTime() ?? now;
                if (at > now.AddMinutes(1)) throw PlatformException.Invalid("A target can't be met in the future.");
                var running = tracker.Timers.Where(t => t.Status == SlaTimerStatus.Running).ToList();
                List<SlaTimer> met;
                if (string.IsNullOrWhiteSpace(command.TargetKey))
                {
                    met = running;
                }
                else
                {
                    targetKey = command.TargetKey.Trim().ToLowerInvariant();
                    var timer = tracker.Timers.FirstOrDefault(t => t.Key == targetKey)
                                ?? throw PlatformException.Invalid($"{tracker.DefinitionCode} has no target \"{targetKey}\" (it has {string.Join(", ", tracker.Timers.Select(t => t.Key))}).");
                    if (timer.Status != SlaTimerStatus.Running) throw PlatformException.Conflict($"{timer.Name} is already {timer.Status.ToLowerInvariant()}.");
                    met = [timer];
                }

                if (met.Count == 0) throw PlatformException.Conflict($"{tracker.Number} has no running target.");
                if (met.Any(t => at < t.StartedAt)) throw PlatformException.Invalid("A target can't be met before its clock started.");
                foreach (var timer in met)
                {
                    SlaClock.Meet(tracker, timer, at, time);
                    var late = timer.Outcome == SlaOutcomes.Breached;
                    resolutions.Add(new Resolution(timer.Key, breach =>
                        $"{timer.Name} met {at:dd MMM yyyy HH:mm} UTC" + (late ? $", {SlaText.Duration((at - timer.DueAt).TotalMinutes)} late." : " in time.")));
                    tracker.History.Add(new SlaTrackerEntry
                    {
                        At = now, Action = SlaTrackerActions.Met, TargetKey = timer.Key, By = by,
                        Remarks = $"{(late ? "Late" : "In time")} after {SlaText.Duration(timer.ElapsedMinutes ?? 0)}{(time.CalendarCode is null ? "" : " of working time")}"
                                  + (reason is null ? "" : $" — {reason}")
                    });
                }

                transitions.AddRange(SlaClock.Evaluate(tracker, now));
                if (tracker.Timers.All(t => t.Status != SlaTimerStatus.Running))
                {
                    Close(tracker, SlaTrackerStatus.Completed, now);
                    tracker.History.Add(new SlaTrackerEntry { At = now, Action = SlaTrackerActions.Completed, By = by, Remarks = "Every target is met." });
                }

                return Finish(tracker, transitions, resolutions, now, null, null, null);
            }

            case SlaTrackerActions.Reassigned:
            {
                var users = SlaText.List(command.Users);
                var roles = SlaText.List(command.Roles);
                if (users.Count + roles.Count == 0) throw PlatformException.Invalid("Name the users or roles the record is assigned to now.");
                if (users.Count + roles.Count > 100) throw PlatformException.Invalid("At most 100 assigned users and roles.");
                remarks = $"{Describe(tracker.AssignedUsers, tracker.AssignedRoles)} → {Describe(users, roles)}";
                tracker.AssignedUsers = users;
                tracker.AssignedRoles = roles;
                tracker.AssigneeKeys = SlaText.Keys(users, roles);
                transitions.AddRange(SlaClock.Evaluate(tracker, now));
                break;
            }

            case SlaTrackerActions.Completed:
                foreach (var timer in tracker.Timers.Where(t => t.Status == SlaTimerStatus.Running).ToList())
                {
                    SlaClock.Meet(tracker, timer, now, time);
                }

                Close(tracker, SlaTrackerStatus.Completed, now);
                resolutions.Add(new Resolution(null, _ => "The record was completed."));
                break;

            case SlaTrackerActions.Cancelled:
                foreach (var timer in tracker.Timers.Where(t => t.Status == SlaTimerStatus.Running))
                {
                    SlaClock.Cancel(timer);
                }

                Close(tracker, SlaTrackerStatus.Cancelled, now);
                resolutions.Add(new Resolution(null, _ => "The SLA clock was cancelled" + (reason is null ? "." : $": {reason}")));
                break;
        }

        return Finish(tracker, transitions, resolutions, now, action, by, remarks, targetKey);
    }

    private static Change Finish(
        SlaTracker tracker, List<SlaTransition> transitions, List<Resolution> resolutions, DateTime now, string? action, string? by, string? remarks,
        string? targetKey = null)
    {
        if (action is not null)
        {
            tracker.History.Add(new SlaTrackerEntry { At = now, Action = action, TargetKey = targetKey, By = by!, Remarks = remarks });
        }

        Record(tracker, transitions, now);
        return new Change(transitions, resolutions);
    }

    private static void Close(SlaTracker tracker, string status, DateTime now)
    {
        tracker.Status = status;
        tracker.IsOpen = false;
        tracker.CompletedAt = now;
        tracker.PausedAt = null;
        SlaClock.Refresh(tracker);
    }

    /// <summary>Saves the clock if unchanged since read, raising and resolving its alerts in the same transaction.</summary>
    private async Task<bool> SaveAsync(SlaTracker tracker, long expected, Change change, string by, DateTime now, CancellationToken cancellationToken)
    {
        try
        {
            await MongoTransactions.RunAsync(client, async token =>
            {
                tracker.Revision = expected + 1;
                tracker.UpdatedAt = now;
                tracker.UpdatedBy = by;
                if (!await trackers.ReplaceIfRevisionAsync(tracker, expected, token))
                {
                    throw new TrackerChangedException();
                }

                foreach (var transition in change.Transitions)
                {
                    await breaches.RaiseAsync(tracker, transition.Timer, KindOf(transition), now, token);
                }

                foreach (var resolution in change.Resolutions)
                {
                    await breaches.ResolveForTrackerAsync(tracker.Id, resolution.TargetKey, resolution.Text, by, now, token);
                }
            }, cancellationToken);
            return true;
        }
        catch (TrackerChangedException)
        {
            return false;
        }
    }

    private static void Record(SlaTracker tracker, IEnumerable<SlaTransition> transitions, DateTime now)
    {
        foreach (var transition in transitions)
        {
            tracker.History.Add(new SlaTrackerEntry
            {
                At = now, Action = transition.State == SlaStates.Breached ? SlaTrackerActions.Breached : SlaTrackerActions.AtRisk, TargetKey = transition.Timer.Key,
                By = MonitorActor,
                Remarks = transition.State == SlaStates.Breached
                    ? $"{transition.Timer.Name} was due {transition.Timer.DueAt:dd MMM yyyy HH:mm} UTC"
                    : $"{transition.Timer.Name} is due {transition.Timer.DueAt:dd MMM yyyy HH:mm} UTC"
            });
        }
    }

    private static string KindOf(SlaTransition transition) => transition.State == SlaStates.Breached ? SlaBreachKinds.Breached : SlaBreachKinds.AtRisk;

    private static string Describe(IEnumerable<string> users, IEnumerable<string> roles)
    {
        var text = string.Join(", ", users.Concat(roles.Select(r => $"role {r}")));
        return text.Length == 0 ? "nobody" : text;
    }

    private static bool IsDuplicateKey(MongoException exception) =>
        exception is MongoWriteException { WriteError.Category: ServerErrorCategory.DuplicateKey }
        || exception is MongoCommandException { Code: 11000 };

    private sealed class TrackerChangedException : Exception;
}

public sealed class SlaMonitorWorker(IServiceScopeFactory scopes, SlaEngineSettings settings, ILogger<SlaMonitorWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.MonitorEnabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var result = await scope.ServiceProvider.GetRequiredService<SlaTrackerService>().ScanAsync(stoppingToken);
                if (result.Changed > 0)
                {
                    logger.LogInformation("SLA monitor: {AtRisk} at risk, {Breached} breached.", result.AtRisk, result.Breached);
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "SLA monitor scan failed; retrying next run.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(10, settings.MonitorScanSeconds)), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
