using A360.Domain.Notifications;
using A360.SharedPlatform.Tests.Infrastructure;
using MongoDB.Driver;
using static A360.SharedPlatform.Tests.WorkflowEngine.WorkflowEngineHarness;

namespace A360.SharedPlatform.Tests.WorkflowEngine.SlaEscalation;

/// <summary>SLA rules + escalation templates (SLA &amp; Escalation screen). T0 is Tuesday 1 Dec 2026 08:00 UTC.</summary>
[Collection(MongoCollection.Name)]
public sealed class SlaRuleTests(MongoFixture mongo)
{
    private static readonly PlatformActor Requester = Person("req.user", "Storekeeper");

    private static DateTime Dec(int day, int hour) => new(2026, 12, day, hour, 0, 0, DateTimeKind.Utc);

    private static WorkflowAssignee Assignee() => new() { Type = WorkflowAssigneeTypes.CurrentAssignee };

    /// <summary>L1 Assignee (0–4 h) → L2 Team Lead (4–8 h, notify) → L3 Manager (8 h+, reassign).</summary>
    private static async Task<WorkflowEscalationTemplate> LadderAsync(WorkflowEngineHarness engine) =>
        await engine.EscalationTemplates.CreateAsync(new WorkflowEscalationTemplate
        {
            Code = "ESC-0001", Name = "3-Level Operations Ladder", Status = WorkflowSlaRuleStatus.Active,
            Levels =
            [
                new WorkflowEscalationTemplateLevel { Level = 1, Name = "Assignee", FromHours = 0, ToHours = 4, To = [Assignee()] },
                new WorkflowEscalationTemplateLevel { Level = 2, Name = "Team Lead", FromHours = 4, ToHours = 8, To = [Role("Team Lead")] },
                new WorkflowEscalationTemplateLevel
                {
                    Level = 3, Name = "Manager", FromHours = 8, Action = WorkflowEscalationActions.Reassign, To = [Role("Plant Manager")]
                }
            ]
        });

    private static Task<WorkflowSlaRule> RuleAsync(
        WorkflowEngineHarness engine, double hours = 24, string? template = "ESC-0001", string? calendar = null, string status = WorkflowSlaRuleStatus.Active,
        string code = "SLR-0001") =>
        engine.SlaRules.CreateAsync(new WorkflowSlaRule
        {
            Code = code, Name = $"Purchase SLA {code}", Module = "Movement & Custody", WorkflowId = "x", WorkflowCode = "PUR", WorkflowName = "PUR workflow",
            SlaHours = hours, EscalationTemplateCode = template, CalendarCode = calendar, Status = status
        });

    [Fact]
    public async Task A_rule_gives_tasks_without_a_step_sla_its_target_and_ladder_counted_from_assignment()
    {
        var engine = await CreateAsync(mongo);
        await LadderAsync(engine);
        await RuleAsync(engine);
        await engine.PublishAsync("PUR", Purchase(managerSla: null));
        var run = (await engine.StartAsync("PUR", Requester, "MOV-1")).Instance;
        var taskId = (await engine.OpenTasksAsync(run.Id)).Single().Id;
        async Task<WorkflowTask> Task() => (await engine.Tasks.GetByIdAsync(taskId))!;

        var task = await Task();
        Assert.Equal("SLR-0001", task.SlaRuleCode);
        Assert.Equal(T0.AddHours(24), task.DueAt);
        // L1 (the assignee from hour 0) needs no action.
        Assert.Equal(["Team Lead", "Manager"], task.Escalations.Select(e => e.Name));
        Assert.Equal([T0.AddHours(4), T0.AddHours(8)], task.Escalations.Select(e => e.EscalateAt));
        Assert.All(task.Escalations, e => Assert.True(e.FromAssignment));

        var sla = engine.Sla();
        engine.Clock.Now = T0.AddHours(3.9);
        Assert.Equal(0, (await sla.ScanAsync(default)).Escalations);
        engine.Clock.Now = T0.AddHours(4);
        Assert.Equal(1, (await sla.ScanAsync(default)).Escalations);           // before the due time
        Assert.Equal(WorkflowSlaStates.OnTrack, (await Task()).SlaState);
        Assert.Equal(["Manager"], (await Task()).AssignedRoles);
        var told = Assert.Single(await engine.NotificationsAsync(NotificationEventTypes.WorkflowTaskEscalated));
        Assert.Equal(["Team Lead"], told.RecipientRoles);
        Assert.Contains("has waited since", told.Message);

        engine.Clock.Now = T0.AddHours(8);
        Assert.Equal(1, (await sla.ScanAsync(default)).Escalations);
        Assert.Equal(["Plant Manager"], (await Task()).AssignedRoles);
    }

