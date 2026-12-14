using A360.Domain.Notifications;
using A360.SharedPlatform.Tests.Infrastructure;
using static A360.SharedPlatform.Tests.WorkflowEngine.WorkflowEngineHarness;

namespace A360.SharedPlatform.Tests.WorkflowEngine.TasksInstances;

[Collection(MongoCollection.Name)]
public sealed class WorkflowRunnerTests(MongoFixture mongo)
{
    private static readonly PlatformActor Requester = Person("req.user", "Storekeeper");
    private static readonly PlatformActor Manager = Person("mia.manager", "manager");   // role names match without case
    private static readonly PlatformActor Finance = Person("fin.officer", "Finance");

    private static Dictionary<string, string?> Amount(int amount) => new() { ["amount"] = amount.ToString() };

    [Fact]
    public async Task A_small_request_needs_the_manager_only_and_ends_completed()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("PUR", Purchase());

        var started = await engine.StartAsync("PUR", Requester, "MOV-1", Amount(500));

        Assert.True(started.Created);
        Assert.Equal(WorkflowInstanceStatus.Running, started.Instance.Status);
        Assert.Equal("manager", started.Instance.CurrentStepKey);
        var task = Assert.Single(await engine.OpenTasksAsync(started.Instance.Id));
        Assert.Equal(["Manager"], task.AssignedRoles);
        Assert.Equal(T0.AddHours(8), task.DueAt);
        Assert.Equal(WorkflowSlaStates.OnTrack, task.SlaState);
        Assert.StartsWith("WFT-", task.Number);
        Assert.StartsWith("WFI-", started.Instance.Number);

        var decided = await engine.Runner.DecideAsync(task.Id, "approved", "Fine", null, Manager, null, default);

