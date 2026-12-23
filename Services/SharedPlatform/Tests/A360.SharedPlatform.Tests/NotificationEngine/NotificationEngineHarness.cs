using A360.Domain.Notifications;
using A360.Repository.Outbox;
using A360.Repository.Sequences;
using A360.SharedPlatform.Tests.Infrastructure;
using A360.SharedPlatform.Tests.WorkflowEngine;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Tests.NotificationEngine;

/// <summary>An email / SMS channel that records what it was given, and can be made to fail.</summary>
public sealed class FakeChannel(string channel, bool configured = true) : INotificationChannelSender
{
    public string Channel => channel;
    public bool Configured { get; set; } = configured;
    public string Provider => "Fake";
    public List<NotificationDelivery> Sent { get; } = [];
    public int FailuresLeft { get; set; }

    public Task SendAsync(NotificationDelivery delivery, CancellationToken cancellationToken)
    {
        if (FailuresLeft > 0)
        {
            FailuresLeft--;
            throw new InvalidOperationException("gateway down");
        }

        lock (Sent) Sent.Add(delivery);
        return Task.CompletedTask;
    }
}

/// <summary>The Notification Engine over a fresh database, with a clock the test moves and fake email / SMS channels.</summary>
public sealed class NotificationEngineHarness
{
    public static readonly DateTime T0 = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    public required IMongoDatabase Database { get; init; }
    public required ManualClock Clock { get; init; }
    public required FakeChannel Email { get; init; }
    public required FakeChannel Sms { get; init; }
    public required NotificationTemplateRepository Templates { get; init; }
    public required NotificationDeliveryRepository Deliveries { get; init; }
    public required NotificationRuleRepository Rules { get; init; }
    public required NotificationEventRepository Events { get; init; }
    public required EscalationPolicyRepository Policies { get; init; }
    public required NotificationAlertRepository Alerts { get; init; }
    public required NotificationSender Sender { get; init; }
    public required NotificationEventProcessor Processor { get; init; }
    public required NotificationAlertService AlertService { get; init; }
    public required NotificationChannelSetupRepository Setups { get; init; }
    public required NotificationScheduleRepository Schedules { get; init; }
    public required A360.SharedPlatform.Repository.CalendarEngine.WorkingCalendar.WorkCalendarRepository Calendars { get; init; }
    public required NotificationScheduleService ScheduleService { get; init; }

    public static async Task<NotificationEngineHarness> CreateAsync(MongoFixture mongo)
    {
        var database = mongo.NewDatabase();
        var clock = new ManualClock(T0);
        var settings = new NotificationEngineSettings { AppBaseUrl = "https://a360.example" };
        var templates = new NotificationTemplateRepository(database);
        var deliveries = new NotificationDeliveryRepository(database);
        var rules = new NotificationRuleRepository(database);
        var events = new NotificationEventRepository(database);
        var policies = new EscalationPolicyRepository(database);
        var alerts = new NotificationAlertRepository(database);
        await templates.CreateIndexesAsync();
        await deliveries.CreateIndexesAsync();
        await rules.CreateIndexesAsync();
        await events.CreateIndexesAsync();
        await policies.CreateIndexesAsync();
        await alerts.CreateIndexesAsync();
        foreach (var name in new[] { MongoOutbox.CollectionName, MongoSequenceGenerator.CollectionName })
        {
            await database.CreateCollectionAsync(name);
        }

        await database.GetCollection<BsonDocument>(NotificationDirectory.UsersCollection).InsertManyAsync(
        [
            User("dan.driver", "Dan Driver", "dan@corp.example", "+15550001", "Driver"),
            User("sue.super", "Sue Supervisor", "sue@corp.example", "+15550002", "Supervisor"),
            User("sam.super", "Sam Supervisor", "sam@corp.example", null, "Supervisor"),
            User("bea.boss", "Bea Boss", "bea@corp.example", "+15550004", "Manager"),
            User("old.timer", "Old Timer", "old@corp.example", "+15550005", "Supervisor", "Suspended")
        ]);

        var email = new FakeChannel(NotificationChannelNames.Email);
        var sms = new FakeChannel(NotificationChannelNames.Sms);
        var outbox = new MongoOutbox(database, "SharedPlatform", clock);
        var numbers = new NotificationNumbers(new NumberingService(database, new MongoSequenceGenerator(database)));
        var setups = new NotificationChannelSetupRepository(database);
        var schedules = new NotificationScheduleRepository(database);
        var throttles = new NotificationThrottleRepository(database);
        var calendars = new A360.SharedPlatform.Repository.CalendarEngine.WorkingCalendar.WorkCalendarRepository(database);
        var holidays = new A360.SharedPlatform.Repository.CalendarEngine.HolidayCalendar.HolidayListRepository(database);
        await setups.CreateIndexesAsync();
        await schedules.CreateIndexesAsync();
        await throttles.CreateIndexesAsync();
        var channelRules = new NotificationChannelRules(setups, calendars);
        var sender = new NotificationSender(mongo.Client, new NotificationDirectory(database), deliveries, outbox, [email, sms], settings, channelRules, clock);
        var alertService = new NotificationAlertService(mongo.Client, alerts, events, templates, sender, numbers, settings,
            new EscalationClock(calendars, new A360.SharedPlatform.Api.CalendarEngine.Shared.CalendarService(calendars, holidays)), clock);
        return new NotificationEngineHarness
        {
            Database = database, Clock = clock, Email = email, Sms = sms, Templates = templates, Deliveries = deliveries, Rules = rules, Events = events,
            Policies = policies, Alerts = alerts, Sender = sender, AlertService = alertService,
            Setups = setups, Schedules = schedules, Calendars = calendars,
            ScheduleService = new NotificationScheduleService(mongo.Client, schedules, templates, sender, channelRules, new PlatformUsers(database), clock),
            Processor = new NotificationEventProcessor(mongo.Client, rules, events, templates, policies, sender, alertService, settings, throttles, clock)
        };
    }

