using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.IntegrationEngine.DataSync;

public sealed record SyncRecordQuery(string JobId, string? Search = null, bool IncludeDeleted = false, string? OutboundStatus = null, int Skip = 0, int Limit = 100);

public sealed record SyncRecordCounts(long Total, long Deleted, long Pending, long Sent, long Failed);

/// <summary>One job's outbound queue: waiting, failed and held records, and what went out since a moment.</summary>
public sealed record SyncQueueFigures(string JobId, long Pending, long Failed, long Conflicts, long SentSince, long SentInAll, DateTime? OldestPendingAt);

public sealed class SyncRecordRepository(IMongoDatabase database) : IMongoIndexConfigurator
{
    public const string CollectionName = "platform_integration_sync_records";

    private IMongoCollection<SyncRecord> Collection { get; } = database.GetCollection<SyncRecord>(CollectionName);

    private static FilterDefinitionBuilder<SyncRecord> F => Builders<SyncRecord>.Filter;

    public async Task<Dictionary<string, SyncRecord>> GetManyAsync(string jobId, IReadOnlyCollection<string> keys, CancellationToken cancellationToken = default)
    {
        if (keys.Count == 0) return [];
        var found = await Collection.Find(F.Eq(x => x.JobId, jobId) & F.In(x => x.Key, keys)).ToListAsync(cancellationToken);
        return found.ToDictionary(r => r.Key, StringComparer.Ordinal);
    }

    public async Task<SyncRecord?> GetAsync(string jobId, string idOrKey, CancellationToken cancellationToken = default) =>
        await Collection.Find(F.Eq(x => x.JobId, jobId) & (MongoObjectId.IsValid(idOrKey) ? F.Eq(x => x.Id, idOrKey) | F.Eq(x => x.Key, idOrKey) : F.Eq(x => x.Key, idOrKey)))
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>Writes new and changed records, and touches unchanged ones (last synced, run), in one bulk call.</summary>
    public async Task SaveAsync(IReadOnlyCollection<SyncRecord> inserts, IReadOnlyCollection<SyncRecord> replaces, IReadOnlyCollection<string> touchedIds,
        DateTime at, string? runNumber, CancellationToken cancellationToken = default)
    {
        var writes = new List<WriteModel<SyncRecord>>();
        foreach (var record in inserts)
        {
            record.Id ??= MongoObjectId.Create();
            writes.Add(new InsertOneModel<SyncRecord>(record));
        }

        writes.AddRange(replaces.Select(r => new ReplaceOneModel<SyncRecord>(F.Eq(x => x.Id, r.Id), r)));
        if (touchedIds.Count > 0)
        {
            writes.Add(new UpdateManyModel<SyncRecord>(F.In(x => x.Id, touchedIds),
                Builders<SyncRecord>.Update.Set(x => x.LastSyncedAt, at).Set(x => x.LastRunNumber, runNumber)));
        }

        if (writes.Count > 0) await Collection.BulkWriteAsync(writes, new BulkWriteOptions { IsOrdered = false }, cancellationToken);
    }

    public Task ReplaceAsync(SyncRecord record, CancellationToken cancellationToken = default) =>
        Collection.ReplaceOneAsync(F.Eq(x => x.Id, record.Id), record, cancellationToken: cancellationToken);

    /// <summary>Full pull: records the run didn't see are marked deleted; returns how many.</summary>
    public async Task<long> MarkMissingDeletedAsync(string jobId, string runNumber, DateTime at, CancellationToken cancellationToken = default) =>
        (await Collection.UpdateManyAsync(F.Eq(x => x.JobId, jobId) & F.Eq(x => x.Deleted, false) & F.Ne(x => x.LastRunNumber, runNumber),
            Builders<SyncRecord>.Update.Set(x => x.Deleted, true).Set(x => x.DeletedAt, at), cancellationToken: cancellationToken)).ModifiedCount;

    /// <summary>Outbound records waiting to be sent, oldest change first.</summary>
    public async Task<IReadOnlyList<SyncRecord>> PendingOutboundAsync(string jobId, int limit, CancellationToken cancellationToken = default) =>
        await Collection.Find(F.Eq(x => x.JobId, jobId) & F.Eq(x => x.OutboundStatus, SyncOutboundStatus.Pending)).SortBy(x => x.LastChangedAt).Limit(limit)
            .ToListAsync(cancellationToken);

    /// <summary>Failed outbound records go back in the queue.</summary>
    public async Task<long> RequeueFailedAsync(string jobId, CancellationToken cancellationToken = default) =>
        (await Collection.UpdateManyAsync(F.Eq(x => x.JobId, jobId) & F.Eq(x => x.OutboundStatus, SyncOutboundStatus.Failed),
            Builders<SyncRecord>.Update.Set(x => x.OutboundStatus, SyncOutboundStatus.Pending), cancellationToken: cancellationToken)).ModifiedCount;