        Assert.Equal(WorkflowInstanceStatus.Completed, decided.Instance.Status);
        Assert.Equal("done", decided.Instance.CurrentStepKey);
        Assert.Equal(
            [WorkflowHistoryActions.Started, WorkflowHistoryActions.Entered, WorkflowHistoryActions.Decided, WorkflowHistoryActions.Routed, WorkflowHistoryActions.Finished],
            decided.Instance.History.Select(h => h.Action));
        var finished = Assert.Single(await engine.NotificationsAsync(NotificationEventTypes.WorkflowFinished));
        Assert.Equal(["req.user"], finished.RecipientUsers);
        var assigned = Assert.Single(await engine.NotificationsAsync(NotificationEventTypes.WorkflowTaskAssigned));
        Assert.Equal(["Manager"], assigned.RecipientRoles);
    }

    [Fact]
    public async Task A_large_request_goes_on_to_finance_and_a_finance_rejection_rejects_the_run()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("PUR", Purchase());
        var run = (await engine.StartAsync("PUR", Requester, "MOV-2", Amount(25000))).Instance;

        await engine.Runner.DecideAsync((await engine.OpenTasksAsync(run.Id)).Single().Id, WorkflowOutcomes.Approved, null, null, Manager, null, default);
        run = await engine.InstanceAsync(run.Id);
        Assert.Equal("finance", run.CurrentStepKey);
        var financeTask = Assert.Single(await engine.OpenTasksAsync(run.Id));
        Assert.Equal(2, financeTask.Activation);

        var outcome = await engine.Runner.DecideAsync(financeTask.Id, WorkflowOutcomes.Rejected, "Over budget", null, Finance, null, default);

        Assert.Equal(WorkflowInstanceStatus.Rejected, outcome.Instance.Status);
        Assert.Equal("refused", outcome.Instance.CurrentStepKey);
    }

    [Fact]
    public async Task A_record_has_one_running_run_and_can_start_again_after_it_ends()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("PUR", Purchase());

        var first = await engine.StartAsync("PUR", Requester, "MOV-3", Amount(10));
        var again = await engine.StartAsync("PUR", Requester, "MOV-3", Amount(10));
        Assert.False(again.Created);
        Assert.Equal(first.Instance.Id, again.Instance.Id);
        Assert.Single(await engine.Tasks.ForInstanceAsync(first.Instance.Id));

        await engine.Runner.CancelAsync(first.Instance.Id, "Raised by mistake", Requester, null, default);
        var next = await engine.StartAsync("PUR", Requester, "MOV-3", Amount(10));
        Assert.True(next.Created);
        Assert.NotEqual(first.Instance.Id, next.Instance.Id);
    }

    [Fact]
    public async Task Concurrent_starts_for_one_record_make_one_run()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("PUR", Purchase());

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => engine.StartAsync("PUR", Requester, "MOV-RACE", Amount(10))));

        Assert.Single(results.Select(r => r.Instance.Id).Distinct());
        Assert.Single(results, r => r.Created);
    }

    [Fact]
    public async Task Starting_by_module_event_uses_the_published_workflow_for_that_event()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("PUR", Purchase(), "Movement & Custody", "movement.requested");

        var result = await engine.Runner.StartAsync(new StartWorkflowCommand(
                null, "movement & custody", "MOVEMENT.REQUESTED", "Asset Movement", "MOV-9", "MOV-9", null, null, null, Amount(1), "req.user", null, null),
            PlatformActor.System("system (MovementCustody)"), default);

        Assert.Equal("PUR", result.Instance.DefinitionCode);
        Assert.Equal("req.user", result.Instance.StartedBy);   // a service starts it for the person
        var missing = await Assert.ThrowsAsync<PlatformException>(() => engine.Runner.StartAsync(new StartWorkflowCommand(
            null, "Movement & Custody", "nothing.listens", null, null, null, null, null, null, null, null, null, null), Requester, default));
        Assert.Equal(404, missing.StatusCode);
    }

    [Fact]
    public async Task Decisions_are_checked_who_what_and_once()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("PUR", Purchase());
        var managerRequester = Person("mike.manager", "Manager");
        var run = (await engine.StartAsync("PUR", managerRequester, "MOV-4", Amount(10))).Instance;
        var task = (await engine.OpenTasksAsync(run.Id)).Single();

        async Task<int> Refused(string outcome, string? remarks, PlatformActor who) =>
            (await Assert.ThrowsAsync<PlatformException>(() => engine.Runner.DecideAsync(task.Id, outcome, remarks, null, who, null, default))).StatusCode;

        Assert.Equal(403, await Refused(WorkflowOutcomes.Approved, null, managerRequester));   // own request
        Assert.Equal(403, await Refused(WorkflowOutcomes.Approved, null, Finance));            // not assigned
        Assert.Equal(400, await Refused("Maybe", null, Manager));                               // unknown outcome
        Assert.Equal(400, await Refused(WorkflowOutcomes.Rejected, " ", Manager));              // rejection needs a reason

        var rejected = await engine.Runner.DecideAsync(task.Id, WorkflowOutcomes.Rejected, "Not needed", null, Manager, null, default);
        Assert.Equal(WorkflowInstanceStatus.Rejected, rejected.Instance.Status);
        Assert.Equal(409, await Refused(WorkflowOutcomes.Approved, null, Manager));             // already decided
    }

    [Fact]
    public async Task All_mode_needs_every_approver_and_one_rejection_settles_it()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("JOINT", new WorkflowGraph
        {
            Steps = [Start(), Approval("both", WorkflowApprovalModes.All, assignees: [User("alice"), User("bob")]), End("done"), End("no", WorkflowInstanceStatus.Rejected)],
            Transitions = [Arrow("start", "both"), Arrow("both", "done", WorkflowOutcomes.Approved), Arrow("both", "no", WorkflowOutcomes.Rejected)]
        });
        var alice = Person("Alice");
        var bob = Person("bob");

        var approvedRun = (await engine.StartAsync("JOINT", Requester, "J-1")).Instance;
        var tasks = await engine.OpenTasksAsync(approvedRun.Id);
        Assert.Equal(2, tasks.Count);
        var aliceTask = tasks.Single(t => t.AssignedUsers.Contains("alice"));
        Assert.Equal(WorkflowInstanceStatus.Running, (await engine.Runner.DecideAsync(aliceTask.Id, "Approved", null, null, alice, null, default)).Instance.Status);
        var bobTask = Assert.Single(await engine.OpenTasksAsync(approvedRun.Id));
        Assert.Equal(WorkflowInstanceStatus.Completed, (await engine.Runner.DecideAsync(bobTask.Id, "Approved", null, null, bob, null, default)).Instance.Status);

        var rejectedRun = (await engine.StartAsync("JOINT", Requester, "J-2")).Instance;
        var bobFirst = (await engine.OpenTasksAsync(rejectedRun.Id)).Single(t => t.AssignedUsers.Contains("bob"));
        Assert.Equal(WorkflowInstanceStatus.Rejected, (await engine.Runner.DecideAsync(bobFirst.Id, "Rejected", "No", null, bob, null, default)).Instance.Status);
        var closed = (await engine.Tasks.ForInstanceAsync(rejectedRun.Id)).Single(t => t.AssignedUsers.Contains("alice"));
        Assert.Equal(WorkflowTaskStatus.Cancelled, closed.Status);
    }

    [Fact]
    public async Task Simultaneous_last_approvals_in_all_mode_finish_the_run_once()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("JOINT", new WorkflowGraph
        {
            Steps = [Start(), Approval("both", WorkflowApprovalModes.All, assignees: [User("alice"), User("bob")]), End("done"), End("no", WorkflowInstanceStatus.Rejected)],
            Transitions = [Arrow("start", "both"), Arrow("both", "done", WorkflowOutcomes.Approved), Arrow("both", "no", WorkflowOutcomes.Rejected)]
        });
        var run = (await engine.StartAsync("JOINT", Requester, "J-3")).Instance;
        var tasks = await engine.OpenTasksAsync(run.Id);

        await Task.WhenAll(tasks.Select(t => engine.Runner.DecideAsync(
            t.Id, "Approved", null, null, Person(t.AssignedUsers.Single()), null, default)));

        run = await engine.InstanceAsync(run.Id);
        Assert.Equal(WorkflowInstanceStatus.Completed, run.Status);
        Assert.Single(run.History, h => h.Action == WorkflowHistoryActions.Finished);
    }

    [Fact]
    public async Task Two_people_deciding_the_same_task_at_once_one_wins()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("PUR", Purchase());
        var run = (await engine.StartAsync("PUR", Requester, "MOV-5", Amount(10))).Instance;
        var task = (await engine.OpenTasksAsync(run.Id)).Single();

        var attempts = await Task.WhenAll(new[] { Manager, Person("max.manager", "Manager") }.Select(async who =>
        {
            try
            {
                await engine.Runner.DecideAsync(task.Id, "Approved", null, null, who, null, default);
                return 200;
            }
            catch (PlatformException refusal)
            {
                return refusal.StatusCode;
            }
        }));

        Assert.Equal([200, 409], attempts.Order());
        run = await engine.InstanceAsync(run.Id);
        Assert.Equal(WorkflowInstanceStatus.Completed, run.Status);
        Assert.Single(run.History, h => h.Action == WorkflowHistoryActions.Decided);
    }

    [Fact]
    public async Task A_rejection_can_send_work_back_and_the_loop_makes_new_tasks()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("REWORK", new WorkflowGraph
        {
            Steps =
            [
                Start(),
                new WorkflowStep
                {
                    Key = "prepare", Name = "Prepare documents", Type = WorkflowStepTypes.Task, Outcomes = ["Submitted"],
                    Assignees = [new WorkflowAssignee { Type = WorkflowAssigneeTypes.Requester }]
                },
                Approval("review", assignees: Role("QA")),
                End("done")
            ],
            Transitions = [Arrow("start", "prepare"), Arrow("prepare", "review"), Arrow("review", "prepare", WorkflowOutcomes.Rejected),
                Arrow("review", "done", WorkflowOutcomes.Approved)]
        });
        var qa = Person("q.inspector", "QA");
        var run = (await engine.StartAsync("REWORK", Requester, "DOC-1")).Instance;

        var prepare = (await engine.OpenTasksAsync(run.Id)).Single();
        Assert.Equal(["req.user"], prepare.AssignedUsers);
        Assert.Equal(["Submitted"], prepare.Outcomes);
        await engine.Runner.DecideAsync(prepare.Id, "submitted", null, new Dictionary<string, string?> { ["revision"] = "1" }, Requester, null, default);
        await engine.Runner.DecideAsync((await engine.OpenTasksAsync(run.Id)).Single().Id, "Rejected", "Missing certificate", null, qa, null, default);

        var redo = (await engine.OpenTasksAsync(run.Id)).Single();
        Assert.Equal("prepare", redo.StepKey);
        Assert.Equal(3, redo.Activation);
        await engine.Runner.DecideAsync(redo.Id, "Submitted", null, new Dictionary<string, string?> { ["REVISION"] = "2" }, Requester, null, default);
        var done = await engine.Runner.DecideAsync((await engine.OpenTasksAsync(run.Id)).Single().Id, "Approved", null, null, qa, null, default);

        Assert.Equal(WorkflowInstanceStatus.Completed, done.Instance.Status);
        Assert.Equal(4, (await engine.Tasks.ForInstanceAsync(run.Id)).Count);
        Assert.Equal("2", Assert.Single(done.Instance.Data).Value);   // keys merge without case
    }

    [Fact]
    public async Task Data_field_assignees_resolve_from_the_run_and_fall_back_to_administrators()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("CUST", new WorkflowGraph
        {
            Steps = [Start(), Approval("custodian", assignees: new WorkflowAssignee { Type = WorkflowAssigneeTypes.DataField, Value = "custodian" }),
                End("done"), End("no", WorkflowInstanceStatus.Rejected)],
            Transitions = [Arrow("start", "custodian"), Arrow("custodian", "done", WorkflowOutcomes.Approved), Arrow("custodian", "no", WorkflowOutcomes.Rejected)]
        });

        var named = (await engine.StartAsync("CUST", Requester, "C-1", new() { ["Custodian"] = "carol" })).Instance;
        Assert.Equal(["carol"], (await engine.OpenTasksAsync(named.Id)).Single().AssignedUsers);

        var unnamed = (await engine.StartAsync("CUST", Requester, "C-2")).Instance;
        Assert.Equal(["Administrator"], (await engine.OpenTasksAsync(unnamed.Id)).Single().AssignedRoles);
        Assert.Contains(unnamed.History, h => h.Remarks?.Contains("No assignee could be found") == true);
    }

    [Fact]
    public async Task Reassigning_hands_the_task_over()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("PUR", Purchase());
        var run = (await engine.StartAsync("PUR", Requester, "MOV-6", Amount(10))).Instance;
        var task = (await engine.OpenTasksAsync(run.Id)).Single();
        var deputy = Person("dave.deputy", "Clerk");

        await Assert.ThrowsAsync<PlatformException>(() =>
            engine.Runner.ReassignAsync(task.Id, ["dave.deputy"], [], "On leave", deputy, false, null, default));
        await engine.Runner.ReassignAsync(task.Id, ["dave.deputy"], [], "On leave", Manager, false, null, default);

        Assert.Equal(403, (await Assert.ThrowsAsync<PlatformException>(() =>
            engine.Runner.DecideAsync(task.Id, "Approved", null, null, Manager, null, default))).StatusCode);
        Assert.Equal(WorkflowInstanceStatus.Completed, (await engine.Runner.DecideAsync(task.Id, "Approved", null, null, deputy, null, default)).Instance.Status);
        Assert.Contains((await engine.InstanceAsync(run.Id)).History, h => h.Action == WorkflowHistoryActions.Reassigned);
        Assert.Equal(2, (await engine.NotificationsAsync(NotificationEventTypes.WorkflowTaskAssigned)).Count);
    }

    [Fact]
    public async Task Cancelling_closes_open_tasks_and_stops_decisions()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("PUR", Purchase());
        var run = (await engine.StartAsync("PUR", Requester, "MOV-7", Amount(10))).Instance;
        var task = (await engine.OpenTasksAsync(run.Id)).Single();

        var cancelled = await engine.Runner.CancelAsync(run.Id, "Asset sold", Requester, null, default);

        Assert.Equal(WorkflowInstanceStatus.Cancelled, cancelled.Status);
        Assert.Empty(await engine.OpenTasksAsync(run.Id));
        Assert.Equal(409, (await Assert.ThrowsAsync<PlatformException>(() =>
            engine.Runner.DecideAsync(task.Id, "Approved", null, null, Manager, null, default))).StatusCode);
        Assert.Equal(409, (await Assert.ThrowsAsync<PlatformException>(() =>
            engine.Runner.CancelAsync(run.Id, "again", Requester, null, default))).StatusCode);
    }

    [Fact]
    public async Task A_run_keeps_the_version_it_started_on()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("PUR", Purchase());
        var oldRun = (await engine.StartAsync("PUR", Requester, "MOV-8", Amount(50000))).Instance;

        // v2: everything goes straight to done after the manager.
        var v2 = Purchase();
        v2.Transitions.RemoveAll(t => (t.From == "check" && t.Condition is not null) || t.From == "finance");
        v2.Steps.RemoveAll(s => s.Key == "finance");
        await engine.PublishAsync("PUR", v2);
        var newRun = (await engine.StartAsync("PUR", Requester, "MOV-9", Amount(50000))).Instance;

        Assert.Equal(1, oldRun.Version);
        Assert.Equal(2, newRun.Version);
        var oldAfter = await engine.Runner.DecideAsync((await engine.OpenTasksAsync(oldRun.Id)).Single().Id, "Approved", null, null, Manager, null, default);
        var newAfter = await engine.Runner.DecideAsync((await engine.OpenTasksAsync(newRun.Id)).Single().Id, "Approved", null, null, Manager, null, default);
        Assert.Equal("finance", oldAfter.Instance.CurrentStepKey);
        Assert.Equal(WorkflowInstanceStatus.Completed, newAfter.Instance.Status);
    }

    [Fact]
    public async Task Only_published_workflows_start()
    {
        var engine = await CreateAsync(mongo);
        var definition = await engine.PublishAsync("PUR", Purchase());
        definition.Status = WorkflowDefinitionStatus.Archived;
        await engine.Definitions.UpdateAsync(definition.Id, definition);

        var refusal = await Assert.ThrowsAsync<PlatformException>(() => engine.StartAsync("PUR", Requester, "MOV-11", Amount(1)));
        Assert.Equal(409, refusal.StatusCode);
    }
}
