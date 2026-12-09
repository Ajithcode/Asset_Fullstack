using System.Net;
using System.Text.Json;
using A360.Asset.Domain.Entities;
using A360.Asset.Repository.Repositories;
using A360.Domain.Notifications;
using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Audit;
using A360.MovementCustody.Repository.Repositories;
using A360.MovementCustody.Tests.Infrastructure;
using A360.MovementCustody.Tests.SharedServices;
using A360.Notifications.Api.Delivery;
using A360.Notifications.Domain.Entities;
using A360.Notifications.Repository.Repositories;
using A360.Repository.Outbox;
using A360.Repository.Sequences;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Tests.Notifications;

[Collection(MongoCollection.Name)]
public sealed class NotificationsTests(MongoFixture mongo)
{
    private static readonly DateTime T0 = new(2026, 11, 2, 9, 0, 0, DateTimeKind.Utc);

    private static NotificationEvent Event(string id = "evt-1", string severity = "High", IReadOnlyList<string>? users = null,
        IReadOnlyList<string>? roles = null, string type = NotificationEventTypes.ExceptionRaised) =>
        new(id, type, "Movement & Custody", "Unauthorized Exit: DRL-1", "Gate 3", severity, "AR000001", "EXC-000001",
            "/movement-custody/exceptions/1", users, roles, null, T0);

    private async Task<(IMongoDatabase Database, NotificationRouter Router, NotificationRepository Inbox, NotificationRuleRepository Rules)> RouterAsync(
        NotificationSettings? settings = null)
    {
        var database = mongo.NewDatabase();
        var inbox = new NotificationRepository(database);
        await inbox.CreateIndexesAsync();
        var rules = new NotificationRuleRepository(database);
        return (database, new NotificationRouter(inbox, rules, new MongoOutbox(database, "Notifications"), database, settings ?? new NotificationSettings()), inbox, rules);
    }

    private static Task<List<OutboxMessage>> OutboxAsync(IMongoDatabase database, string type) =>
        database.GetCollection<OutboxMessage>(MongoOutbox.CollectionName).Find(m => m.Type == type).ToListAsync();

    [Fact]
    public async Task An_event_naming_no_one_and_matching_no_rule_goes_to_the_default_roles_once()
    {
        var (_, router, inbox, _) = await RouterAsync();
        Assert.Equal(new DispatchResult(1, 0), await router.DispatchAsync(Event(), default));
        Assert.Equal(new DispatchResult(0, 0), await router.DispatchAsync(Event(), default));  // same event again

        var admin = new NotificationReader(["u-9"], ["administrator"], null);  // role names match case-insensitively
        var item = Assert.Single(await inbox.GetForAsync(admin, false, 50));
        Assert.Equal(NotificationRecipientTypes.Role, item.RecipientType);
        Assert.Equal("High", item.Severity);
        Assert.Empty(await inbox.GetForAsync(new NotificationReader(["u-1"], ["Storekeeper"], null), false, 50));
    }