    public async Task<IReadOnlyList<SyncRecord>> SearchAsync(SyncRecordQuery q, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.JobId, q.JobId);
        if (!q.IncludeDeleted) query &= F.Eq(x => x.Deleted, false);
        if (!string.IsNullOrWhiteSpace(q.OutboundStatus)) query &= F.Regex(x => x.OutboundStatus, MongoText.Exactly(q.OutboundStatus));
        if (!string.IsNullOrWhiteSpace(q.Search)) query &= F.Regex(x => x.Key, MongoText.Containing(q.Search));
        return await Collection.Find(query).SortBy(x => x.Key).Skip(Math.Max(0, q.Skip)).Limit(Math.Clamp(q.Limit, 1, 1000)).ToListAsync(cancellationToken);
    }

    public async Task<SyncRecordCounts> CountAsync(string jobId, CancellationToken cancellationToken = default)
    {
        var job = F.Eq(x => x.JobId, jobId);
        async Task<long> Count(FilterDefinition<SyncRecord> filter) => await Collection.CountDocumentsAsync(job & filter, cancellationToken: cancellationToken);
        return new SyncRecordCounts(await Count(F.Empty), await Count(F.Eq(x => x.Deleted, true)), await Count(F.Eq(x => x.OutboundStatus, SyncOutboundStatus.Pending)),
            await Count(F.Eq(x => x.OutboundStatus, SyncOutboundStatus.Sent)), await Count(F.Eq(x => x.OutboundStatus, SyncOutboundStatus.Failed)));
    }

    /// <summary>The outbound queues of these jobs.</summary>
    public async Task<IReadOnlyList<SyncQueueFigures>> QueuesAsync(IReadOnlyCollection<string> jobIds, DateTime since, CancellationToken cancellationToken = default)
    {
        if (jobIds.Count == 0) return [];
        static BsonDocument Is(string status) => new("$eq", new BsonArray { "$outbound_status", status });
        static BsonDocument Count(BsonValue condition) => new("$sum", new BsonDocument("$cond", new BsonArray { condition, 1, 0 }));
        var rows = await Collection.Aggregate().Match(F.In(x => x.JobId, jobIds) & F.Ne(x => x.OutboundStatus, null)).Group(new BsonDocument
        {
            { "_id", "$job_id" }, { "pending", Count(Is(SyncOutboundStatus.Pending)) }, { "failed", Count(Is(SyncOutboundStatus.Failed)) },
            { "conflicts", Count(Is(SyncOutboundStatus.Conflict)) }, { "sent", Count(Is(SyncOutboundStatus.Sent)) },
            { "recent", Count(new BsonDocument("$gte", new BsonArray { "$sent_at", since })) },
            { "oldest", new BsonDocument("$min", new BsonDocument("$cond", new BsonArray { Is(SyncOutboundStatus.Pending), "$last_changed_at", BsonNull.Value })) }
        }).ToListAsync(cancellationToken);
        return rows.Select(r => new SyncQueueFigures(r["_id"].AsString, r["pending"].ToInt64(), r["failed"].ToInt64(), r["conflicts"].ToInt64(), r["recent"].ToInt64(),
            r["sent"].ToInt64(), r["oldest"].IsValidDateTime ? r["oldest"].ToUniversalTime() : null)).ToList();
    }

    /// <summary>Records changed on both sides, waiting for a person (oldest first).</summary>
    public async Task<(IReadOnlyList<SyncRecord> Items, long Total)> ConflictsAsync(IReadOnlyCollection<string> jobIds, int limit, CancellationToken cancellationToken = default)
    {
        var query = F.In(x => x.JobId, jobIds) & F.Eq(x => x.OutboundStatus, SyncOutboundStatus.Conflict);
        var total = await Collection.CountDocumentsAsync(query, cancellationToken: cancellationToken);
        return (limit <= 0 ? [] : await Collection.Find(query).SortBy(x => x.ConflictAt).Limit(limit).ToListAsync(cancellationToken), total);
    }

    public Task DeleteForJobAsync(string jobId, CancellationToken cancellationToken = default) =>
        Collection.DeleteManyAsync(F.Eq(x => x.JobId, jobId), cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<SyncRecord>(Builders<SyncRecord>.IndexKeys.Ascending(x => x.JobId).Ascending(x => x.Key),
                new CreateIndexOptions { Name = "ux_platform_integration_sync_record_key", Unique = true }),
            new CreateIndexModel<SyncRecord>(Builders<SyncRecord>.IndexKeys.Ascending(x => x.JobId).Ascending(x => x.OutboundStatus).Ascending(x => x.LastChangedAt),
                new CreateIndexOptions { Name = "ix_platform_integration_sync_record_outbound" })
        ], cancellationToken);
}
