using A360.MovementCustody.Tests.Infrastructure;
using A360.Repository.Outbox;
using A360.Repository.Transactions;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Driver;

namespace A360.MovementCustody.Tests.SharedServices;

[Collection(MongoCollection.Name)]
public sealed class OutboxTests(MongoFixture mongo)
{
    private sealed record Payload(string Text);

    private sealed class FlakyHandler(int failures) : IOutboxHandler
    {
        public int Calls { get; private set; }
        public List<string> Delivered { get; } = [];
        public string Type => "test.message";

        public Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
        {
            Calls++;
            if (Calls <= failures)
            {
                throw new HttpRequestException("receiver down");
            }

            Delivered.Add(message.PayloadAs<Payload>().Text);
            return Task.CompletedTask;
        }
    }

    private static IMongoCollection<OutboxMessage> Messages(IMongoDatabase database) =>
        database.GetCollection<OutboxMessage>(MongoOutbox.CollectionName);

    [Fact]
    public async Task A_message_enqueued_in_a_rolled_back_transaction_is_never_sent()
    {
        var database = mongo.NewDatabase();
        await database.CreateCollectionAsync(MongoOutbox.CollectionName);
        var outbox = new MongoOutbox(database, "test");

        using (var session = await mongo.Client.StartSessionAsync())
        {
            session.StartTransaction();
            using (MongoAmbientSession.Enter(session))
            {
                await outbox.EnqueueAsync("test.message", "k-rolled-back", new Payload("lost"));
            }

            await session.AbortTransactionAsync();
        }

        using (var session = await mongo.Client.StartSessionAsync())
        {
            session.StartTransaction();
            using (MongoAmbientSession.Enter(session))
            {
                await outbox.EnqueueAsync("test.message", "k-committed", new Payload("kept"));
            }

            await session.CommitTransactionAsync();
        }

        var ids = await Messages(database).Find(FilterDefinition<OutboxMessage>.Empty).Project(m => m.Id).ToListAsync();
        Assert.Equal(["k-committed"], ids);
    }

    [Fact]
    public async Task The_same_key_is_queued_once_and_delivered_once()
    {
        var database = mongo.NewDatabase();
        var outbox = new MongoOutbox(database, "test");
        await outbox.EnqueueAsync("test.message", "same", new Payload("first"));
        await outbox.EnqueueAsync("test.message", "same", new Payload("second"));

        var handler = new FlakyHandler(0);
        var dispatcher = new OutboxDispatcher(database, [handler], new OutboxSettings(), NullLogger<OutboxDispatcher>.Instance);
        await dispatcher.RunOnceAsync(CancellationToken.None);
        await dispatcher.RunOnceAsync(CancellationToken.None);

        Assert.Equal(["first"], handler.Delivered);
        Assert.Equal(OutboxStatus.Done, (await Messages(database).Find(m => m.Id == "same").SingleAsync()).Status);
    }

    [Fact]
    public async Task A_failed_send_is_retried_after_a_backoff_until_it_succeeds()
    {
        var database = mongo.NewDatabase();
        await new MongoOutbox(database, "test").EnqueueAsync("test.message", "k1", new Payload("hello"));
        var clock = new ManualClock(DateTimeOffset.UtcNow);
        var handler = new FlakyHandler(2);
        var dispatcher = new OutboxDispatcher(database, [handler], new OutboxSettings { BackoffSeconds = 10 },
            NullLogger<OutboxDispatcher>.Instance, clock);

        Assert.Equal(new OutboxRunResult(0, 1, 0), await dispatcher.RunOnceAsync(CancellationToken.None));
        Assert.Equal(new OutboxRunResult(0, 0, 0), await dispatcher.RunOnceAsync(CancellationToken.None)); // not due yet

        clock.Advance(TimeSpan.FromSeconds(11));
        Assert.Equal(new OutboxRunResult(0, 1, 0), await dispatcher.RunOnceAsync(CancellationToken.None));

        clock.Advance(TimeSpan.FromSeconds(15)); // second backoff is 20 s
        Assert.Equal(new OutboxRunResult(0, 0, 0), await dispatcher.RunOnceAsync(CancellationToken.None));

        clock.Advance(TimeSpan.FromSeconds(6));
        Assert.Equal(new OutboxRunResult(1, 0, 0), await dispatcher.RunOnceAsync(CancellationToken.None));
        Assert.Equal(["hello"], handler.Delivered);

        var stored = await Messages(database).Find(m => m.Id == "k1").SingleAsync();
        Assert.Equal(3, stored.Attempts);
        Assert.Null(stored.LastError);
    }

    [Fact]
    public async Task A_message_that_keeps_failing_is_marked_failed_and_left_alone()
    {
        var database = mongo.NewDatabase();
        await new MongoOutbox(database, "test").EnqueueAsync("test.message", "k1", new Payload("x"));
        var clock = new ManualClock(DateTimeOffset.UtcNow);
        var handler = new FlakyHandler(int.MaxValue);
        var dispatcher = new OutboxDispatcher(database, [handler], new OutboxSettings { MaxAttempts = 3, BackoffSeconds = 1 },
            NullLogger<OutboxDispatcher>.Instance, clock);

        for (var i = 0; i < 5; i++)
        {
            await dispatcher.RunOnceAsync(CancellationToken.None);
            clock.Advance(TimeSpan.FromMinutes(1));
        }

        var stored = await Messages(database).Find(m => m.Id == "k1").SingleAsync();
        Assert.Equal(OutboxStatus.Failed, stored.Status);
        Assert.Equal(3, handler.Calls);
        Assert.Equal("receiver down", stored.LastError);
    }

    [Fact]
    public async Task A_dispatcher_only_takes_the_types_it_handles()
    {
        var database = mongo.NewDatabase();
        await new MongoOutbox(database, "other").EnqueueAsync("someone.else", "k1", new Payload("not mine"));

        var dispatcher = new OutboxDispatcher(database, [new FlakyHandler(0)], new OutboxSettings(), NullLogger<OutboxDispatcher>.Instance);
        await dispatcher.RunOnceAsync(CancellationToken.None);

        var stored = await Messages(database).Find(m => m.Id == "k1").SingleAsync();
        Assert.Equal(OutboxStatus.Pending, stored.Status);
        Assert.Equal(0, stored.Attempts);
    }
}
