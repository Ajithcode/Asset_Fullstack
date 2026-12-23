using A360.Domain.Notifications;
using A360.Repository.Outbox;
using A360.Repository.Sequences;
using A360.SharedPlatform.Tests.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Driver;

namespace A360.SharedPlatform.Tests.WorkflowEngine;

public sealed class ManualClock(DateTime start) : TimeProvider
{
    public DateTime Now { get; set; } = start;

    public override DateTimeOffset GetUtcNow() => new(Now, TimeSpan.Zero);
}

/// <summary>The Workflow Engine over a fresh database, with a clock the test moves.</summary>
public sealed class WorkflowEngineHarness
{
    public static readonly DateTime T0 = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    public required IMongoDatabase Database { get; init; }
    public required ManualClock Clock { get; init; }
    public required WorkflowEngineSettings Settings { get; init; }
    public required WorkflowDefinitionRepository Definitions { get; init; }
    public required WorkflowVersionRepository Versions { get; init; }
    public required WorkflowInstanceRepository Instances { get; init; }
    public required WorkflowTaskRepository Tasks { get; init; }
    public required WorkflowNotifier Notifier { get; init; }
    public required WorkflowRunner Runner { get; init; }
    public required WorkCalendarRepository Calendars { get; init; }
    public required WorkflowSlaCalendar SlaCalendar { get; init; }
    public required WorkflowSlaRuleRepository SlaRules { get; init; }
    public required WorkflowEscalationTemplateRepository EscalationTemplates { get; init; }

    public required WorkflowSetupRepository Setups { get; init; }
    public required WorkflowDelegationRepository DelegationRows { get; init; }
    public required WorkflowDelegations Delegations { get; init; }

    public static async Task<WorkflowEngineHarness> CreateAsync(MongoFixture mongo)
    {
        var database = mongo.NewDatabase();
        var clock = new ManualClock(T0);
        var settings = new WorkflowEngineSettings();
        var definitions = new WorkflowDefinitionRepository(database);
        var versions = new WorkflowVersionRepository(database);
        var instances = new WorkflowInstanceRepository(database);
        var tasks = new WorkflowTaskRepository(database);
        await definitions.CreateIndexesAsync();
        await versions.CreateIndexesAsync();
        await instances.CreateIndexesAsync();
        await tasks.CreateIndexesAsync();
        // Create the collections up front: a transaction can't create one while other writes race on it.
        foreach (var name in new[] { MongoOutbox.CollectionName, MongoSequenceGenerator.CollectionName })
        {
            await database.CreateCollectionAsync(name);
        }

        var notifier = new WorkflowNotifier(new MongoOutbox(database, "SharedPlatform", clock), settings);
        var numbers = new WorkflowNumbers(new NumberingService(database, new MongoSequenceGenerator(database)));
        var calendars = new WorkCalendarRepository(database);
        var slaCalendar = new WorkflowSlaCalendar(new CalendarService(calendars, new HolidayListRepository(database)), calendars);
        var slaRules = new WorkflowSlaRuleRepository(database);
        var escalationTemplates = new WorkflowEscalationTemplateRepository(database);
        await slaRules.CreateIndexesAsync();
        await escalationTemplates.CreateIndexesAsync();
        var setups = new WorkflowSetupRepository(database);
        var delegationRows = new WorkflowDelegationRepository(database);
        await setups.CreateIndexesAsync();
        await delegationRows.CreateIndexesAsync();
        var users = new PlatformUsers(database);
        var delegations = new WorkflowDelegations(delegationRows, users, clock);
        var people = new WorkflowPeople(database, users, new A360.SharedPlatform.Repository.DocumentEngine.AccessControl.DocumentGroupRepository(database));
        var taskSla = new WorkflowTaskSla(slaCalendar, slaRules, escalationTemplates, settings, setups);
        return new WorkflowEngineHarness
        {
            Database = database, Clock = clock, Settings = settings, Definitions = definitions, Versions = versions, Instances = instances,
            Tasks = tasks, Notifier = notifier, Calendars = calendars, SlaCalendar = slaCalendar, SlaRules = slaRules, EscalationTemplates = escalationTemplates,
            Setups = setups, DelegationRows = delegationRows, Delegations = delegations,
            Runner = new WorkflowRunner(mongo.Client, definitions, versions, instances, tasks, numbers, notifier, taskSla, settings, clock, people, delegations, setups)
        };
    }

    /// <summary>Office hours: Monday to Friday 09:00–17:00 UTC.</summary>
    public Task<WorkCalendar> OfficeCalendarAsync(string code = "CAL-001", string status = WorkCalendarStatus.Active) =>
        Calendars.CreateAsync(new WorkCalendar
        {
            Code = code, Name = "Office", TimeZone = "UTC", Status = status,
            Week = CalendarText.Days.Select(d => new WorkingDay
            {
                Day = d, Shifts = d is "Saturday" or "Sunday" ? [] : [new WorkingShift { Start = "09:00", End = "17:00" }]
            }).ToList()
        });

    public WorkflowSlaMonitor Sla() => new(Tasks, Runner, Notifier, Settings, NullLogger<WorkflowSlaMonitor>.Instance, Clock);

