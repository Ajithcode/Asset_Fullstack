using A360.Repository.Repositories;
using A360.Repository.Transactions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace A360.Repository.Outbox;

public static class OutboxStatus
{
    public const string Pending = "Pending";
    public const string Done = "Done";

    /// <summary>Gave up after <see cref="OutboxSettings.MaxAttempts"/>; kept for someone to look at and retry.</summary>
    public const string Failed = "Failed";
}

/// <summary>
/// Something to send to another module, saved in integration_outbox in the same transaction as the change that caused
/// it, then delivered by <see cref="OutboxDispatcher"/> with retries. The id is the idempotency key: enqueuing the same
/// key twice keeps one message, and receivers get the key so a retried send is not applied twice.
/// </summary>
[BsonIgnoreExtraElements]
public sealed class OutboxMessage
{
    [BsonId]
    public string Id { get; set; } = string.Empty;

    [BsonElement("type")]
    public string Type { get; set; } = string.Empty;

    [BsonElement("source")]
    public string Source { get; set; } = string.Empty;

    [BsonElement("payload")]
    public BsonDocument Payload { get; set; } = [];

    [BsonElement("status")]
    public string Status { get; set; } = OutboxStatus.Pending;

    [BsonElement("attempts")]
    public int Attempts { get; set; }

    [BsonElement("next_attempt_at")]
    public DateTime NextAttemptAt { get; set; }

    [BsonElement("locked_until")]
    public DateTime LockedUntil { get; set; }

    [BsonElement("last_error")]
    public string? LastError { get; set; }

    [BsonElement("created_at")]
    public DateTime CreatedAt { get; set; }

    [BsonElement("processed_at")]
    public DateTime? ProcessedAt { get; set; }

    public T PayloadAs<T>() => BsonSerializer.Deserialize<T>(Payload);
}

public interface IOutbox
{
    /// <summary>
    /// Saves a message for later delivery. Joins the running transaction (MongoAmbientSession), so the message exists
    /// only if the change it belongs to is committed. A key already in the outbox is left as it is.
    /// </summary>
    Task EnqueueAsync(string type, string key, object payload, CancellationToken cancellationToken = default);
}

public sealed class MongoOutbox(IMongoDatabase database, string source, TimeProvider? clock = null) : IOutbox
{
    public const string CollectionName = "integration_outbox";

    private readonly IMongoCollection<OutboxMessage> _messages = database.GetCollection<OutboxMessage>(CollectionName);

    public async Task EnqueueAsync(string type, string key, object payload, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var document = payload as BsonDocument ?? payload.ToBsonDocument(payload.GetType());

        // An upsert, not an insert: a duplicate key inside a transaction would abort the whole transaction.
        var filter = Builders<OutboxMessage>.Filter.Eq(message => message.Id, key);
        var update = Builders<OutboxMessage>.Update
            .SetOnInsert(message => message.Type, type)
            .SetOnInsert(message => message.Source, source)
            .SetOnInsert(message => message.Payload, document)
            .SetOnInsert(message => message.Status, OutboxStatus.Pending)
            .SetOnInsert(message => message.Attempts, 0)
            .SetOnInsert(message => message.NextAttemptAt, now)
            .SetOnInsert(message => message.LockedUntil, DateTime.MinValue)
            .SetOnInsert(message => message.CreatedAt, now);
        var options = new UpdateOptions { IsUpsert = true };

        if (MongoAmbientSession.Current is { } session)
        {
            await _messages.UpdateOneAsync(session, filter, update, options, cancellationToken);
        }
        else
        {
            await _messages.UpdateOneAsync(filter, update, options, cancellationToken);
        }
    }
}

/// <summary>Delivers outbox messages of one type. Throw to have the message retried later.</summary>
public interface IOutboxHandler
{
    string Type { get; }

    Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken);
}

public sealed class OutboxSettings
{
    public const string SectionName = "Outbox";

    public bool WorkerEnabled { get; set; } = true;
    public int WorkerIntervalSeconds { get; set; } = 5;
    public int BatchSize { get; set; } = 50;
    public int MaxAttempts { get; set; } = 10;

    /// <summary>First retry after this many seconds, doubling each time, at most <see cref="MaxBackoffSeconds"/>.</summary>
    public int BackoffSeconds { get; set; } = 10;
    public int MaxBackoffSeconds { get; set; } = 3600;

    /// <summary>How long a claimed message is held by one dispatcher before another may take it.</summary>
    public int LeaseSeconds { get; set; } = 120;
}

public sealed record OutboxRunResult(int Delivered, int Retrying, int Failed);

