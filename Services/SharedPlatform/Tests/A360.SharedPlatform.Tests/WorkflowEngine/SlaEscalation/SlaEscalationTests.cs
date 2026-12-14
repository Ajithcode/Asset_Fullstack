using A360.Domain.Notifications;
using A360.SharedPlatform.Tests.Infrastructure;
using static A360.SharedPlatform.Tests.WorkflowEngine.WorkflowEngineHarness;

namespace A360.SharedPlatform.Tests.WorkflowEngine.SlaEscalation;

[Collection(MongoCollection.Name)]
public sealed class SlaEscalationTests(MongoFixture mongo)
{
    private static readonly PlatformActor Requester = Person("req.user", "Storekeeper");
    private static readonly PlatformActor Manager = Person("mia.manager", "manager");

    private static Dictionary<string, string?> Amount(int amount) => new() { ["amount"] = amount.ToString() };

    [Fact]
    public async Task Sla_moves_at_risk_then_breached_and_escalation_levels_apply_once_in_order()
    {
        var engine = await CreateAsync(mongo);
        var graph = Purchase(managerSla: 10);
        graph.Steps.Single(s => s.Key == "manager").Escalations =
        [
            new WorkflowEscalationLevel { AfterHours = 4, Action = WorkflowEscalationActions.Reassign, To = [User("boss")] },
            new WorkflowEscalationLevel { AfterHours = 0, Action = WorkflowEscalationActions.Notify, To = [Role("Supervisor")] }
        ];
        await engine.PublishAsync("PUR", graph);
        var run = (await engine.StartAsync("PUR", Requester, "MOV-10", Amount(10))).Instance;
        var taskId = (await engine.OpenTasksAsync(run.Id)).Single().Id;
        var sla = engine.Sla();
        async Task<WorkflowTask> Task() => (await engine.Tasks.GetByIdAsync(taskId))!;

        engine.Clock.Now = T0.AddHours(7);
        Assert.Equal(0, (await sla.ScanAsync(default)).StateChanges);
        engine.Clock.Now = T0.AddHours(8.5);   // 85 % of 10 h
        await sla.ScanAsync(default);
        Assert.Equal(WorkflowSlaStates.AtRisk, (await Task()).SlaState);

        engine.Clock.Now = T0.AddHours(10);
        var breached = await sla.ScanAsync(default);
        Assert.Equal((1, 1), (breached.Breaches, breached.Escalations));   // the 0 h level (Notify) is due at once
        Assert.Equal(WorkflowSlaStates.Breached, (await Task()).SlaState);
        Assert.Equal(["Manager"], (await Task()).AssignedRoles);
        Assert.Equal(new WorkflowSlaScanResult(1, 0, 0, 0), await sla.ScanAsync(default));   // nothing twice

        engine.Clock.Now = T0.AddHours(14);
        Assert.Equal(1, (await sla.ScanAsync(default)).Escalations);
        var escalated = await Task();
        Assert.Equal(2, escalated.EscalationLevel);
        Assert.Equal(["boss"], escalated.AssignedUsers);
        Assert.Empty(escalated.AssignedRoles);

        Assert.Equal(403, (await Assert.ThrowsAsync<PlatformException>(() =>
            engine.Runner.DecideAsync(taskId, "Approved", null, null, Manager, null, default))).StatusCode);
        await engine.Runner.DecideAsync(taskId, "Approved", null, null, Person("Boss"), null, default);

        Assert.Single(await engine.NotificationsAsync(NotificationEventTypes.WorkflowSlaBreached));
        var escalations = await engine.NotificationsAsync(NotificationEventTypes.WorkflowTaskEscalated);
        Assert.Equal(2, escalations.Count);
        Assert.Contains(escalations, e => e.RecipientRoles?.Contains("Supervisor") == true);
        Assert.Contains(escalations, e => e.RecipientUsers?.Contains("boss") == true);
        Assert.Equal(2, (await engine.InstanceAsync(run.Id)).History.Count(h => h.Action == WorkflowHistoryActions.Escalated));

        var counts = await engine.Tasks.CountSlaAsync(null, null, T0, T0.AddDays(1));
        Assert.Equal((1L, 0L), (counts.CompletedWithSla, counts.CompletedOnTime));
    }
}
