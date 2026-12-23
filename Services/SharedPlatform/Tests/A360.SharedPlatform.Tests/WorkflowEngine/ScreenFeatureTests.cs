using A360.Domain.Notifications;
using A360.Repository.Outbox;
using A360.SharedPlatform.Domain.DocumentEngine.AccessControl;
using A360.SharedPlatform.Tests.Infrastructure;
using MongoDB.Bson;
using MongoDB.Driver;
using static A360.SharedPlatform.Tests.WorkflowEngine.WorkflowEngineHarness;

namespace A360.SharedPlatform.Tests.WorkflowEngine;

/// <summary>What the four Workflow Engine screens add: builder elements, send back, delegation, settings, the lists and the SLA figures.</summary>
[Collection(MongoCollection.Name)]
public sealed class ScreenFeatureTests(MongoFixture mongo)
{
    private static readonly PlatformActor Requester = Person("req.user", "Storekeeper");
    private static readonly PlatformActor Boss = Person("boss", "Manager");

    private static PlatformCaller Caller(PlatformActor actor, params string[] actions) =>
        new(actor, new A360.Security.CallerAccess(null, false, [new A360.Security.ModuleAccess(PlatformAccess.PermissionModule, [.. actions])]), null, null);

    private static WorkflowStep Auto(string key, string kind, params WorkflowAssignee[] to) =>
        new() { Key = key, Name = key, Type = WorkflowStepTypes.Automatic, Kind = kind, Assignees = [.. to] };

    private static WorkflowGraph Line(params WorkflowStep[] steps)
    {
        var all = steps.Prepend(Start()).Append(End("done")).ToList();
        var graph = new WorkflowGraph { Steps = [.. all] };
        for (var i = 0; i < all.Count - 1; i++)
        {
            graph.Transitions.Add(Arrow(all[i].Key, all[i + 1].Key, all[i].Type == WorkflowStepTypes.Approval ? WorkflowOutcomes.Approved : null));
            if (all[i].Type != WorkflowStepTypes.Approval) continue;
            if (graph.Step("refused") is null) graph.Steps.Add(End("refused", WorkflowInstanceStatus.Rejected));
            graph.Transitions.Add(Arrow(all[i].Key, "refused", WorkflowOutcomes.Rejected));
        }

        return graph;
    }

    private static Task UserAsync(WorkflowEngineHarness engine, string name, string? role = null, string? email = null) =>
        engine.Database.GetCollection<BsonDocument>(PlatformUsers.Collection).InsertOneAsync(new BsonDocument
        {
            { "user_id", "U-" + name }, { "username", name }, { "name", name.ToUpperInvariant() }, { "email", email ?? $"{name}@x.test" }, { "primary_role", role ?? "" },
            { "status", "Active" }, { "is_deleted", false }
        });

    [Fact]
    public async Task Automatic_steps_are_passed_and_noted_and_a_notification_step_really_notifies()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("AUT", Line(Auto("validate", "system"), Auto("tell", WorkflowStepKinds.Notification), Auto("tell ops", WorkflowStepKinds.Notification, Role("Ops"))));

        var run = (await engine.StartAsync("AUT", Requester)).Instance;

