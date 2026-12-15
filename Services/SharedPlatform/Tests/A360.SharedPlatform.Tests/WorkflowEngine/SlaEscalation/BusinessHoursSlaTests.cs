using A360.SharedPlatform.Tests.Infrastructure;
using static A360.SharedPlatform.Tests.WorkflowEngine.WorkflowEngineHarness;

namespace A360.SharedPlatform.Tests.WorkflowEngine.SlaEscalation;

/// <summary>Step SLAs counted in a working calendar (Calendar Engine). T0 is Tuesday 1 Dec 2026 08:00 UTC; office hours Mon–Fri 09–17 UTC.</summary>
[Collection(MongoCollection.Name)]
public sealed class BusinessHoursSlaTests(MongoFixture mongo)
{
    private static readonly PlatformActor Requester = Person("req.user", "Storekeeper");

    private static DateTime Dec(int day, int hour, int minute = 0) => new(2026, 12, day, hour, minute, 0, DateTimeKind.Utc);

    private static WorkflowGraph WithCalendar(string? calendarCode, double slaHours = 10)
    {
        var graph = Purchase(managerSla: slaHours);
        var manager = graph.Steps.Single(s => s.Key == "manager");
        manager.SlaCalendarCode = calendarCode;
        manager.Escalations =
        [
            new WorkflowEscalationLevel { AfterHours = 8, Action = WorkflowEscalationActions.Reassign, To = [User("boss")] },
            new WorkflowEscalationLevel { AfterHours = 0, Action = WorkflowEscalationActions.Notify, To = [Role("Supervisor")] }
        ];
        return graph;
    }

    [Fact]
    public async Task Due_at_risk_and_escalation_times_count_only_working_hours()
    {
        var engine = await CreateAsync(mongo);
        await engine.OfficeCalendarAsync();
        await engine.PublishAsync("PUR", WithCalendar("CAL-001"));
        var run = (await engine.StartAsync("PUR", Requester, "MOV-1")).Instance;
        var taskId = (await engine.OpenTasksAsync(run.Id)).Single().Id;
        async Task<WorkflowTask> Task() => (await engine.Tasks.GetByIdAsync(taskId))!;

        var task = await Task();
        Assert.Equal("CAL-001", task.CalendarCode);
        Assert.Equal(Dec(2, 11), task.DueAt);                                   // Tue 09–17 (8 h) + Wed 09–11 (2 h)
        Assert.Equal(Dec(1, 17), task.AtRiskAt);                                // 80 % = 8 working hours
        Assert.Equal([Dec(2, 11), Dec(3, 11)], task.Escalations.Select(e => e.EscalateAt));   // 0 h, then 8 working hours after due

        var sla = engine.Sla();
        engine.Clock.Now = Dec(1, 16);
        Assert.Equal(0, (await sla.ScanAsync(default)).StateChanges);
        engine.Clock.Now = Dec(1, 18, 30);                                      // 24×7 it would already be breached (18:00)
        await sla.ScanAsync(default);
        Assert.Equal(WorkflowSlaStates.AtRisk, (await Task()).SlaState);

        engine.Clock.Now = Dec(2, 10, 59);
        Assert.Equal(new WorkflowSlaScanResult(1, 0, 0, 0), await sla.ScanAsync(default));

        engine.Clock.Now = Dec(2, 11);
        var breached = await sla.ScanAsync(default);
        Assert.Equal((1, 1), (breached.Breaches, breached.Escalations));       // the 0 h Notify level
        Assert.Equal(WorkflowSlaStates.Breached, (await Task()).SlaState);

        engine.Clock.Now = Dec(2, 19, 30);                                      // 24×7 the 8 h level would apply at 19:00
        Assert.Equal(0, (await sla.ScanAsync(default)).Escalations);
        engine.Clock.Now = Dec(3, 11);
        Assert.Equal(1, (await sla.ScanAsync(default)).Escalations);
        Assert.Equal(["boss"], (await Task()).AssignedUsers);
    }

