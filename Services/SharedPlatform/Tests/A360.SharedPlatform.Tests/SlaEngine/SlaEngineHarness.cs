using A360.Domain.Notifications;
using A360.Repository.Outbox;
using A360.Repository.Sequences;
using A360.SharedPlatform.Tests.Infrastructure;
using A360.SharedPlatform.Tests.WorkflowEngine;
using MongoDB.Driver;

namespace A360.SharedPlatform.Tests.SlaEngine;

/// <summary>The SLA Engine over a fresh database, with a clock the test moves.</summary>
public sealed class SlaEngineHarness
{
    public static readonly DateTime T0 = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    public static readonly PlatformActor Module = PlatformActor.System("Maintenance");

    public required IMongoDatabase Database { get; init; }
    public required ManualClock Clock { get; init; }
    public required SlaEngineSettings Settings { get; init; }
    public required SlaPolicyRepository Definitions { get; init; }
    public required SlaTrackerRepository Trackers { get; init; }
    public required SlaBreachRepository Breaches { get; init; }
    public required SlaReportRepository Reports { get; init; }
    public required WorkCalendarRepository Calendars { get; init; }
    public required SlaBreachService BreachService { get; init; }
    public required SlaTrackerService Service { get; init; }
    public required SlaSetupRepository Setups { get; init; }

    public static async Task<SlaEngineHarness> CreateAsync(MongoFixture mongo)
    {
        var database = mongo.NewDatabase();
        var clock = new ManualClock(T0);
        var settings = new SlaEngineSettings();
        var definitions = new SlaPolicyRepository(database);
        var trackers = new SlaTrackerRepository(database);
        var breaches = new SlaBreachRepository(database);
        await definitions.CreateIndexesAsync();
        await trackers.CreateIndexesAsync();
        await breaches.CreateIndexesAsync();
        var calendars = new WorkCalendarRepository(database);
        var setups = new SlaSetupRepository(database);
        await setups.CreateIndexesAsync();
        var times = new SlaTimeSource(new CalendarService(calendars, new HolidayListRepository(database)), setups);
        foreach (var name in new[] { MongoOutbox.CollectionName, MongoSequenceGenerator.CollectionName })
        {
            await database.CreateCollectionAsync(name);
        }

        var numbers = new SlaNumbers(new NumberingService(database, new MongoSequenceGenerator(database)));
        var notifier = new SlaNotifier(new MongoOutbox(database, "SharedPlatform", clock), settings);
        var breachService = new SlaBreachService(mongo.Client, breaches, trackers, numbers, notifier, setups, times, settings, clock);
        return new SlaEngineHarness
        {
            Database = database, Clock = clock, Settings = settings, Definitions = definitions, Trackers = trackers, Breaches = breaches,
            Reports = new SlaReportRepository(database), BreachService = breachService, Calendars = calendars, Setups = setups,
            Service = new SlaTrackerService(mongo.Client, definitions, trackers, breachService, numbers, times, settings, setups, clock)
        };
    }

    /// <summary>Work orders: response in 60 minutes, resolution in 8 hours; high priority ones (priority 10) faster.</summary>
    public async Task<(SlaPolicy Standard, SlaPolicy Urgent)> WorkOrderSlasAsync(bool warnAtRisk = true)
    {
        var standard = await Definitions.CreateAsync(new SlaPolicy
        {
            Code = "SLA-001", Name = "Work order standard", SourceModule = "Maintenance", RecordType = "WorkOrder", Status = SlaPolicyStatus.Active,
            Targets =
            [
                new SlaTargetDefinition { Key = "response", Name = "Response", TargetMinutes = 60 },
                new SlaTargetDefinition { Key = "resolution", Name = "Resolution", TargetMinutes = 480, AtRiskPercent = 75 }
            ],
            Alerts = new SlaAlertSettings { Users = ["sue.super"], Roles = ["Supervisor"], WarnAtRisk = warnAtRisk, BreachSeverity = "High" }
        });
        var urgent = await Definitions.CreateAsync(new SlaPolicy
        {
            Code = "SLA-002", Name = "Work order urgent", SourceModule = "Maintenance", RecordType = "WorkOrder", Status = SlaPolicyStatus.Active, Priority = 10,
            Conditions = [new SlaCondition { Field = "priority", Operator = SlaConditionOperators.In, Value = "High, Critical" }],
            Targets = [new SlaTargetDefinition { Key = "response", Name = "Response", TargetMinutes = 15 }, new SlaTargetDefinition { Key = "resolution", Name = "Resolution", TargetMinutes = 120 }],
            Alerts = new SlaAlertSettings { Roles = ["Manager"], WarnAtRisk = warnAtRisk, BreachSeverity = "Critical" }
        });
        return (standard, urgent);
    }

    public Task<SlaStartResult> StartAsync(string recordId, string priority = "Medium", DateTime? startedAt = null, List<string>? users = null) =>
        Service.StartAsync(new StartSlaCommand(
            "Maintenance", "WorkOrder", recordId, $"WO-{recordId}", "Pump leaking", "A-1", $"/maintenance/work-orders/{recordId}",
            new Dictionary<string, string> { ["priority"] = priority, ["site"] = "North Yard" }, users ?? ["dan.tech"], null, null, startedAt),
            Module, null, null, default);

    public Task<SlaTracker> ActAsync(SlaTracker tracker, string action, string? targetKey = null, DateTime? at = null, string? reason = null) =>
        Service.ActAsync(tracker.Id, new SlaActionCommand(action, targetKey, at, reason, null, null), Module, null, default);

    public async Task<SlaTracker> ReloadAsync(SlaTracker tracker) => (await Trackers.GetByIdAsync(tracker.Id))!;

    public async Task<List<SlaBreach>> AlertsAsync(string trackerId) =>
        [.. await Breaches.SearchAsync(new SlaBreachQuery(null, TrackerId: trackerId, Limit: 100))];

    public async Task<List<OutboxMessage>> OutboxAsync(string type) =>
        await Database.GetCollection<OutboxMessage>(MongoOutbox.CollectionName).Find(m => m.Type == type).ToListAsync();

    public async Task<List<NotificationEvent>> InAppAsync() =>
        (await OutboxAsync(PlatformNotifications.MessageType)).Select(m => m.PayloadAs<NotificationEvent>()).ToList();

    public Task<SlaScanResult> ScanAtAsync(DateTime at)
    {
        Clock.Now = at;
        return Service.ScanAsync(default);
    }

    public static PlatformActor Person(string name, params string[] roles) => new(name, [name.ToLowerInvariant()], roles, false, false);
}
