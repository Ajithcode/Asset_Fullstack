using A360.SharedPlatform.Tests.Infrastructure;
using static A360.SharedPlatform.Tests.WorkflowEngine.WorkflowEngineHarness;

namespace A360.SharedPlatform.Tests.WorkflowEngine.Approvals;

/// <summary>What the Approvals screen relies on: the request's own fields, the workflow type, and the list / card queries.</summary>
[Collection(MongoCollection.Name)]
public sealed class ApprovalRequestTests(MongoFixture mongo)
{
    private static readonly PlatformActor Requester = Person("req.user", "Storekeeper");

    private static StartWorkflowCommand Request(string sourceId, decimal? cost = 25000) => new(
        "PUR", null, null, null, sourceId, sourceId, "Chiller Compressor Overhaul Approval", null, "High", null, null, null, null,
        "Compressor bearings worn; overhaul before summer.", new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc), cost);

    [Fact]
    public async Task A_request_keeps_its_fields_and_conditions_route_on_its_estimated_cost()
    {
        var engine = await CreateAsync(mongo);
        var graph = Purchase();
        graph.Transitions.Single(t => t.Condition is not null).Condition!.Field = "estimatedCost";
        await engine.PublishAsync("PUR", graph);

        var run = (await engine.Runner.StartAsync(Request("REQ-1"), Requester, default)).Instance;
        Assert.Equal("Compressor bearings worn; overhaul before summer.", run.Description);
        Assert.Equal(new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc), run.RequiredBy);
        Assert.Equal(25000m, run.EstimatedCost);
        Assert.Equal("25000", run.Data["estimatedCost"]);
        Assert.Equal(WorkflowTypes.Approval, run.WorkflowType);   // published before types existed

        var manager = (await engine.OpenTasksAsync(run.Id)).Single();
        var decided = await engine.Runner.DecideAsync(manager.Id, "Approved", null, null, Person("mia", "Manager"), null, default);
        Assert.Equal("finance", decided.Instance.CurrentStepKey);   // 25,000 > 10,000
    }

    [Fact]
    public async Task The_lists_find_requests_waiting_for_me_by_name_or_role_and_the_cards_count_this_month()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("PUR", Purchase());
        var pending = (await engine.Runner.StartAsync(Request("REQ-2"), Requester, default)).Instance;
        var approved = (await engine.Runner.StartAsync(Request("REQ-3", 100), Requester, default)).Instance;
        var managerTask = (await engine.OpenTasksAsync(approved.Id)).Single();
        engine.Clock.Now = T0.AddHours(1);
        await engine.Runner.DecideAsync(managerTask.Id, "Approved", null, null, Person("mia", "Manager"), null, default);

        // Team tab: open approvals for my roles.
        var forManagers = await engine.Tasks.InstanceIdsForAsync([WorkflowTask.RoleKey("Manager")], null, default, WorkflowTaskStatus.Open, WorkflowStepTypes.Approval);
        Assert.Equal([pending.Id], forManagers);
        // My tab (by name): nothing is assigned to mia herself.
        Assert.Empty(await engine.Tasks.InstanceIdsForAsync([WorkflowTask.UserKey("mia")], null, default, WorkflowTaskStatus.Open, WorkflowStepTypes.Approval));

        var approvals = new WorkflowInstanceQuery(null, WorkflowType: WorkflowTypes.Approval);
        Assert.Equal(1, await engine.Instances.CountAsync(approvals with { Status = WorkflowInstanceStatus.Running }));
        var month = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal(1, await engine.Instances.CountAsync(approvals with
        {
            Status = WorkflowInstanceStatus.Completed, CompletedFrom = month, CompletedTo = month.AddMonths(1)
        }));
        Assert.Equal(0, await engine.Instances.CountAsync(approvals with
        {
            Status = WorkflowInstanceStatus.Completed, CompletedFrom = month.AddMonths(1), CompletedTo = month.AddMonths(2)
        }));
        Assert.Equal(0, await engine.Instances.CountAsync(new WorkflowInstanceQuery(null, WorkflowType: WorkflowTypes.Process)));

        var listed = await engine.Instances.SearchAsync(approvals with { OnlyInstanceIds = forManagers, Priority = "high" });
        Assert.Equal([pending.Id], listed.Select(i => i.Id));
    }
}