/// <summary>
/// Takes due messages of the types it has handlers for, one at a time (claimed with a lease, so several instances
/// can run side by side), and delivers them. A failure is retried with exponential backoff, then marked Failed.
/// </summary>
public sealed class OutboxDispatcher(
    IMongoDatabase database,
    IEnumerable<IOutboxHandler> handlers,
    OutboxSettings settings,
    ILogger<OutboxDispatcher> logger,
    TimeProvider? clock = null)
{
    private readonly IMongoCollection<OutboxMessage> _messages = database.GetCollection<OutboxMessage>(MongoOutbox.CollectionName);
    private readonly Dictionary<string, IOutboxHandler> _handlers = handlers.ToDictionary(handler => handler.Type, StringComparer.Ordinal);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public static async Task CreateIndexesAsync(IMongoDatabase database, CancellationToken cancellationToken = default)
    {
        var keys = Builders<OutboxMessage>.IndexKeys;
        await database.GetCollection<OutboxMessage>(MongoOutbox.CollectionName).Indexes.CreateManyAsync(
        [
            new CreateIndexModel<OutboxMessage>(
                keys.Ascending(message => message.Status).Ascending(message => message.Type).Ascending(message => message.NextAttemptAt),
                new CreateIndexOptions { Name = "ix_outbox_due" })
        ], cancellationToken);
    }

    public async Task<OutboxRunResult> RunOnceAsync(CancellationToken cancellationToken)
    {
        int delivered = 0, retrying = 0, failed = 0;
        if (_handlers.Count == 0)
        {
            return new OutboxRunResult(0, 0, 0);
        }

        for (var i = 0; i < Math.Max(1, settings.BatchSize); i++)
        {
            var message = await ClaimAsync(cancellationToken);
            if (message is null)
            {
                break;
            }

            try
            {
                await _handlers[message.Type].HandleAsync(message, cancellationToken);
                await SetAsync(message.Id, Builders<OutboxMessage>.Update
                    .Set(m => m.Status, OutboxStatus.Done)
                    .Set(m => m.ProcessedAt, Now())
                    .Set(m => m.LastError, null), cancellationToken);
                delivered++;
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                var error = exception.Message.Length > 1000 ? exception.Message[..1000] : exception.Message;
                if (message.Attempts >= Math.Max(1, settings.MaxAttempts))
                {
                    logger.LogError(exception, "Outbox message {Id} ({Type}) failed {Attempts} times; giving up.", message.Id, message.Type, message.Attempts);
                    await SetAsync(message.Id, Builders<OutboxMessage>.Update
                        .Set(m => m.Status, OutboxStatus.Failed)
                        .Set(m => m.LastError, error), cancellationToken);
                    failed++;
                }
                else
                {
                    var delay = Math.Min(settings.MaxBackoffSeconds, settings.BackoffSeconds * Math.Pow(2, message.Attempts - 1));
                    logger.LogWarning(exception, "Outbox message {Id} ({Type}) failed; retry in {Delay} s.", message.Id, message.Type, delay);
                    await SetAsync(message.Id, Builders<OutboxMessage>.Update
                        .Set(m => m.NextAttemptAt, Now().AddSeconds(delay))
                        .Set(m => m.LockedUntil, DateTime.MinValue)
                        .Set(m => m.LastError, error), cancellationToken);
                    retrying++;
                }
            }
        }

        return new OutboxRunResult(delivered, retrying, failed);
    }

    private DateTime Now() => _clock.GetUtcNow().UtcDateTime;

    private Task<OutboxMessage?> ClaimAsync(CancellationToken cancellationToken)
    {
        var now = Now();
        var filter = Builders<OutboxMessage>.Filter;
        return _messages.FindOneAndUpdateAsync<OutboxMessage?>(
            filter.Eq(m => m.Status, OutboxStatus.Pending)
            & filter.In(m => m.Type, _handlers.Keys)
            & filter.Lte(m => m.NextAttemptAt, now)
            & filter.Lte(m => m.LockedUntil, now),
            Builders<OutboxMessage>.Update
                .Set(m => m.LockedUntil, now.AddSeconds(Math.Max(1, settings.LeaseSeconds)))
                .Inc(m => m.Attempts, 1),
            new FindOneAndUpdateOptions<OutboxMessage, OutboxMessage?>
            {
                Sort = Builders<OutboxMessage>.Sort.Ascending(m => m.NextAttemptAt),
                ReturnDocument = ReturnDocument.After
            },
            cancellationToken);
    }

    private Task SetAsync(string id, UpdateDefinition<OutboxMessage> update, CancellationToken cancellationToken) =>
        _messages.UpdateOneAsync(Builders<OutboxMessage>.Filter.Eq(m => m.Id, id), update, cancellationToken: cancellationToken);
}

public sealed class OutboxWorker(OutboxDispatcher dispatcher, OutboxSettings settings, ILogger<OutboxWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.WorkerEnabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await dispatcher.RunOnceAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Outbox run failed.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, settings.WorkerIntervalSeconds)), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}

/// <summary>Creates the outbox index at startup (registered with the service's other index configurators).</summary>
public sealed class OutboxIndexConfigurator(IMongoDatabase database) : IMongoIndexConfigurator
{
    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        OutboxDispatcher.CreateIndexesAsync(database, cancellationToken);
}