        Assert.Equal(WorkflowInstanceStatus.Completed, run.Status);
        Assert.Contains(run.History, h => h.StepKey == "validate" && h.Action == WorkflowHistoryActions.Routed);
        var notices = await engine.NotificationsAsync(NotificationEventTypes.WorkflowNotice);
        Assert.Equal(2, notices.Count);
        Assert.Contains(notices, n => n.RecipientUsers!.SequenceEqual(["req.user"]));
        Assert.Contains(notices, n => n.RecipientRoles!.SequenceEqual(["Ops"]));
    }

    [Fact]
    public void Automatic_steps_need_one_plain_arrow_timers_a_time_and_a_loop_of_them_is_refused()
    {
        var parallel = Line(Auto("fork", WorkflowStepKinds.Parallel));
        parallel.Transitions.Add(Arrow("fork", "done"));
        Assert.Contains(WorkflowGraphValidator.Validate(parallel), i => i.StepKey == "fork" && i.Severity == WorkflowValidationIssue.Error);
        Assert.Contains(WorkflowGraphValidator.Validate(Line(new WorkflowStep { Key = "wait", Name = "wait", Type = WorkflowStepTypes.Timer })),
            i => i.StepKey == "wait" && i.Severity == WorkflowValidationIssue.Error);

        var loop = Line(Auto("a", "system"), new WorkflowStep { Key = "check", Name = "check", Type = WorkflowStepTypes.Condition });
        loop.Transitions.Add(Arrow("check", "a", condition: new WorkflowCondition { Field = "x", Operator = WorkflowConditionOperators.Equal, Value = "1" }));
        Assert.Contains(WorkflowGraphValidator.Validate(loop), i => i.Severity == WorkflowValidationIssue.Error && i.Message.Contains("loop"));

        var system = WorkflowGraphValidator.Validate(Line(Auto("post", "integration")));
        Assert.DoesNotContain(system, i => i.Severity == WorkflowValidationIssue.Error);
        Assert.Contains(system, i => i.StepKey == "post"); // said plainly: it is only noted
    }

    [Fact]
    public async Task A_timer_holds_the_run_until_its_time_is_over()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("TIM", Line(new WorkflowStep { Key = "wait", Name = "wait", Type = WorkflowStepTypes.Timer, SlaHours = 4 }, Approval("manager", assignees: Role("Manager"))));
        var id = (await engine.StartAsync("TIM", Requester)).Instance.Id;
        Assert.Equal(T0.AddHours(4), (await engine.InstanceAsync(id)).ResumeAt);

        engine.Clock.Now = T0.AddHours(3);
        Assert.Equal(0, (await engine.Sla().ScanAsync(default)).Resumed);
        Assert.Empty(await engine.OpenTasksAsync(id));

        engine.Clock.Now = T0.AddHours(4);
        Assert.Equal(1, (await engine.Sla().ScanAsync(default)).Resumed);
        Assert.Single(await engine.OpenTasksAsync(id));
        Assert.Null((await engine.InstanceAsync(id)).ResumeAt);
        Assert.Equal(0, (await engine.Sla().ScanAsync(default)).Resumed);
    }

    [Fact]
    public async Task A_request_sent_back_waits_for_the_requester_and_then_starts_the_step_again()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("PUR", Purchase());
        var id = (await engine.StartAsync("PUR", Requester, data: new() { ["amount"] = "50" })).Instance.Id;
        var task = Assert.Single(await engine.OpenTasksAsync(id));

        await Assert.ThrowsAsync<PlatformException>(() => engine.Runner.SendBackAsync(task.Id, "x", Person("stranger"), null, default));
        await engine.Runner.SendBackAsync(task.Id, "Attach a quotation", Boss, null, default);

        var run = await engine.InstanceAsync(id);
        Assert.True(run.SentBack);
        Assert.Equal(WorkflowInstanceStatus.Running, run.Status);
        var rework = Assert.Single(await engine.OpenTasksAsync(id));
        Assert.Equal(["req.user"], rework.AssignedUsers);
        Assert.Null(rework.DueAt);
        await Assert.ThrowsAsync<PlatformException>(() => engine.Runner.DecideAsync(rework.Id, WorkflowOutcomes.Resubmitted, null, null, Boss, null, default));

        await engine.Runner.DecideAsync(rework.Id, WorkflowOutcomes.Resubmitted, "Attached", new Dictionary<string, string?> { ["amount"] = "20000" }, Requester, null, default);
        run = await engine.InstanceAsync(id);
        Assert.False(run.SentBack);
        var again = Assert.Single(await engine.OpenTasksAsync(id));
        Assert.Equal(("manager", WorkflowStepTypes.Approval), (again.StepKey, again.Kind));

        await engine.Runner.DecideAsync(again.Id, WorkflowOutcomes.Approved, null, null, Boss, null, default);
        Assert.Equal("finance", Assert.Single(await engine.OpenTasksAsync(id)).StepKey); // the new amount counts
        Assert.Equal([WorkflowHistoryActions.SentBack, WorkflowHistoryActions.Resubmitted, WorkflowHistoryActions.Decided],
            (await engine.InstanceAsync(id)).History.Where(h => h.Outcome is not null).Select(h => h.Action));
    }

    [Fact]
    public async Task A_step_only_allows_the_actions_it_lists()
    {
        var engine = await CreateAsync(mongo);
        var step = Approval("manager", assignees: Role("Manager"));
        step.Actions = [WorkflowStepActions.Approve];
        step.AllowReassignment = false;
        await engine.PublishAsync("ACT", Line(step));
        var id = (await engine.StartAsync("ACT", Requester)).Instance.Id;
        var task = Assert.Single(await engine.OpenTasksAsync(id));

        await Assert.ThrowsAsync<PlatformException>(() => engine.Runner.DecideAsync(task.Id, WorkflowOutcomes.Rejected, "no", null, Boss, null, default));
        await Assert.ThrowsAsync<PlatformException>(() => engine.Runner.SendBackAsync(task.Id, "x", Boss, null, default));
        await engine.Runner.DecideAsync(task.Id, WorkflowOutcomes.Approved, null, null, Boss, null, default);
        Assert.Equal(WorkflowInstanceStatus.Completed, (await engine.InstanceAsync(id)).Status);
    }

    [Fact]
    public async Task Groups_and_the_requesters_manager_are_looked_up_when_the_task_is_made()
    {
        var engine = await CreateAsync(mongo);
        await UserAsync(engine, "req.user");
        await UserAsync(engine, "lead");
        var managerId = ObjectId.GenerateNewId();
        await engine.Database.GetCollection<BsonDocument>(WorkflowPeople.EmployeeCollection).InsertManyAsync(
        [
            new BsonDocument { { "_id", managerId }, { "email", "LEAD@x.test" } },
            new BsonDocument { { "email", "req.user@x.test" }, { "employment", new BsonDocument("reporting_manager", new BsonDocument("id", managerId.ToString())) } }
        ]);
        await new A360.SharedPlatform.Repository.DocumentEngine.AccessControl.DocumentGroupRepository(engine.Database).CreateAsync(new DocumentUserGroup
        {
            Code = "GRP-1", Name = "Buyers", Status = DocumentGroupStatus.Active,
            Members = [new DocumentGroupMember { Type = "User", Principal = "asha" }, new DocumentGroupMember { Type = "Role", Principal = "Buyer" }]
        });
        await engine.PublishAsync("PPL", Line(
            Approval("mgr", assignees: new WorkflowAssignee { Type = WorkflowAssigneeTypes.Manager }),
            Approval("grp", assignees: new WorkflowAssignee { Type = WorkflowAssigneeTypes.Group, Value = "buyers" })));

        var id = (await engine.StartAsync("PPL", Requester)).Instance.Id;
        var first = Assert.Single(await engine.OpenTasksAsync(id));
        Assert.Equal(["lead"], first.AssignedUsers);
        await engine.Runner.DecideAsync(first.Id, WorkflowOutcomes.Approved, null, null, Person("lead"), null, default);
        var second = Assert.Single(await engine.OpenTasksAsync(id));
        Assert.Equal((new[] { "asha" }, new[] { "Buyer" }), (second.AssignedUsers.ToArray(), second.AssignedRoles.ToArray()), new Pairs());

        // Nobody's manager is known for this one: the fallback roles get it, and the history says so.
        var unknown = (await engine.StartAsync("PPL", Person("unknown"))).Instance;
        Assert.Equal(engine.Settings.FallbackRoles, Assert.Single(await engine.OpenTasksAsync(unknown.Id)).AssignedRoles);
        Assert.Contains(unknown.History, h => h.Remarks?.StartsWith("No assignee") == true);
    }

    private sealed class Pairs : IEqualityComparer<(string[], string[])>
    {
        public bool Equals((string[], string[]) x, (string[], string[]) y) => x.Item1.SequenceEqual(y.Item1) && x.Item2.SequenceEqual(y.Item2);
        public int GetHashCode((string[], string[]) obj) => 0;
    }

    [Fact]
    public async Task A_delegate_decides_only_while_it_lasts_only_that_workflow_and_never_on_the_delegators_own_request()
    {
        var engine = await CreateAsync(mongo);
        await UserAsync(engine, "boss", "Manager");
        await engine.PublishAsync("PUR", Purchase());
        await engine.PublishAsync("OTH", Purchase());
        var delegateActor = Person("deputy");
        await engine.DelegationRows.CreateAsync(new WorkflowDelegation
        {
            FromUser = "boss", FromKeys = ["boss"], ToUser = "deputy", ToName = "Deputy", ToKeys = ["deputy"], WorkflowCode = "PUR", FromDay = "2026-12-01", UntilDay = "2026-12-02",
            StartsAt = T0.AddHours(1), EndsAt = T0.AddDays(1)
        });
        var run = (await engine.StartAsync("PUR", Requester)).Instance;
        var other = (await engine.StartAsync("OTH", Requester)).Instance;
        var own = (await engine.StartAsync("PUR", Boss)).Instance;
        Task<DecideTaskResult> Approve(string task) => engine.Runner.DecideAsync(task, WorkflowOutcomes.Approved, null, null, delegateActor, null, default);
        var task = Assert.Single(await engine.OpenTasksAsync(run.Id));

        await Assert.ThrowsAsync<PlatformException>(() => Approve(task.Id)); // not started
        engine.Clock.Now = T0.AddDays(1);
        await Assert.ThrowsAsync<PlatformException>(() => Approve(task.Id)); // over
        engine.Clock.Now = T0.AddHours(2);
        await Assert.ThrowsAsync<PlatformException>(async () => await Approve((await engine.OpenTasksAsync(other.Id))[0].Id));
        await Assert.ThrowsAsync<PlatformException>(async () => await Approve((await engine.OpenTasksAsync(own.Id))[0].Id));

        var access = await engine.Delegations.ForAsync(delegateActor, null, default);
        var row = WorkflowRunRowEndpoints.Row(await engine.InstanceAsync(run.Id), [task], true, Caller(delegateActor), access, new Dictionary<string, string>(), engine.Settings, engine.Clock.Now);
        Assert.True(row.Task!.CanAct);
        Assert.Equal("BOSS", row.Task.ActingFor);
        await Approve(task.Id);
        Assert.Contains("(for BOSS)", (await engine.InstanceAsync(run.Id)).History.Single(h => h.Action == WorkflowHistoryActions.Decided).Remarks);
    }

    [Fact]
    public async Task Rows_say_what_the_caller_may_do()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("PUR", Purchase());
        var run = (await engine.StartAsync("PUR", Requester)).Instance;
        var open = await engine.OpenTasksAsync(run.Id);
        WorkflowRunRow Row(PlatformCaller c) => WorkflowRunRowEndpoints.Row(run, open, false, c, [], new Dictionary<string, string>(), engine.Settings, engine.Clock.Now);

        var boss = Row(Caller(Boss));
        Assert.True(boss.Task!.CanAct && boss.Task.CanSendBack && boss.Task.CanHandOn);
        Assert.Equal(["Manager"], boss.Task.Assignees);
        Assert.False(boss.CanCancel);
        var requester = Row(Caller(Requester));
        Assert.False(requester.Task!.CanAct || requester.Task.CanSendBack || requester.Task.CanHandOn);
        Assert.True(requester.CanCancel);
        Assert.Equal(["done", "current", "todo"], requester.Trail.Select(t => t.State));
    }

    [Fact]
    public async Task Settings_give_a_default_due_time_and_say_which_messages_are_sent()
    {
        var engine = await CreateAsync(mongo);
        await engine.Setups.CreateAsync(new WorkflowSetup { DefaultSlaHours = 16, NotifyOnStart = true, NotifyOnComplete = false, AllowParallelVersions = false });
        await engine.PublishAsync("PUR", Purchase(managerSla: null));

        var run = (await engine.StartAsync("PUR", Requester)).Instance;
        var task = Assert.Single(await engine.OpenTasksAsync(run.Id));
        Assert.Equal(T0.AddHours(16), task.DueAt);
        Assert.Single(await engine.NotificationsAsync(NotificationEventTypes.WorkflowNotice));
        await engine.Runner.DecideAsync(task.Id, WorkflowOutcomes.Rejected, "no", null, Boss, null, default);
        Assert.Empty(await engine.NotificationsAsync(NotificationEventTypes.WorkflowFinished));
    }

    [Fact]
    public async Task An_older_version_starts_only_when_the_settings_allow_it()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("PUR", Purchase());
        await engine.PublishAsync("PUR", Purchase(managerSla: 2));
        var old = new StartWorkflowCommand("PUR", null, null, null, null, null, "old", null, null, null, null, null, null, Version: 1);
        await Assert.ThrowsAsync<PlatformException>(() => engine.Runner.StartAsync(old, Requester, default));

        await engine.Setups.CreateAsync(new WorkflowSetup { AllowParallelVersions = true });
        Assert.Equal(1, (await engine.Runner.StartAsync(old, Requester, default)).Instance.Version);
        Assert.Equal(2, (await engine.StartAsync("PUR", Requester)).Instance.Version);
        Assert.Equal(2, (await engine.Instances.CountByDefinitionAsync(null)).Values.Single());
    }

    [Fact]
    public async Task Reminders_go_out_once_and_steps_can_be_silent()
    {
        var engine = await CreateAsync(mongo);
        var step = Approval("manager", slaHours: 10, assignees: Role("Manager"));
        step.ReminderHours = 4;
        step.SendNotification = false;
        step.Priority = "High";
        await engine.PublishAsync("REM", Line(step));
        var run = (await engine.StartAsync("REM", Requester)).Instance;
        Assert.Equal("High", Assert.Single(await engine.OpenTasksAsync(run.Id)).Priority);
        Assert.Empty(await engine.NotificationsAsync(NotificationEventTypes.WorkflowTaskAssigned));

        Assert.Equal(0, (await engine.Sla().ScanAsync(default)).Reminders);
        engine.Clock.Now = T0.AddHours(6);
        Assert.Equal(1, (await engine.Sla().ScanAsync(default)).Reminders);
        Assert.Equal(0, (await engine.Sla().ScanAsync(default)).Reminders);
        Assert.Single(await engine.NotificationsAsync(NotificationEventTypes.WorkflowNotice));
    }

    private static Task<WorkflowSlaRule> RuleAsync(WorkflowEngineHarness engine, Action<WorkflowSlaRule> change)
    {
        var rule = new WorkflowSlaRule
        {
            Code = "SLR-0001", Name = "Purchase SLA", Module = "Movement & Custody", WorkflowId = "x", WorkflowCode = "PUR", WorkflowName = "PUR workflow", SlaHours = 10,
            Status = WorkflowSlaRuleStatus.Active, WarnAtPercent = 50,
            Levels = [new() { Role = "Assignee", UpToHours = 4 }, new() { Role = "Team Lead", UpToHours = 8 }, new() { Role = "Plant Head" }]
        };
        change(rule);
        return engine.SlaRules.CreateAsync(rule);
    }

    [Fact]
    public async Task A_rules_own_ladder_warning_time_channels_and_recipients_are_used()
    {
        var engine = await CreateAsync(mongo);
        await RuleAsync(engine, r => { r.Channels = ["Email"]; r.Recipients = ["Line Manager", "Auditor"]; });
        await engine.PublishAsync("PUR", Purchase(managerSla: null));
        var run = (await engine.StartAsync("PUR", Requester)).Instance;
        var task = Assert.Single(await engine.OpenTasksAsync(run.Id));
        Assert.Equal((T0.AddHours(10), T0.AddHours(5)), (task.DueAt, task.AtRiskAt));
        Assert.Equal([T0.AddHours(4), T0.AddHours(8)], task.Escalations.Select(e => WorkflowSlaMonitor.EscalateAt(e, task.DueAt!.Value)));
        Assert.Equal(["Auditor"], task.AlertRoles);

        engine.Clock.Now = T0.AddHours(11);
        var scan = await engine.Sla().ScanAsync(default);
        Assert.Equal((1, 2), (scan.Breaches, scan.Escalations));
        Assert.Empty(await engine.NotificationsAsync(NotificationEventTypes.WorkflowSlaBreached)); // email only
        var alerts = (await engine.Database.GetCollection<OutboxMessage>(MongoOutbox.CollectionName).Find(m => m.Type == WorkflowAlertHandler.MessageType).ToListAsync())
            .Select(m => m.PayloadAs<WorkflowAlertMessage>()).ToList();
        Assert.Equal(3, alerts.Count);
        Assert.All(alerts, a => Assert.Equal(["Email"], a.Channels));
        Assert.Contains("Auditor", alerts.Single(a => a.Alert.EventType == NotificationEventTypes.WorkflowSlaBreached).Alert.RecipientRoles!);
    }

    [Fact]
    public async Task Without_auto_escalation_levels_are_applied_by_hand_until_the_top_and_resolving_ends_it()
    {
        var engine = await CreateAsync(mongo);
        await RuleAsync(engine, r => { r.AutoEscalation = false; r.NotifyOnBreach = false; });
        await engine.PublishAsync("PUR", Purchase(managerSla: null));
        var run = (await engine.StartAsync("PUR", Requester)).Instance;
        var id = Assert.Single(await engine.OpenTasksAsync(run.Id)).Id;
        engine.Clock.Now = T0.AddHours(30);
        Assert.Equal(0, (await engine.Sla().ScanAsync(default)).Escalations);
        Assert.Empty(await engine.NotificationsAsync(NotificationEventTypes.WorkflowSlaBreached));

        var task = await engine.Sla().EscalateNowAsync(id, "admin", null, default);
        var row = WorkflowSlaEndpoints.Breach(task, engine.Clock.Now, 80, true)!;
        Assert.Equal(("Escalated", 2, "Team Lead", 3, true), (row.Status, row.Level, row.LevelName, row.Levels, row.CanEscalate));
        await engine.Sla().EscalateNowAsync(id, "admin", null, default);
        await Assert.ThrowsAsync<PlatformException>(() => engine.Sla().EscalateNowAsync(id, "admin", null, default));

        Assert.True(await engine.Tasks.ResolveAlertAsync(id, "admin", "Called them", engine.Clock.Now));
        Assert.False(await engine.Tasks.ResolveAlertAsync(id, "admin", null, engine.Clock.Now));
        Assert.Equal("Resolved", WorkflowSlaEndpoints.Breach((await engine.Tasks.GetByIdAsync(id))!, engine.Clock.Now, 80, true)!.Status);
    }

    [Fact]
    public void The_overview_counts_what_was_finished_in_time()
    {
        var now = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
        WorkflowTask Task(DateTime due, DateTime? done) => new()
        {
            Status = done is null ? WorkflowTaskStatus.Open : WorkflowTaskStatus.Completed, AssignedAt = due.AddHours(-10), DueAt = due, CompletedAt = done
        };
        var overview = WorkflowSlaEndpoints.Overview(
        [
            Task(now.AddDays(-1), now.AddDays(-1).AddHours(-5)), Task(now.AddDays(-2), now.AddDays(-2).AddHours(5)), // one in time, one late
            Task(now.AddDays(-40), now.AddDays(-40).AddHours(5)),                                                    // the month before: late
            Task(now.AddHours(-1), null), Task(now.AddHours(3), null), Task(now.AddHours(5), null)
        ], now, TimeSpan.Zero);

        Assert.Equal((50.0, 1, 1, 1, 10.0, 50.0), (overview.Compliance, overview.CompletedWithin, overview.Breached, overview.AtRisk, overview.AverageResolutionHours, overview.Improvement));
        Assert.Equal(["Jul", "Aug", "Sep", "Oct", "Nov", "Dec"], overview.Trend.Select(t => t.Month));
        Assert.Equal((0.0, 1), (overview.Trend[4].Compliance, overview.Trend[4].Breaches));
        Assert.Equal((50.0, 2), (overview.Trend[5].Compliance, overview.Trend[5].Breaches));
        var empty = WorkflowSlaEndpoints.Overview([], now, TimeSpan.Zero);
        Assert.Null(empty.Compliance);
        Assert.Null(empty.Improvement);
    }

    [Fact]
    public void A_test_run_walks_the_design_with_the_sample_data()
    {
        var high = WorkflowDefinitionEndpoints.TestRun(Purchase(), new Dictionary<string, string?> { ["amount"] = "20000" });
        Assert.True(high.Passed);
        Assert.Equal(["start", "manager", "check", "finance", "done"], high.Path.Select(p => p.Key));
        Assert.Equal(4, WorkflowDefinitionEndpoints.TestRun(Purchase(), null).Path.Count);
        var broken = Purchase();
        broken.Transitions.RemoveAt(0);
        Assert.False(WorkflowDefinitionEndpoints.TestRun(broken, null).Passed);
        foreach (var type in WorkflowTypes.All) Assert.True(WorkflowDefinitionEndpoints.TestRun(WorkflowDefinitionEndpoints.Starter(type), null).Passed, type);
    }

    [Fact]
    public async Task The_saved_number_prefix_is_used_for_runs()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("NUM", Line(Auto("note", "system")));
        Assert.StartsWith("WFI-", (await engine.StartAsync("NUM", Requester)).Instance.Number);

        await engine.Setups.CreateAsync(new WorkflowSetup { NumberPrefix = "WX-", UpdatedAt = DateTime.UtcNow });

        Assert.StartsWith("WX-", (await engine.StartAsync("NUM", Requester)).Instance.Number);
    }

    [Fact]
    public async Task Comments_and_files_dont_undo_or_get_undone_by_a_decision()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("PUR", Purchase());
        var id = (await engine.StartAsync("PUR", Requester)).Instance.Id;
        var u = Builders<WorkflowInstance>.Update;
        Assert.True(await engine.Instances.ChangeNotesAsync(id, u.Push(x => x.Comments, new WorkflowComment { By = "a", At = T0, Text = "hi" })));
        await engine.Runner.DecideAsync((await engine.OpenTasksAsync(id))[0].Id, WorkflowOutcomes.Approved, null, null, Boss, null, default);
        Assert.Equal("hi", Assert.Single((await engine.InstanceAsync(id)).Comments).Text);
        Assert.False(await engine.Instances.ChangeNotesAsync(ObjectId.GenerateNewId().ToString(), u.Push(x => x.Comments, new WorkflowComment { By = "a", Text = "x" })));
    }
}
