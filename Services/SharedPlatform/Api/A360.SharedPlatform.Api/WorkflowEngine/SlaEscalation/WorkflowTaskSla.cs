namespace A360.SharedPlatform.Api.WorkflowEngine.SlaEscalation;

/// <summary>An escalation level planned for new tasks; its targets are resolved per task (Assignee = whoever has it).</summary>
/// <param name="EscalateAt">When it applies; null = the task's due time + <paramref name="AfterHours"/> (24×7 step levels).</param>
public sealed record PlannedEscalation(
    string? Name, double AfterHours, bool FromAssignment, DateTime? EscalateAt, string Action, IReadOnlyList<WorkflowAssignee> To);

/// <summary>The SLA of the tasks a step makes now.</summary>
/// <param name="AtRiskAt">Set for business-hours SLAs and rules with their own warning time; null = the share of the SLA time, worked out on each scan.</param>
/// <param name="RuleCode">The SLA rule it came from; null when the step set its own SLA.</param>
/// <param name="Warning">Something to note in the run's history (a calendar that could not be used).</param>
public sealed record TaskSlaPlan(
    DateTime? DueAt, DateTime? AtRiskAt, string? CalendarCode, string? RuleCode, IReadOnlyList<PlannedEscalation> Escalations, string? Warning)
{
    /// <summary>False: the levels wait to be applied by hand.</summary>
    public bool AutoEscalate { get; init; } = true;

    public bool NotifyOnBreach { get; init; } = true;

    /// <summary>Channels of overdue and escalation messages; none = in-app.</summary>
    public IReadOnlyList<string> Channels { get; init; } = [];

    /// <summary>Told besides the assignees when a task becomes overdue (see <see cref="WorkflowSlaRuleLevel.Target"/>).</summary>
    public IReadOnlyList<string> Recipients { get; init; } = [];

    public static readonly TaskSlaPlan None = new(null, null, null, null, [], null);
}

/// <summary>
/// Gives new workflow tasks their SLA. The step's own SLA (Workflow Builder) comes first, with its escalation levels
/// counted from the due time; otherwise the workflow's active SLA rule (SLA &amp; Escalation) with its escalation
/// ladder (its own, or its template's), whose levels count from assignment; otherwise the default of the engine's
/// settings, if one was saved. Each may count in a working calendar (business hours). Every time
/// is worked out here, once, so the SLA monitor needs neither rule nor calendar later.
/// </summary>
public sealed class WorkflowTaskSla(
    WorkflowSlaCalendar calendars,
    WorkflowSlaRuleRepository rules,
    WorkflowEscalationTemplateRepository templates,
    WorkflowEngineSettings settings,
    WorkflowSetupRepository? setups = null)
{
    public async Task<TaskSlaPlan> PlanAsync(WorkflowInstance instance, WorkflowStep step, DateTime now, CancellationToken cancellationToken)
    {
        if (step.SlaHours is { } stepHours)
        {
            var levels = step.Escalations.OrderBy(e => e.AfterHours)
                .Select(e => new Level(null, e.AfterHours, false, e.Action, e.To))
                .ToList();
            return await PlanAsync(now, stepHours, step.SlaCalendarCode, null, levels, instance.ClientId, null, cancellationToken);
        }

        if (await rules.ActiveForWorkflowAsync(instance.DefinitionCode, instance.ClientId, cancellationToken) is not { } rule)
        {
            var setup = setups is null ? null : await setups.InForceAsync(instance.ClientId, cancellationToken);
            return setup?.DefaultSlaHours is { } standard
                ? await PlanAsync(now, standard, setup.CalendarCode, null, [], instance.ClientId, null, cancellationToken)
                : TaskSlaPlan.None;
        }

        var template = rule.Levels.Count > 0 || string.IsNullOrWhiteSpace(rule.EscalationTemplateCode)
            ? null
            : await templates.GetByCodeAsync(rule.EscalationTemplateCode, instance.ClientId, cancellationToken);
        // A rule's own ladder starts with whoever has the task ("0 – 4 hrs"), so its first level needs no message.
        var own = rule.Levels.Skip(1).Select((l, i) => new Level(l.Role, rule.Levels[i].UpToHours ?? rule.SlaHours, true, WorkflowEscalationActions.Notify, [WorkflowSlaRuleLevel.Target(l.Role)]));
        var ladder = rule.Levels.Count > 0 ? own.ToList() : (template?.Levels ?? [])
            .OrderBy(l => l.FromHours)
            // The first rung is usually "Assignee (0–4 h)": whoever has the task already knows.
            .Where(l => !(l.FromHours <= 0 && l.To.All(t => t.Type == WorkflowAssigneeTypes.CurrentAssignee)))
            .Select(l => new Level(l.Name, l.FromHours, true, l.Action, l.To))
            .ToList();
        var plan = await PlanAsync(now, rule.SlaHours, rule.CalendarCode, rule.Code, ladder, instance.ClientId, rule.WarnAtPercent, cancellationToken) with
        {
            AutoEscalate = rule.AutoEscalation, NotifyOnBreach = rule.NotifyOnBreach, Channels = rule.Channels, Recipients = rule.Recipients
        };
        return template is null && rule.Levels.Count == 0 && !string.IsNullOrWhiteSpace(rule.EscalationTemplateCode)
            ? plan with { Warning = Join(plan.Warning, $"Escalation template {rule.EscalationTemplateCode} of SLA rule {rule.Code} no longer exists; no escalations.") }
            : plan;
    }

    private sealed record Level(string? Name, double Hours, bool FromAssignment, string Action, IReadOnlyList<WorkflowAssignee> To);

    private async Task<TaskSlaPlan> PlanAsync(
        DateTime now, double hours, string? calendarCode, string? ruleCode, IReadOnlyList<Level> levels, string? clientId, int? warnAt,
        CancellationToken cancellationToken)
    {
        var share = Math.Clamp(warnAt ?? settings.AtRiskPercent, 1, 100) / 100.0;
        var (schedule, warning) = await calendars.ForTaskAsync(calendarCode, clientId, cancellationToken);
        if (schedule is not null)
        {
            try
            {
                var minutes = hours * 60;
                var due = schedule.AddWorkingMinutes(now, minutes);
                var atRisk = schedule.AddWorkingMinutes(now, minutes * share);
                var planned = levels.Select(l => Planned(l, schedule.AddWorkingMinutes(l.FromAssignment ? now : due, l.Hours * 60))).ToList();
                return new TaskSlaPlan(due, atRisk, schedule.Code, ruleCode, planned, null);
            }
            catch (PlatformException exception)
            {
                warning = $"{exception.Message} The SLA counts every hour.";
            }
        }

        return new TaskSlaPlan(
            now.AddHours(hours), warnAt is null ? null : now.AddHours(hours * share), null, ruleCode,
            levels.Select(l => Planned(l, l.FromAssignment ? now.AddHours(l.Hours) : null)).ToList(),
            warning);
    }

    private static PlannedEscalation Planned(Level level, DateTime? at) =>
        new(level.Name, level.Hours, level.FromAssignment, at, level.Action, level.To);

    private static string Join(string? first, string second) => first is null ? second : $"{first} {second}";
}