    [Fact]
    public async Task Rules_add_roles_and_emails_by_type_and_severity_and_named_users_are_emailed()
    {
        var (database, router, inbox, rules) = await RouterAsync();
        await rules.CreateAsync(new NotificationRule
        {
            Name = "Security on serious exceptions", EventTypes = [NotificationEventTypes.ExceptionRaised], MinSeverity = "High",
            RecipientRoles = ["Security"], Channels = [NotificationChannels.InApp, NotificationChannels.Email]
        });
        await rules.CreateAsync(new NotificationRule { Name = "Off", RecipientRoles = ["Everyone"], Enabled = false });
        var users = database.GetCollection<BsonDocument>("user_management_users");
        await users.InsertManyAsync(
        [
            new BsonDocument { { "user_id", "USR-1" }, { "username", "guard.one" }, { "email", "guard1@example.test" }, { "primary_role", "Security" }, { "status", "Active" } },
            new BsonDocument { { "user_id", "USR-2" }, { "username", "guard.two" }, { "email", "guard2@example.test" }, { "primary_role", "Clerk" },
                { "secondary_roles", new BsonArray { "security" } }, { "status", "Active" } },
            new BsonDocument { { "user_id", "USR-3" }, { "username", "gone" }, { "email", "gone@example.test" }, { "primary_role", "Security" }, { "status", "Suspended" } },
            new BsonDocument { { "user_id", "USR-4" }, { "username", "store.lead" }, { "email", "lead@example.test" }, { "primary_role", "Stores" }, { "status", "Active" } }
        ]);

        var result = await router.DispatchAsync(Event(users: ["store.lead"]), default);
        Assert.Equal(new DispatchResult(2, 3), result);  // inbox: store.lead + Security; email: lead, guard1, guard2
        var emails = (await OutboxAsync(database, NotificationRouter.EmailMessageType)).Select(m => m.PayloadAs<NotificationEmail>().To).Order().ToList();
        Assert.Equal(["guard1@example.test", "guard2@example.test", "lead@example.test"], emails);
        Assert.Contains("Open in Asset360", (await OutboxAsync(database, NotificationRouter.EmailMessageType))[0].PayloadAs<NotificationEmail>().HtmlBody);

        // Below the rule's severity: only the named user.
        Assert.Equal(new DispatchResult(1, 1), await router.DispatchAsync(Event("evt-2", "Medium", users: ["store.lead"]), default));
        Assert.Single(await inbox.GetForAsync(new NotificationReader(["USR-1", "guard.one"], ["Security"], null), false, 50));
    }

    [Fact]
    public async Task Each_holder_of_a_role_reads_a_role_notification_separately()
    {
        var (_, router, inbox, _) = await RouterAsync();
        await router.DispatchAsync(Event(roles: ["Stores"]), default);
        await router.DispatchAsync(Event("evt-2", users: ["ann"]), default);
        var ann = new NotificationReader(["U-ANN", "ann"], ["Stores"], null);
        var bob = new NotificationReader(["U-BOB", "bob"], ["Stores"], null);

        Assert.Equal(2, await inbox.CountUnreadAsync(ann));
        Assert.Equal(1, await inbox.CountUnreadAsync(bob));
        Assert.Equal(2, await inbox.MarkReadAsync(ann, null));
        Assert.Equal(0, await inbox.CountUnreadAsync(ann));
        Assert.Equal(1, await inbox.CountUnreadAsync(bob));  // still unread for Bob

        var only = Assert.Single(await inbox.GetForAsync(bob, true, 50));
        Assert.Equal(1, await inbox.MarkReadAsync(bob, only.Id));
        Assert.Empty(await inbox.GetForAsync(bob, true, 50));
    }

    [Fact]
    public async Task A_raised_exception_is_published_once_and_posted_to_notifications()
    {
        var database = mongo.NewDatabase();
        await Seed.AssetAsync(database, "AR000971", tag: "DRL-971");
        var exceptions = new MovementCustodyExceptionRepository(database);
        await exceptions.CreateIndexesAsync();
        var publisher = new NotificationPublisher(new MongoOutbox(database, "MovementCustody"), new MovementCustodyNotificationSettings { ExceptionRoles = ["Security"] });
        var monitor = new AuditMonitor(database, new MongoAuditResultFeed(database), new MongoAssetCatalog(database), new AssetCurrentLocationRepository(database),
            exceptions, new NumberingService(database, new MongoSequenceGenerator(database)), new RecordingEventLogger(), new AuditIntegrationSettings(),
            new ManualClock(new DateTimeOffset(T0.AddDays(1))), publisher);
        var results = new AssetAuditResultRepository(database);
        await results.RecordAsync(new AssetAuditResult
        {
            AuditId = "a1", AuditReference = "AUD-1", AssetRegistrationId = "AR000971", Result = AssetAuditResultTypes.Missing, VerifiedAt = T0, RecordedAt = DateTime.UtcNow
        });
        await results.RecordAsync(new AssetAuditResult
        {
            AuditId = "a2", AuditReference = "AUD-2", AssetRegistrationId = "AR000971", Result = AssetAuditResultTypes.Missing, VerifiedAt = T0, RecordedAt = DateTime.UtcNow
        });
        await monitor.SyncAsync(default);

        var message = Assert.Single(await OutboxAsync(database, NotificationPublisher.MessageType));  // second Missing: same exception, no new notice
        var published = message.PayloadAs<NotificationEvent>();
        Assert.Equal(NotificationEventTypes.ExceptionRaised, published.EventType);
        Assert.Equal("High", published.Severity);
        Assert.Equal(["Security"], published.RecipientRoles);
        Assert.Equal("AR000971", published.AssetId);

        var handler = new CapturingHandler(HttpStatusCode.OK);
        var dispatcher = new OutboxDispatcher(database, [new NotificationsOutboxHandler(new Clients(handler))], new OutboxSettings(), NullLogger<OutboxDispatcher>.Instance);
        Assert.Equal(1, (await dispatcher.RunOnceAsync(default)).Delivered);
        var (path, body, key) = Assert.Single(handler.Requests);
        Assert.Equal("/api/notifications/events", path);
        Assert.Equal(published.EventId, key);
        Assert.Equal(published.EventId, JsonDocument.Parse(body).RootElement.GetProperty("eventId").GetString());
    }

