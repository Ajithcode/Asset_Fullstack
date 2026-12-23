using A360.Domain.Notifications;
using A360.Repository.Outbox;
using A360.Repository.Sequences;
using A360.SharedPlatform.Tests.Infrastructure;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Tests.WorkflowEngine.TasksInstances;

/// <summary>Tasks / Instances › Create Task: tasks created by hand under a workflow.</summary>
[Collection(MongoCollection.Name)]
public sealed class WorkflowTaskInstanceTests(MongoFixture mongo)
{
    private static readonly DateTime T0 = WorkflowEngineHarness.T0;
    private static readonly PlatformActor Admin = new("admin", ["admin"], ["Administrator"], true, false);

    private sealed record Setup(IMongoDatabase Database, ManualClock Clock, WorkflowTaskInstanceRepository Tasks, WorkflowDefinition Workflow, WorkflowTaskInstanceService Service);

    private async Task<Setup> CreateAsync()
    {
        var database = mongo.NewDatabase();
        var clock = new ManualClock(T0);
        var tasks = new WorkflowTaskInstanceRepository(database);
        var definitions = new WorkflowDefinitionRepository(database);
        await tasks.CreateIndexesAsync();
        foreach (var name in new[] { MongoOutbox.CollectionName, MongoSequenceGenerator.CollectionName })
        {
            await database.CreateCollectionAsync(name);
        }

        await database.GetCollection<BsonDocument>(PlatformUsers.Collection).InsertManyAsync(
        [
            new BsonDocument { { "user_id", "U-1" }, { "username", "ananth.s" }, { "name", "Ananth S." }, { "status", "Active" }, { "is_deleted", false } },
            new BsonDocument { { "user_id", "U-2" }, { "username", "vijith.k" }, { "name", "Vijith K." }, { "status", "Active" }, { "is_deleted", false } },
            new BsonDocument { { "user_id", "U-3" }, { "username", "gone.user" }, { "name", "Gone" }, { "status", "Suspended" }, { "is_deleted", false } }
        ]);
        var workflow = await definitions.CreateAsync(new WorkflowDefinition
        {
            Code = "WF-0001", Name = "Maintenance WO Approval", Module = "Maintenance", Status = WorkflowDefinitionStatus.Published
        });
        var settings = new WorkflowEngineSettings();
        var service = new WorkflowTaskInstanceService(
            mongo.Client, tasks, definitions, new PlatformUsers(database), new WorkflowNumbers(new NumberingService(database, new MongoSequenceGenerator(database))),
            new WorkflowNotifier(new MongoOutbox(database, "SharedPlatform", clock), settings), clock);
        return new Setup(database, clock, tasks, workflow, service);
    }

    private static SaveWorkflowTaskInstanceRequest Form(Setup s, string assignee = "ananth.s", string? status = null, long? revision = null) => new(
        s.Workflow.Id, null, "Manager Approval", null, "High", "AST-000245", "Chiller – 300 TR", assignee, T0.AddDays(2), "Approve the chiller WO", status, revision);

    private static async Task<List<NotificationEvent>> NotificationsAsync(Setup s) =>
        (await s.Database.GetCollection<OutboxMessage>(MongoOutbox.CollectionName).Find(m => m.Type == PlatformNotifications.MessageType).ToListAsync())
        .Select(m => m.PayloadAs<NotificationEvent>()).ToList();

    [Fact]
    public async Task Creating_a_task_numbers_it_fills_the_workflow_and_assignee_and_tells_the_assignee()
    {
        var s = await CreateAsync();

        var task = await s.Service.CreateAsync(Form(s), Admin, null, null, default);

        Assert.Equal("WI-000001", task.Number);
        Assert.Equal(("Maintenance WO Approval", "WF-0001", "Maintenance"), (task.WorkflowName, task.WorkflowCode, task.Module));   // module from the workflow
        Assert.Equal(("ananth.s", "Ananth S.", WorkflowTaskInstanceStatus.Pending), (task.Assignee, task.AssigneeName, task.Status));
        var notice = Assert.Single(await NotificationsAsync(s));
        Assert.Equal(["ananth.s"], notice.RecipientUsers);
        Assert.Equal(NotificationSeverities.High, notice.Severity);
        Assert.Equal("WI-000002", (await s.Service.CreateAsync(Form(s) with { WorkflowId = null, Workflow = "Spare Parts Release", Module = "Inventory" }, Admin, null, null, default)).Number);
    }