    [Fact]
    public async Task A_step_without_a_calendar_still_counts_every_hour()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("PUR", WithCalendar(null));
        var run = (await engine.StartAsync("PUR", Requester, "MOV-2")).Instance;

        var task = (await engine.OpenTasksAsync(run.Id)).Single();
        Assert.Null(task.CalendarCode);
        Assert.Null(task.AtRiskAt);
        Assert.Equal(T0.AddHours(10), task.DueAt);
        Assert.All(task.Escalations, e => Assert.Null(e.EscalateAt));
    }

    [Fact]
    public async Task A_calendar_that_is_gone_falls_back_to_every_hour_and_the_run_says_so()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("PUR", WithCalendar("CAL-GONE"));
        var run = (await engine.StartAsync("PUR", Requester, "MOV-3")).Instance;

        var task = (await engine.OpenTasksAsync(run.Id)).Single();
        Assert.Null(task.CalendarCode);
        Assert.Equal(T0.AddHours(10), task.DueAt);
        Assert.Contains((await engine.InstanceAsync(run.Id)).History,
            h => h.Action == WorkflowHistoryActions.Note && h.Remarks!.Contains("CAL-GONE"));
    }

    [Fact]
    public async Task An_inactive_calendar_still_counts_for_new_tasks_of_a_published_workflow()
    {
        var engine = await CreateAsync(mongo);
        await engine.OfficeCalendarAsync(status: WorkCalendarStatus.Inactive);
        await engine.PublishAsync("PUR", WithCalendar("CAL-001"));
        var run = (await engine.StartAsync("PUR", Requester, "MOV-4")).Instance;

        Assert.Equal(Dec(2, 11), (await engine.OpenTasksAsync(run.Id)).Single().DueAt);
    }

    [Fact]
    public async Task Publishing_needs_an_existing_active_calendar_with_sla_hours()
    {
        var engine = await CreateAsync(mongo);
        await engine.OfficeCalendarAsync();
        await engine.OfficeCalendarAsync("CAL-OFF", WorkCalendarStatus.Inactive);

        Assert.Empty(await engine.SlaCalendar.IssuesAsync(WithCalendar("CAL-001"), null, default));
        Assert.Contains("no working calendar", (await engine.SlaCalendar.IssuesAsync(WithCalendar("CAL-NONE"), null, default)).Single().Message);
        Assert.Contains("inactive", (await engine.SlaCalendar.IssuesAsync(WithCalendar("CAL-OFF"), null, default)).Single().Message);

        var noSla = WithCalendar("CAL-001");
        var manager = noSla.Steps.Single(s => s.Key == "manager");
        manager.SlaHours = null;
        manager.Escalations = [];
        Assert.Contains(WorkflowGraphValidator.Validate(noSla), i => i.Severity == WorkflowValidationIssue.Error && i.Message.Contains("working calendar"));
    }

    [Fact]
    public async Task A_calendar_counts_as_used_while_a_draft_or_the_live_version_names_it()
    {
        var engine = await CreateAsync(mongo);
        await engine.OfficeCalendarAsync();
        async Task<IReadOnlyList<string>> UsedBy() =>
            await engine.Definitions.CodesUsingCalendarAsync("cal-001", await engine.Versions.UsingCalendarAsync("cal-001"));

        var definition = await engine.PublishAsync("PUR", WithCalendar("CAL-001"));
        Assert.Equal(["PUR"], await UsedBy());

        definition.Draft = WithCalendar(null);                                  // draft changed, v1 still live
        await engine.Definitions.UpdateAsync(definition.Id, definition);
        Assert.Equal(["PUR"], await UsedBy());

        await engine.PublishAsync("PUR", WithCalendar(null));                  // v2 live without it; v1 is history
        Assert.Empty(await UsedBy());
    }
}
