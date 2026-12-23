
namespace A360.SharedPlatform.Api.WorkflowEngine.SlaEscalation;

public sealed record WorkflowSlaScanResult(int Scanned, int StateChanges, int Breaches, int Escalations, int Reminders = 0, int Resumed = 0);

/// <summary>
/// SLA &amp; Escalation: keeps each open task's SLA state current (On Track, At Risk once
/// <see cref="WorkflowEngineSettings.AtRiskPercent"/> of its time has passed, Breached once due) and applies the step's
/// escalation levels as their hours after the due time pass: Notify tells the targets, Reassign hands them the task.
/// A task whose step names a working calendar counts only working hours; its At Risk and escalation times were worked
/// out in that calendar when it was made, so a scan needs no calendar.
/// It also sends the reminders steps ask for and lets runs waiting at a Timer step go on.
/// Every change is conditional on the task being unchanged, so scans running side by side apply each change once.
/// </summary>
public sealed class WorkflowSlaMonitor(
    WorkflowTaskRepository tasks,
    WorkflowRunner runner,
    WorkflowNotifier notifier,
    WorkflowEngineSettings settings,
    ILogger<WorkflowSlaMonitor> logger,
    TimeProvider? clock = null)
{
    public const string Actor = "system (workflow SLA)";
    private const int BatchSize = 2000;

    public static string StateOf(WorkflowTask task, DateTime now, int atRiskPercent)
    {
        if (task.DueAt is not { } due)
        {
            return WorkflowSlaStates.None;
        }

        if (now >= due)
        {
            return WorkflowSlaStates.Breached;
        }

        if (task.AtRiskAt is { } atRisk)
        {
            // Business hours: worked out in the task's working calendar when it was made.
            return now >= atRisk ? WorkflowSlaStates.AtRisk : WorkflowSlaStates.OnTrack;
        }

        var allowed = due - task.AssignedAt;
        return allowed > TimeSpan.Zero && now >= task.AssignedAt + allowed * (Math.Clamp(atRiskPercent, 1, 100) / 100.0)
            ? WorkflowSlaStates.AtRisk
            : WorkflowSlaStates.OnTrack;
    }

    /// <summary>When an escalation level applies: its stored time (working calendar), else due time + its hours.</summary>
    public static DateTime EscalateAt(WorkflowTaskEscalation level, DateTime due) => level.EscalateAt ?? due.AddHours(level.AfterHours);

    public async Task<WorkflowSlaScanResult> ScanAsync(CancellationToken cancellationToken)
    {
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var open = await tasks.OpenWithDueTimeAsync(BatchSize, cancellationToken);
        int changes = 0, breaches = 0, escalations = 0, reminders = 0;

        foreach (var task in open)
        {
            var state = StateOf(task, now, settings.AtRiskPercent);
            if (state != task.SlaState)
            {
                var breached = state == WorkflowSlaStates.Breached;
                if (await tasks.SetSlaStateAsync(task, state, breached ? task.DueAt : null, cancellationToken))
                {
                    changes++;
                    task.SlaState = state;
                    if (breached)
                    {
                        breaches++;
                        await notifier.SlaBreachedAsync(task, now, cancellationToken);
                    }
                }
            }

            if (task.RemindAt <= now && task.RemindedAt is null && now < task.DueAt && await tasks.SetRemindedAsync(task.Id, now, cancellationToken))
            {
                reminders++;
                await notifier.ReminderAsync(task, now, cancellationToken);
            }

            escalations += await EscalateAsync(task, now, cancellationToken);
        }

        var (resumed, failed) = await runner.ResumeDueAsync(cancellationToken);
        foreach (var problem in failed) logger.LogWarning("A run waiting at a timer could not go on: {Problem}", problem);
        return new WorkflowSlaScanResult(open.Count, changes, breaches, escalations, reminders, resumed);
    }

    private async Task<int> EscalateAsync(WorkflowTask task, DateTime now, CancellationToken cancellationToken)
    {
        var applied = 0;
        while (task.AutoEscalate && task.AlertResolvedAt is null && task.DueAt is { } due && task.EscalationLevel < task.Escalations.Count
               && now >= EscalateAt(task.Escalations[task.EscalationLevel], due) && await ApplyNextAsync(task, now, Actor, cancellationToken))
        {
            applied++;
        }

        return applied;
    }

    /// <summary>Applies the task's next level now, whatever its time (Breaches &amp; Alerts › Escalate).</summary>
    public async Task<WorkflowTask> EscalateNowAsync(string taskId, string by, string? clientId, CancellationToken cancellationToken)
    {
        var task = await tasks.GetVisibleAsync(taskId, clientId, cancellationToken) ?? throw PlatformException.NotFound("Task not found.");
        if (task.Status != WorkflowTaskStatus.Open) throw PlatformException.Conflict($"Task {task.Number} is already {task.Status?.ToLowerInvariant()}.");
        if (task.Escalations.Count == 0) throw PlatformException.Conflict($"Task {task.Number} has no escalation levels; its SLA rule sets them.");
        if (task.EscalationLevel >= task.Escalations.Count) throw PlatformException.Conflict($"Task {task.Number} is already at the top level.");
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        return await ApplyNextAsync(task, now, by, cancellationToken) ? task : throw PlatformException.Conflict($"Task {task.Number} was just changed by someone else; reload it.");
    }

    private async Task<bool> ApplyNextAsync(WorkflowTask task, DateTime now, string by, CancellationToken cancellationToken)
    {
        var level = task.Escalations[task.EscalationLevel];
        var expected = task.EscalationLevel;
        var before = string.Join(", ", task.AssignedUsers.Concat(task.AssignedRoles.Select(r => $"role {r}")));
        level.AppliedAt = now;
        task.EscalationLevel++;
        task.UpdatedAt = now;
        task.UpdatedBy = by;
        var reassigns = level.Action == WorkflowEscalationActions.Reassign && level.Users.Count + level.Roles.Count > 0;
        if (reassigns)
        {
            task.SetAssignees(level.Users, level.Roles);
        }

        if (!await tasks.ApplyEscalationAsync(task, expected, cancellationToken))
        {
            return false;  // decided or escalated by another scan meanwhile
        }

        await notifier.EscalatedAsync(task, level, now, cancellationToken);
        var targets = string.Join(", ", level.Users.Concat(level.Roles.Select(r => $"role {r}")));
        try
        {
            await runner.AddHistoryAsync(task.InstanceId, new WorkflowHistoryEntry
            {
                At = now, StepKey = task.StepKey, StepName = task.StepName, Action = WorkflowHistoryActions.Escalated, By = by,
                Remarks = reassigns
                    ? $"{task.Number} level {level.Level}: reassigned from {before} to {targets}."
                    : $"{task.Number} level {level.Level}: {targets} notified."
            }, cancellationToken);
        }
        catch (PlatformException exception)
        {
            logger.LogWarning("Escalation of {Task} applied but its history line was not added: {Message}", task.Number, exception.Message);
        }

        return true;
    }
}

public sealed class WorkflowSlaWorker(IServiceScopeFactory scopes, WorkflowEngineSettings settings, ILogger<WorkflowSlaWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.SlaWorkerEnabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var result = await scope.ServiceProvider.GetRequiredService<WorkflowSlaMonitor>().ScanAsync(stoppingToken);
                if (result.StateChanges + result.Escalations + result.Reminders + result.Resumed > 0)
                {
                    logger.LogInformation("Workflow SLA scan: {Changes} state changes, {Breaches} breaches, {Escalations} escalations, {Reminders} reminders, {Resumed} timers over.",
                        result.StateChanges, result.Breaches, result.Escalations, result.Reminders, result.Resumed);
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Workflow SLA scan failed; retrying next run.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(10, settings.SlaScanSeconds)), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