    [Fact]
    public async Task A_task_goes_through_its_stages_and_can_be_reassigned_completed_and_cancelled()
    {
        var s = await CreateAsync();
        var task = await s.Service.CreateAsync(Form(s) with { WorkOrder = "WO-7" }, Admin, null, null, default);
        Assert.Equal(["Task Created", "Manager Approval", "Final Review", "Closed"], task.Stages);
        Assert.Equal((1, "WO-7"), (task.StageIndex, task.WorkOrder));
        var ananth = new PlatformActor("ananth.s", ["ananth.s"], [], false, false);
        var other = new PlatformActor("vijith.k", ["vijith.k"], [], false, false);

        await Assert.ThrowsAsync<PlatformException>(() => s.Service.AdvanceAsync(task.Id, other, false, null, default));
        task = await s.Service.AdvanceAsync(task.Id, ananth, false, null, default);
        Assert.Equal((2, WorkflowTaskInstanceStatus.InProgress), (task.StageIndex, task.Status));
        Assert.Equal(["Task Created", "Manager Approval"], task.StageLog.Select(l => l.Stage));

        await Assert.ThrowsAsync<WorkflowTaskInstanceValidationException>(() => s.Service.ReassignAsync(task.Id, "gone.user", Admin, null, default));
        task = await s.Service.ReassignAsync(task.Id, "vijith.k", Admin, null, default);
        Assert.Equal(("vijith.k", 2), (task.Assignee, (await NotificationsAsync(s)).Count));

        task = await s.Service.AdvanceAsync(task.Id, other, false, null, default); // the last review closes it
        Assert.Equal((3, WorkflowTaskInstanceStatus.Completed, 4), (task.StageIndex, task.Status, task.StageLog.Count));
        await Assert.ThrowsAsync<PlatformException>(() => s.Service.AdvanceAsync(task.Id, other, false, null, default));

        var second = await s.Service.CreateAsync(Form(s), Admin, null, null, default);
        Assert.Equal(WorkflowTaskInstanceStatus.Cancelled, (await s.Service.SetStatusAsync(second.Id, WorkflowTaskInstanceStatus.Cancelled, Admin, true, null, default)).Status);
    }

    [Fact]
    public async Task Required_fields_and_bad_values_are_refused_by_field()
    {
        var s = await CreateAsync();

        var invalid = await Assert.ThrowsAsync<WorkflowTaskInstanceValidationException>(() => s.Service.CreateAsync(
            new SaveWorkflowTaskInstanceRequest(null, " ", null, null, "Urgent", null, null, "gone.user", T0.AddHours(-1), null), Admin, null, null, default));

        Assert.Equal(["Assignee", "Priority", "SlaDue", "Task", "Workflow"], invalid.Errors.Keys.Order());
        Assert.Contains("no active user gone.user", invalid.Errors["Assignee"][0]);
        Assert.Contains("future", invalid.Errors["SlaDue"][0]);
        var missing = await Assert.ThrowsAsync<WorkflowTaskInstanceValidationException>(() => s.Service.CreateAsync(
            Form(s) with { SlaDue = null, Assignee = null, WorkflowId = "64b000000000000000000001" }, Admin, null, null, default));
        Assert.Equal(["Assignee", "SlaDue", "Workflow", "WorkflowId"], missing.Errors.Keys.Order());
    }

    [Fact]
    public async Task Updating_changes_fields_and_status_and_reassigning_tells_the_new_assignee()
    {
        var s = await CreateAsync();
        var task = await s.Service.CreateAsync(Form(s), Admin, null, null, default);

        s.Clock.Now = T0.AddHours(1);
        var started = await s.Service.UpdateAsync(task.Id, Form(s, status: "in progress", revision: 1), Admin, true, null, default);
        Assert.Equal((WorkflowTaskInstanceStatus.InProgress, T0.AddHours(1), 2L), (started.Status, started.StartedAt, started.Revision));
        Assert.Single(await NotificationsAsync(s));   // same assignee: no new message

        var handedOver = await s.Service.UpdateAsync(task.Id, Form(s, assignee: "U-2"), Admin, true, null, default);
        Assert.Equal(("vijith.k", "Vijith K."), (handedOver.Assignee, handedOver.AssigneeName));
        Assert.Equal(["vijith.k"], (await NotificationsAsync(s)).Last().RecipientUsers);

        Assert.Equal(409, (await Assert.ThrowsAsync<PlatformException>(() =>
            s.Service.UpdateAsync(task.Id, Form(s, assignee: "vijith.k", revision: 1), Admin, true, null, default))).StatusCode);

        var done = await s.Service.UpdateAsync(task.Id, Form(s, assignee: "vijith.k", status: "Completed"), Admin, true, null, default);
        Assert.Equal((WorkflowTaskInstanceStatus.Completed, "admin"), (done.Status, done.CompletedBy));
    }

