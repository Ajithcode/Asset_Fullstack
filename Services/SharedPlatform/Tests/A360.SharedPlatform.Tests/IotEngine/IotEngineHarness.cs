using System.Text.Json;
using A360.Domain.Notifications;
using A360.Repository.Outbox;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using A360.SharedPlatform.Tests.Infrastructure;
using A360.SharedPlatform.Tests.WorkflowEngine;
using MongoDB.Driver;

namespace A360.SharedPlatform.Tests.IotEngine;

/// <summary>The IoT Engine over a fresh database, with a clock the test moves.</summary>
public sealed class IotEngineHarness
{
    public static readonly DateTime T0 = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    public required IMongoDatabase Database { get; init; }
    public required ManualClock Clock { get; init; }
    public required IotEngineSettings Settings { get; init; }
    public required IotConnectionRepository Connections { get; init; }
    public required IotDeviceRepository Devices { get; init; }
    public required IotReadingRepository Readings { get; init; }
    public required IotRejectionRepository Rejections { get; init; }
    public required IotEventRuleRepository Rules { get; init; }
    public required IotRuleStateRepository States { get; init; }
    public required IotEventRepository Events { get; init; }
    public required IotEventService EventService { get; init; }
    public required IotIngestService Ingest { get; init; }
    public required IotConnectivityMonitor Monitor { get; init; }
    public required IotClientSettingsRepository Clients { get; init; }
    public required IotSettingsService Options { get; init; }
    public required IotPipelineRepository Pipeline { get; init; }
    public required IotRollupRepository Rollups { get; init; }

    public IotDataKeeper Keeper => new(Clients, Readings, Rollups, Events, Settings, Clock);

    public IotEscalationService Escalation => new(Clients, Events, EventService, Clock);

    public IotProcessingService Processing => new(Options, Settings, Pipeline, Rollups, Readings, Devices, Events, Clock);

    /// <summary>Changes the settings of the (only) client.</summary>
    public async Task SetAsync(Action<IotClientSettings> change)
    {
        var settings = await Options.GetAsync(null, default);
        change(settings);
        await Options.SaveAsync(settings, default);
    }

    public static async Task<IotEngineHarness> CreateAsync(MongoFixture mongo)
    {
        var database = mongo.NewDatabase();
        var clock = new ManualClock(T0);
        var settings = new IotEngineSettings();
        var connections = new IotConnectionRepository(database);
        var devices = new IotDeviceRepository(database);
        var readings = new IotReadingRepository(database);
        var rejections = new IotRejectionRepository(database);
        var rules = new IotEventRuleRepository(database);
        var states = new IotRuleStateRepository(database);
        var events = new IotEventRepository(database);
        var clients = new IotClientSettingsRepository(database);
        var options = new IotSettingsService(clients, settings);
        var pipeline = new IotPipelineRepository(database);
        var rollups = new IotRollupRepository(database);
        foreach (IMongoIndexConfigurator configurator in new IMongoIndexConfigurator[] { connections, devices, readings, rejections, rules, states, events, clients, pipeline, rollups })
        {
            await configurator.CreateIndexesAsync();
        }

        foreach (var name in new[] { MongoOutbox.CollectionName, MongoSequenceGenerator.CollectionName })
        {
            await database.CreateCollectionAsync(name);
        }

        var numbers = new IotNumbers(new NumberingService(database, new MongoSequenceGenerator(database)));
        var notifier = new IotNotifier(new MongoOutbox(database, "SharedPlatform", clock), settings);
        var eventService = new IotEventService(mongo.Client, events, rules, states, numbers, notifier, clock, options);
        return new IotEngineHarness
        {
            Database = database, Clock = clock, Settings = settings, Connections = connections, Devices = devices, Readings = readings, Rejections = rejections,
            Clients = clients, Options = options, Pipeline = pipeline, Rollups = rollups, Rules = rules, States = states, Events = events, EventService = eventService,
            Ingest = new IotIngestService(connections, devices, readings, rejections, rules, eventService, numbers, settings, null, clock, null, options, pipeline),
            Monitor = new IotConnectivityMonitor(devices, eventService, clock)
        };
    }