    [Fact]
    public async Task The_step_sla_wins_over_the_rule_and_inactive_rules_do_nothing()
    {
        var engine = await CreateAsync(mongo);
        await LadderAsync(engine);
        await RuleAsync(engine);
        await engine.PublishAsync("PUR", Purchase(managerSla: 8));
        var withStepSla = (await engine.OpenTasksAsync((await engine.StartAsync("PUR", Requester, "MOV-2")).Instance.Id)).Single();
        Assert.Null(withStepSla.SlaRuleCode);
        Assert.Equal(T0.AddHours(8), withStepSla.DueAt);

        var other = await CreateAsync(mongo);
        await LadderAsync(other);
        await RuleAsync(other, status: WorkflowSlaRuleStatus.Inactive);
        await other.PublishAsync("PUR", Purchase(managerSla: null));
        var noSla = (await other.OpenTasksAsync((await other.StartAsync("PUR", Requester, "MOV-3")).Instance.Id)).Single();
        Assert.Null(noSla.DueAt);
        Assert.Equal(WorkflowSlaStates.None, noSla.SlaState);
    }

    [Fact]
    public async Task A_rule_with_a_calendar_counts_target_and_ladder_in_working_hours()
    {
        var engine = await CreateAsync(mongo);
        await engine.OfficeCalendarAsync();
        await LadderAsync(engine);
        await RuleAsync(engine, hours: 10, calendar: "CAL-001");
        await engine.PublishAsync("PUR", Purchase(managerSla: null));

        var task = (await engine.OpenTasksAsync((await engine.StartAsync("PUR", Requester, "MOV-4")).Instance.Id)).Single();
        Assert.Equal("CAL-001", task.CalendarCode);
        Assert.Equal(Dec(2, 11), task.DueAt);                                   // Tue 09–17 + Wed 09–11
        Assert.Equal([Dec(1, 13), Dec(1, 17)], task.Escalations.Select(e => e.EscalateAt));   // 4 and 8 working hours
    }

    [Fact]
    public async Task A_missing_template_still_gives_the_sla_and_the_run_says_so()
    {
        var engine = await CreateAsync(mongo);
        await RuleAsync(engine, template: "ESC-GONE");
        await engine.PublishAsync("PUR", Purchase(managerSla: null));
        var run = (await engine.StartAsync("PUR", Requester, "MOV-5")).Instance;

        var task = (await engine.OpenTasksAsync(run.Id)).Single();
        Assert.Equal(T0.AddHours(24), task.DueAt);
        Assert.Empty(task.Escalations);
        Assert.Contains((await engine.InstanceAsync(run.Id)).History, h => h.Action == WorkflowHistoryActions.Note && h.Remarks!.Contains("ESC-GONE"));
    }

    [Fact]
    public async Task Only_one_rule_per_workflow_can_be_active()
    {
        var engine = await CreateAsync(mongo);
        var first = await RuleAsync(engine);
        Assert.Equal(first.Id, (await engine.SlaRules.OtherActiveAsync("pur", null, null, default))!.Id);
        Assert.Null(await engine.SlaRules.OtherActiveAsync("PUR", null, first.Id, default));
        await Assert.ThrowsAsync<MongoWriteException>(() => RuleAsync(engine, code: "SLR-0002"));
        await RuleAsync(engine, status: WorkflowSlaRuleStatus.Inactive, code: "SLR-0003");
        Assert.Equal(["SLR-0001", "SLR-0003"], (await engine.SlaRules.CodesUsingTemplateAsync("esc-0001", default)).Order());
    }
}