    [Fact]
    public async Task The_assignee_may_change_only_status_and_description_and_others_nothing()
    {
        var s = await CreateAsync();
        var task = await s.Service.CreateAsync(Form(s), Admin, null, null, default);
        var ananth = new PlatformActor("ananth.s", ["ananth.s", "u-1"], ["Technician"], false, false);

        var done = await s.Service.UpdateAsync(task.Id, Form(s, status: "Completed") with { Description = "Approved, see notes" }, ananth, false, null, default);
        Assert.Equal((WorkflowTaskInstanceStatus.Completed, "Approved, see notes", "ananth.s"), (done.Status, done.Description, done.CompletedBy));

        Assert.Equal(403, (await Assert.ThrowsAsync<PlatformException>(() =>
            s.Service.UpdateAsync(task.Id, Form(s) with { Priority = "Low" }, ananth, false, null, default))).StatusCode);
        Assert.Equal(403, (await Assert.ThrowsAsync<PlatformException>(() =>
            s.Service.UpdateAsync(task.Id, Form(s), new PlatformActor("vijith.k", ["vijith.k"], [], false, false), false, null, default))).StatusCode);
    }

    [Fact]
    public async Task List_filters_overdue_counts_and_delete()
    {
        var s = await CreateAsync();
        var first = await s.Service.CreateAsync(Form(s), Admin, null, null, default);
        await s.Service.CreateAsync(Form(s, assignee: "vijith.k") with { SlaDue = T0.AddDays(10), Priority = "Low" }, Admin, null, null, default);
        var third = await s.Service.CreateAsync(Form(s) with { WorkflowId = null, Workflow = "Asset Disposal", Module = "Financial", RelatedCode = "AST-000318" }, Admin, null, null, default);
        await s.Service.UpdateAsync(third.Id, Form(s, status: "Completed") with { WorkflowId = null, Workflow = "Asset Disposal", Module = "Financial", RelatedCode = "AST-000318" }, Admin, true, null, default);

        var later = T0.AddDays(3);   // the first task's SLA (2 days) has passed
        var counts = await s.Tasks.CountsAsync(new WorkflowTaskInstanceQuery(null, later));
        Assert.Equal(new WorkflowTaskInstanceCounts(3, 2, 0, 1, 0, 1), counts);
        Assert.Equal([first.Id], (await s.Tasks.SearchAsync(new WorkflowTaskInstanceQuery(null, later, Status: "overdue"))).Items.Select(t => t.Id));
        Assert.Equal(2, (await s.Tasks.SearchAsync(new WorkflowTaskInstanceQuery(null, later, Workflow: "WF-0001"))).Total);
        Assert.Equal(1, (await s.Tasks.SearchAsync(new WorkflowTaskInstanceQuery(null, later, AssigneeKeys: ["vijith.k"]))).Total);
        Assert.Equal(1, (await s.Tasks.SearchAsync(new WorkflowTaskInstanceQuery(null, later, Search: "000318"))).Total);
        var page = await s.Tasks.SearchAsync(new WorkflowTaskInstanceQuery(null, later, Limit: 2));
        Assert.Equal((3L, 2), (page.Total, page.Items.Count));
        Assert.Equal(WorkflowTaskInstanceStatus.Overdue, WorkflowTaskInstanceResponse.From(first, later, true).Status);

        await s.Service.DeleteAsync(first.Id, Admin, null, default);
        Assert.Null(await s.Tasks.GetVisibleAsync(first.Id, null));
        Assert.Equal(2, (await s.Tasks.CountsAsync(new WorkflowTaskInstanceQuery(null, later))).Total);
        Assert.Equal(404, (await Assert.ThrowsAsync<PlatformException>(() => s.Service.DeleteAsync(first.Id, Admin, null, default))).StatusCode);
    }
}
