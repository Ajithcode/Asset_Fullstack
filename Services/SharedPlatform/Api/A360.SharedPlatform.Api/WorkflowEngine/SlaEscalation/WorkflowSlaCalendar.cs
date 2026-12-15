namespace A360.SharedPlatform.Api.WorkflowEngine.SlaEscalation;

/// <summary>
/// Business-hours SLAs for the Workflow Engine through the Calendar Engine: checks the working calendars a workflow
/// names before it is published, and finds the calendar a new task counts in.
/// </summary>
public sealed class WorkflowSlaCalendar(CalendarService calendars, WorkCalendarRepository workCalendars)
{
    /// <summary>Errors for each step whose working calendar doesn't exist, is inactive or has no working hours.</summary>
    public async Task<IReadOnlyList<WorkflowValidationIssue>> IssuesAsync(WorkflowGraph graph, string? clientId, CancellationToken cancellationToken)
    {
        var issues = new List<WorkflowValidationIssue>();
        var checkedCodes = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var step in graph.Steps.Where(s => WorkflowStepTypes.IsHuman(s.Type) && !string.IsNullOrWhiteSpace(s.SlaCalendarCode)))
        {
            var code = step.SlaCalendarCode!.Trim();
            if (!checkedCodes.TryGetValue(code, out var problem))
            {
                problem = await ProblemAsync(code, clientId, cancellationToken);
                checkedCodes[code] = problem;
            }

            if (problem is not null)
            {
                issues.Add(new WorkflowValidationIssue(WorkflowValidationIssue.Error, step.Key, problem));
            }
        }

        return issues;
    }

    /// <summary>
    /// The schedule a new task counts in. An inactive calendar still counts (the workflow was published with it); a
    /// calendar that is gone or has no working hours falls back to every hour, with a note to put in the run's history.
    /// </summary>
    public async Task<(CalendarSchedule? Schedule, string? Warning)> ForTaskAsync(string? code, string? clientId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return (null, null);
        }

        var schedule = await calendars.FindScheduleAsync(code, clientId, cancellationToken);
        if (schedule is null)
        {
            return (null, $"Working calendar {code.Trim()} no longer exists; the SLA counts every hour.");
        }

        return schedule.HasWorkingTime
            ? (schedule, null)
            : (null, $"Working calendar {schedule.Code} has no working hours; the SLA counts every hour.");
    }

    /// <summary>Why a calendar can't be named for new SLAs (missing, inactive, no working hours); null when it can.</summary>
    public async Task<string?> ProblemAsync(string code, string? clientId, CancellationToken cancellationToken)
    {
        var calendar = await workCalendars.GetByCodeAsync(code, clientId, cancellationToken);
        if (calendar is null)
        {
            return $"There is no working calendar {code}.";
        }

        if (calendar.Status == WorkCalendarStatus.Inactive)
        {
            return $"Working calendar {calendar.Code} is inactive.";
        }

        var schedule = await calendars.ScheduleForAsync(calendar, clientId, cancellationToken);
        return schedule.HasWorkingTime ? null : $"Working calendar {calendar.Code} has no working hours.";
    }
}