    [Fact]
    public async Task An_overdue_check_out_notifies_its_people_once_per_due_date()
    {
        var database = mongo.NewDatabase();
        var checkOuts = database.GetCollection<AssetCheckOut>(AssetCheckOutRepository.CollectionName);
        var late = new AssetCheckOut
        {
            TransactionNumber = "CO-0001", AssetId = "a1", AssetTag = "DRL-1", CheckedOutBy = "clerk",
            CheckedOutTo = new Custodian { CustodianType = "Employee", CustodianId = "EMP-7", CustodianName = "Ravi" },
            CheckedOutAt = T0.AddDays(-10), ExpectedReturnAt = T0.AddDays(-8), Status = CheckOutStatus.CheckedOut
        };
        await checkOuts.InsertManyAsync(
        [
            late,
            new AssetCheckOut { TransactionNumber = "CO-0002", AssetId = "a2", CheckedOutTo = new Custodian { CustodianName = "X" },
                ExpectedReturnAt = T0.AddDays(2), Status = CheckOutStatus.CheckedOut },
            new AssetCheckOut { TransactionNumber = "CO-0003", AssetId = "a3", CheckedOutTo = new Custodian { CustodianName = "Y" },
                ExpectedReturnAt = T0.AddDays(-2), Status = CheckOutStatus.CheckedIn }
        ]);
        var notifier = new OverdueCheckOutNotifier(database,
            new NotificationPublisher(new MongoOutbox(database, "MovementCustody"), new MovementCustodyNotificationSettings()), new ManualClock(new DateTimeOffset(T0)));

        Assert.Equal(1, await notifier.ScanAsync(default));
        await notifier.ScanAsync(default);
        var sent = Assert.Single(await OutboxAsync(database, NotificationPublisher.MessageType)).PayloadAs<NotificationEvent>();
        Assert.Equal(NotificationEventTypes.CheckOutOverdue, sent.EventType);
        Assert.Equal(["clerk", "EMP-7"], sent.RecipientUsers);
        Assert.Equal("High", sent.Severity);  // a week or more late
        Assert.Contains("8 day(s) late", sent.Message);

        // Extended, and missed again: a new notice.
        await checkOuts.UpdateOneAsync(c => c.Id == late.Id, Builders<AssetCheckOut>.Update.Set(c => c.ExpectedReturnAt, T0.AddDays(-1)));
        await notifier.ScanAsync(default);
        Assert.Equal(2, (await OutboxAsync(database, NotificationPublisher.MessageType)).Count);
    }

    private sealed class CapturingHandler(HttpStatusCode status) : HttpMessageHandler
    {
        public List<(string Path, string Body, string? Key)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.RequestUri!.AbsolutePath, await request.Content!.ReadAsStringAsync(cancellationToken),
                request.Headers.TryGetValues("Idempotency-Key", out var keys) ? keys.Single() : null));
            return new HttpResponseMessage(status);
        }
    }

    private sealed class Clients(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, false) { BaseAddress = new Uri("http://notifications/") };
    }
}
