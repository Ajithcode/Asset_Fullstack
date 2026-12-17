using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.IntegrationEngine.DataSync;

/// <summary>Runs of one job in a period: how many, how they ended, and records read or sent.</summary>
public sealed record SyncRunStats(string JobId, long Runs, long Succeeded, long WithErrors, long Failed, long Running, long Records, DateTime? LastStartedAt);

public sealed class SyncRunRepository(IMongoDatabase database)
    : MongoRepository<SyncRun>(database.GetCollection<SyncRun>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_integration_sync_runs";

    private static FilterDefinitionBuilder<SyncRun> F => Builders<SyncRun>.Filter;

    public static FilterDefinition<SyncRun> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<SyncRun>> SearchAsync(
        string? clientId, string? jobId, string? status, DateTime? from, DateTime? to, int limit, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(jobId)) query &= F.Eq(x => x.JobId, jobId);
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (from is { } f) query &= F.Gte(x => x.StartedAt, f);
        if (to is { } t) query &= F.Lt(x => x.StartedAt, t);
        return await Find(query).SortByDescending(x => x.StartedAt).Limit(Math.Clamp(limit, 1, 1000)).ToListAsync(cancellationToken);
    }

    /// <summary>Per job: runs started from <paramref name="from"/> (and before <paramref name="to"/>).</summary>
    public async Task<IReadOnlyList<SyncRunStats>> StatsByJobAsync(string? clientId, DateTime from, DateTime? to, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId) & F.Gte(x => x.StartedAt, from);
        if (to is { } t) query &= F.Lt(x => x.StartedAt, t);
        static BsonDocument When(string status) => new("$cond", new BsonArray { new BsonDocument("$eq", new BsonArray { "$status", status }), 1, 0 });
        var rows = await Collection.Aggregate().Match(query).Group(new BsonDocument
        {
            { "_id", "$job_id" }, { "runs", new BsonDocument("$sum", 1) },
            { "succeeded", new BsonDocument("$sum", When(SyncRunStatus.Succeeded)) }, { "with_errors", new BsonDocument("$sum", When(SyncRunStatus.CompletedWithErrors)) },
            { "failed", new BsonDocument("$sum", When(SyncRunStatus.Failed)) }, { "running", new BsonDocument("$sum", When(SyncRunStatus.Running)) },
            { "records", new BsonDocument("$sum", new BsonDocument("$add", new BsonArray { "$read", "$sent" })) },
            { "last", new BsonDocument("$max", "$started_at") }
        }).ToListAsync(cancellationToken);
        return rows.Select(r => new SyncRunStats(r["_id"].ToString()!, Long(r["runs"]), Long(r["succeeded"]), Long(r["with_errors"]), Long(r["failed"]), Long(r["running"]),
            Long(r["records"]), r["last"].IsBsonNull ? null : r["last"].ToUniversalTime())).ToList();
    }

    private static long Long(BsonValue value) => value.IsNumeric ? value.ToInt64() : 0;

    /// <summary>The latest runs of these jobs (none given: of every job).</summary>
    public async Task<IReadOnlyList<SyncRun>> RecentAsync(string? clientId, IReadOnlyCollection<string>? jobIds, int limit, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (jobIds is not null) query &= F.In(x => x.JobId, jobIds);
        return await Find(query).SortByDescending(x => x.StartedAt).Limit(Math.Clamp(limit, 1, 500)).ToListAsync(cancellationToken);
    }

    public async Task<SyncRun?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<SyncRun>(Builders<SyncRun>.IndexKeys.Ascending(x => x.JobId).Descending(x => x.StartedAt),
                new CreateIndexOptions { Name = "ix_platform_integration_sync_run_job" }),
            new CreateIndexModel<SyncRun>(Builders<SyncRun>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.StartedAt),
                new CreateIndexOptions { Name = "ix_platform_integration_sync_run_client" })
        ], cancellationToken);
}
