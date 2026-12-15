
namespace A360.SharedPlatform.Api.WorkflowEngine.SlaEscalation;

public sealed record WorkflowSlaScanResult(int Scanned, int StateChanges, int Breaches, int Escalations);

/// <summary>
/// SLA &amp; Escalation: keeps each open task's SLA state current (On Track, At Risk once
/// <see cref="WorkflowEngineSettings.AtRiskPercent"/> of its time has passed, Breached once due) and applies the step's
/// escalation levels as their hours after the due time pass: Notify tells the targets, Reassign hands them the task.
/// A task whose step names a working calendar counts only working hours; its At Risk and escalation times were worked
/// out in that calendar when it was made, so a scan needs no calendar.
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
        int changes = 0, breaches = 0, escalations = 0;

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

            escalations += await EscalateAsync(task, now, cancellationToken);
        }

        return new WorkflowSlaScanResult(open.Count, changes, breaches, escalations);
    }

    private async Task<int> EscalateAsync(WorkflowTask task, DateTime now, CancellationToken cancellationToken)
    {
        var applied = 0;
        while (task.DueAt is { } due && task.EscalationLevel < task.Escalations.Count)
        {
            var level = task.Escalations[task.EscalationLevel];
            if (now < EscalateAt(level, due))
            {
                break;
            }

            var expected = task.EscalationLevel;
            var before = string.Join(", ", task.AssignedUsers.Concat(task.AssignedRoles.Select(r => $"role {r}")));
            level.AppliedAt = now;
            task.EscalationLevel++;
            task.UpdatedAt = now;
            task.UpdatedBy = Actor;
            var reassigns = level.Action == WorkflowEscalationActions.Reassign && level.Users.Count + level.Roles.Count > 0;
            if (reassigns)
            {
                task.SetAssignees(level.Users, level.Roles);
            }

            if (!await tasks.ApplyEscalationAsync(task, expected, cancellationToken))
            {
                break;  // decided or escalated by another scan meanwhile
            }

            applied++;
            await notifier.EscalatedAsync(task, level, now, cancellationToken);
            var targets = string.Join(", ", level.Users.Concat(level.Roles.Select(r => $"role {r}")));
            try
            {
                await runner.AddHistoryAsync(task.InstanceId, new WorkflowHistoryEntry
                {
                    At = now, StepKey = task.StepKey, StepName = task.StepName, Action = WorkflowHistoryActions.Escalated, By = Actor,
                    Remarks = reassigns
                        ? $"{task.Number} level {level.Level}: reassigned from {before} to {targets}."
                        : $"{task.Number} level {level.Level}: {targets} notified."
                }, cancellationToken);
            }
            catch (PlatformException exception)
            {
                logger.LogWarning("Escalation of {Task} applied but its history line was not added: {Message}", task.Number, exception.Message);
            }
        }

        return applied;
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
                if (result.StateChanges + result.Escalations > 0)
                {
                    logger.LogInformation("Workflow SLA scan: {Changes} state changes, {Breaches} breaches, {Escalations} escalations.",
                        result.StateChanges, result.Breaches, result.Escalations);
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