    /// <summary>Saves the graph as a new published version of workflow <paramref name="code"/> (as POST .../publish does).</summary>
    public async Task<WorkflowDefinition> PublishAsync(string code, WorkflowGraph graph, string? module = "Movement & Custody", string? trigger = null)
    {
        var definition = await Definitions.GetByCodeAsync(code, null);
        if (definition is null)
        {
            definition = await Definitions.CreateAsync(new WorkflowDefinition
            {
                Code = code, Name = $"{code} workflow", Module = module, RecordType = "Asset Movement", TriggerEvent = trigger,
                Status = WorkflowDefinitionStatus.Draft
            });
        }

        var issues = WorkflowGraphValidator.Validate(graph);
        Assert.DoesNotContain(issues, i => i.Severity == WorkflowValidationIssue.Error);
        var version = new WorkflowVersion
        {
            DefinitionId = definition.Id, Code = code, Name = definition.Name, Module = module, RecordType = definition.RecordType,
            TriggerEvent = trigger, Version = definition.LatestVersion + 1, Graph = graph, PublishedAt = Clock.Now
        };
        await Versions.CreateAsync(version);
        definition.Draft = graph;
        definition.LatestVersion = version.Version;
        definition.PublishedVersion = version.Version;
        definition.PublishedAt = Clock.Now;
        definition.Status = WorkflowDefinitionStatus.Published;
        await Definitions.UpdateAsync(definition.Id, definition);
        return definition;
    }

    public Task<StartWorkflowResult> StartAsync(
        string code, PlatformActor by, string? sourceId = null, Dictionary<string, string?>? data = null) =>
        Runner.StartAsync(new StartWorkflowCommand(code, null, null, null, sourceId, sourceId, $"Request {sourceId}", null, null, data, null, null, null),
            by, default);

    public async Task<List<WorkflowTask>> OpenTasksAsync(string instanceId) =>
        (await Tasks.ForInstanceAsync(instanceId)).Where(t => t.Status == WorkflowTaskStatus.Open).ToList();

    public async Task<WorkflowInstance> InstanceAsync(string id) => (await Instances.GetByIdAsync(id))!;

    public async Task<List<NotificationEvent>> NotificationsAsync(string? type = null) =>
        (await Database.GetCollection<OutboxMessage>(MongoOutbox.CollectionName).Find(m => m.Type == WorkflowNotifier.MessageType).ToListAsync())
        .Select(m => m.PayloadAs<NotificationEvent>())
        .Where(e => type is null || e.EventType == type)
        .ToList();

    public static PlatformActor Person(string name, params string[] roles) => new(name, [name.ToLowerInvariant()], roles, false, false);

    // ----- Graph building blocks -----

    public static WorkflowStep Start() => new() { Key = "start", Name = "Start", Type = WorkflowStepTypes.Start };

    public static WorkflowStep End(string key, string result = WorkflowInstanceStatus.Completed) =>
        new() { Key = key, Name = key, Type = WorkflowStepTypes.End, EndResult = result };

    public static WorkflowStep Approval(string key, string mode = WorkflowApprovalModes.Any, double? slaHours = null, params WorkflowAssignee[] assignees) =>
        new() { Key = key, Name = key, Type = WorkflowStepTypes.Approval, ApprovalMode = mode, SlaHours = slaHours, Assignees = [.. assignees] };

    public static WorkflowAssignee Role(string role) => new() { Type = WorkflowAssigneeTypes.Role, Value = role };

    public static WorkflowAssignee User(string user) => new() { Type = WorkflowAssigneeTypes.User, Value = user };

    public static WorkflowTransition Arrow(string from, string to, string? outcome = null, WorkflowCondition? condition = null) =>
        new() { From = from, To = to, Outcome = outcome, Condition = condition };

    /// <summary>
    /// Manager approves; above 10,000 Finance approves too. Rejection anywhere ends the run as Rejected.
    /// start → manager -(Approved)→ check -(amount &gt; 10000)→ finance → done; check (default) → done.
    /// </summary>
    public static WorkflowGraph Purchase(double? managerSla = 8) => new()
    {
        Steps =
        [
            Start(),
            Approval("manager", slaHours: managerSla, assignees: Role("Manager")),
            new WorkflowStep { Key = "check", Name = "Amount check", Type = WorkflowStepTypes.Condition },
            Approval("finance", assignees: Role("Finance")),
            End("done"),
            End("refused", WorkflowInstanceStatus.Rejected)
        ],
        Transitions =
        [
            Arrow("start", "manager"),
            Arrow("manager", "check", WorkflowOutcomes.Approved),
            Arrow("manager", "refused", WorkflowOutcomes.Rejected),
            Arrow("check", "finance", condition: new WorkflowCondition { Field = "amount", Operator = WorkflowConditionOperators.GreaterThan, Value = "10000" }),
            Arrow("check", "done"),
            Arrow("finance", "done", WorkflowOutcomes.Approved),
            Arrow("finance", "refused", WorkflowOutcomes.Rejected)
        ]
    };
}