    /// <summary>A gateway connection; returns it with its key.</summary>
    public async Task<(IotConnection Connection, string Key)> ConnectionAsync(bool autoRegister = false, string code = "GW-01")
    {
        var key = IotKeys.NewKey();
        var connection = await Connections.CreateAsync(new IotConnection
        {
            Code = code, Name = "Plant gateway", Protocol = IotProtocols.Mqtt, KeyHash = IotKeys.Hash(key), KeyPrefix = IotKeys.Prefix(key), KeyIssuedAt = T0,
            AutoRegister = autoRegister, DefaultDeviceType = "Sensor", Status = IotConnectionStatus.Active
        });
        return (connection, key);
    }

    /// <summary>A pump temperature sensor: temperature in °C sent as tenths (× 0.1), valid -40…150; door open as boolean.</summary>
    public Task<IotDevice> SensorAsync(IotConnection connection, string deviceKey = "TS-100", int offlineAfterMinutes = 15) =>
        Devices.CreateAsync(new IotDevice
        {
            Number = $"IOD-{deviceKey}", DeviceKey = deviceKey, Name = $"Pump sensor {deviceKey}", DeviceType = "Temperature Sensor",
            ConnectionId = connection.Id, ConnectionCode = connection.Code, AssetId = "asset-1", AssetCode = "PMP-118", Status = IotDeviceStatus.Active,
            OfflineAfterMinutes = offlineAfterMinutes,
            Metrics =
            [
                new IotMetric { Key = "temperature", Name = "Temperature", Unit = "°C", Scale = 0.1, Decimals = 1, MinValid = -40, MaxValid = 150 },
                new IotMetric { Key = "door", Name = "Door open", DataType = IotDataTypes.Boolean }
            ]
        });

    public Task<IotEventRule> HighTemperatureRuleAsync(int consecutive = 1, bool autoResolve = true) =>
        Rules.CreateAsync(new IotEventRule
        {
            Code = "IOR-001", Name = "Pump overheating", Kind = IotRuleKinds.Threshold, MetricKey = "temperature", Operator = IotRuleOperators.GreaterThan,
            Value = 80, ConsecutiveReadings = consecutive, Severity = "Critical", AutoResolve = autoResolve, DeviceTypes = ["temperature sensor"],
            NotifyUsers = ["sue.super"], NotifyRoles = ["Maintenance Supervisor"], Status = IotEventRuleStatus.Active
        });

    public Task<IotEventRule> OfflineRuleAsync() =>
        Rules.CreateAsync(new IotEventRule
        {
            Code = "IOR-002", Name = "Device offline", Kind = IotRuleKinds.Offline, Severity = "High", AutoResolve = true, NotifyRoles = ["Control Room"],
            Status = IotEventRuleStatus.Active
        });

    public static IotIngestMessage Message(string deviceKey, object values, string? messageId = null, object? timestamp = null) =>
        new(deviceKey, messageId, timestamp is null ? null : JsonSerializer.SerializeToElement(timestamp), Values(values));

    public static Dictionary<string, JsonElement> Values(object values) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(JsonSerializer.Serialize(values))!;

    public Task<IotIngestResult> SendAsync(string key, params IotIngestMessage[] messages) =>
        Ingest.IngestAsync(key, new IotIngestRequest(null, null, null, null, [.. messages]), default);

    /// <summary>Sends one temperature (in tenths, as the device does) at the given minute after T0.</summary>
    public Task<IotIngestResult> TemperatureAsync(string key, int tenths, int minute, string deviceKey = "TS-100")
    {
        Clock.Now = T0.AddMinutes(minute);
        return SendAsync(key, Message(deviceKey, new { temperature = tenths }, $"m-{deviceKey}-{minute}"));
    }

    public async Task<List<IotEvent>> EventsAsync(string? deviceId = null) =>
        [.. await Events.SearchAsync(new IotEventQuery(null, DeviceId: deviceId, Limit: 100))];

    public async Task<List<OutboxMessage>> OutboxAsync(string type) =>
        await Database.GetCollection<OutboxMessage>(MongoOutbox.CollectionName).Find(m => m.Type == type).ToListAsync();

    public async Task<List<NotificationEvent>> InAppAsync() =>
        (await OutboxAsync(PlatformNotifications.MessageType)).Select(m => m.PayloadAs<NotificationEvent>()).ToList();

    public async Task<IotDevice> ReloadAsync(IotDevice device) => (await Devices.GetByIdAsync(device.Id))!;

    public static PlatformActor Person(string name, params string[] roles) => new(name, [name.ToLowerInvariant()], roles, false, false);
}