    private static BsonDocument User(string username, string name, string email, string? phone, string role, string status = "Active") => new()
    {
        { "user_id", username.ToUpperInvariant() }, { "username", username }, { "name", name }, { "email", email },
        { "phone", phone is null ? BsonNull.Value : phone }, { "primary_role", role }, { "secondary_roles", new BsonArray() }, { "status", status },
        { "is_deleted", false }
    };

    public async Task<NotificationRule> RuleAsync(string name, Action<NotificationRule> configure)
    {
        var rule = new NotificationRule { Name = name, Status = NotificationRuleStatus.Active, Channels = [NotificationChannelNames.InApp] };
        configure(rule);
        return await Rules.CreateAsync(rule);
    }

    public Task<PublishNotificationEventResult> PublishAsync(
        string eventId, string eventType = "movement-custody.check-out-overdue", string severity = "High", Dictionary<string, string>? data = null,
        List<string>? users = null, string sourceModule = "Movement & Custody") =>
        Processor.PublishAsync(new PublishNotificationEventCommand(
            eventId, eventType, sourceModule, severity, "Check-out overdue", "DRL-1 was due back yesterday", "MOV-0042", "A-1", "/movement-custody/movements/42",
            data ?? new Dictionary<string, string> { ["assetCode"] = "DRL-1", ["custodian"] = "dan.driver", ["daysOverdue"] = "3" }, users, null, T0, null, null), default);

    public async Task<List<OutboxMessage>> OutboxAsync(string type) =>
        await Database.GetCollection<OutboxMessage>(MongoOutbox.CollectionName).Find(m => m.Type == type).ToListAsync();

    public async Task<List<NotificationEvent>> InAppAsync() =>
        (await OutboxAsync(PlatformNotifications.MessageType)).Select(m => m.PayloadAs<NotificationEvent>()).ToList();

    /// <summary>The emails and SMS of the log.</summary>
    public async Task<List<NotificationDelivery>> AllDeliveriesAsync() => [.. (await LogAsync()).Where(d => d.Channel != NotificationChannelNames.InApp)];

    /// <summary>The whole log, in-app notifications included.</summary>
    public async Task<List<NotificationDelivery>> LogAsync() => [.. await Deliveries.SearchAsync(new NotificationDeliveryQuery(null, Limit: 1000))];

    /// <summary>What the Notifications module answered for the in-app messages waiting in the outbox.</summary>
    public Task AnswerInAppAsync(string status, string? error = null) => Database.GetCollection<OutboxMessage>(MongoOutbox.CollectionName).UpdateManyAsync(
        m => m.Type == PlatformNotifications.MessageType && m.Status == OutboxStatus.Pending,
        Builders<OutboxMessage>.Update.Set(m => m.Status, status).Set(m => m.LastError, error).Set(m => m.Attempts, 1).Set(m => m.ProcessedAt, Clock.GetUtcNow().UtcDateTime));

    /// <summary>Sends every queued delivery once, as the outbox worker would.</summary>
    public async Task DeliverQueuedAsync(int attempt = 1, int maxAttempts = 3)
    {
        foreach (var message in await OutboxAsync(NotificationDeliveryHandler.MessageType))
        {
            try
            {
                await NotificationDeliveryHandler.DeliverAsync(message.PayloadAs<NotificationDeliveryMessage>().DeliveryId, attempt, Deliveries, [Email, Sms], maxAttempts, default);
            }
            catch (InvalidOperationException)
            {
                // Retried by the outbox.
            }
        }
    }

    public static PlatformActor Person(string name, params string[] roles) => new(name, [name.ToLowerInvariant()], roles, false, false);

    public static readonly NullLoggerFactory Logs = NullLoggerFactory.Instance;
}
