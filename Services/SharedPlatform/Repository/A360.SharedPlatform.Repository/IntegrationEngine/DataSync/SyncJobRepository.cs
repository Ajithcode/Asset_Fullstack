using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.IntegrationEngine.DataSync;

/// <summary>What a finished run writes back to its job.</summary>
public sealed record SyncJobRunResult(string RunNumber, string RunStatus, DateTime RunAt, DateTime? NextRunAt, string? Watermark, int FailedRunsInARow = 0);

public sealed class SyncJobRepository(IMongoDatabase database)
    : MongoRepository<SyncJob>(database.GetCollection<SyncJob>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_integration_sync_jobs";

    private static FilterDefinitionBuilder<SyncJob> F => Builders<SyncJob>.Filter;

    public static FilterDefinition<SyncJob> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<SyncJob>> SearchAsync(
        string? clientId, string? systemId, string? direction, string? status, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(systemId)) query &= F.Eq(x => x.SystemId, systemId);
        if (!string.IsNullOrWhiteSpace(direction)) query &= F.Regex(x => x.Direction, MongoText.Exactly(direction));
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Code, pattern) | F.Regex(x => x.Name, pattern) | F.Regex(x => x.Entity, pattern);
        }

        return await Find(query).SortBy(x => x.Code).ToListAsync(cancellationToken);
    }

    public async Task<SyncJob?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<SyncJob?> GetByCodeAsync(string code, string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId) & F.Regex(x => x.Code, MongoText.Exactly(code))).FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> CodeTakenAsync(string code, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Code, MongoText.Exactly(code));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    public Task<long> CountForSystemAsync(string systemId, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.SystemId, systemId), cancellationToken: cancellationToken);

    public Task<long> CountUsingEndpointAsync(string endpointCode, string? clientId, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(Visible(clientId) & F.Regex(x => x.EndpointCode, MongoText.Exactly(endpointCode)), cancellationToken: cancellationToken);

    private static FilterDefinition<SyncJob> Free(DateTime now) => F.Eq(x => x.LeaseUntil, null) | F.Lt(x => x.LeaseUntil, now);

    /// <summary>Jobs of these systems (integration flows of ERP systems).</summary>
    public async Task<IReadOnlyList<SyncJob>> ForSystemsAsync(string? clientId, IReadOnlyCollection<string> systemIds, CancellationToken cancellationToken = default) =>
        systemIds.Count == 0 ? [] : await Find(Visible(clientId) & F.In(x => x.SystemId, systemIds)).SortBy(x => x.Name).ToListAsync(cancellationToken);

    /// <summary>Takes one active scheduled job whose time has come and nobody is running.</summary>
    public async Task<SyncJob?> ClaimDueAsync(DateTime now, DateTime leaseUntil, CancellationToken cancellationToken = default) =>
        await Collection.FindOneAndUpdateAsync(
            F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.Status, SyncJobStatus.Active) & F.Ne(x => x.NextRunAt, null) & F.Lte(x => x.NextRunAt, now) & Free(now),
            Builders<SyncJob>.Update.Set(x => x.LeaseUntil, leaseUntil),
            new FindOneAndUpdateOptions<SyncJob> { ReturnDocument = ReturnDocument.After, Sort = Builders<SyncJob>.Sort.Ascending(x => x.NextRunAt) }, cancellationToken);

    /// <summary>Takes this job for a run, unless one is going.</summary>
    public async Task<SyncJob?> ClaimAsync(string id, DateTime now, DateTime leaseUntil, CancellationToken cancellationToken = default) =>
        await Collection.FindOneAndUpdateAsync(F.Eq(x => x.Id, id) & F.Eq(x => x.IsDeleted, false) & Free(now),
            Builders<SyncJob>.Update.Set(x => x.LeaseUntil, leaseUntil), new FindOneAndUpdateOptions<SyncJob> { ReturnDocument = ReturnDocument.After }, cancellationToken);

    /// <summary>Keeps hold of a job through a long run.</summary>
    public Task ExtendAsync(string id, DateTime leaseUntil, CancellationToken cancellationToken = default) =>
        Collection.UpdateOneAsync(F.Eq(x => x.Id, id), Builders<SyncJob>.Update.Set(x => x.LeaseUntil, leaseUntil), cancellationToken: cancellationToken);

    /// <summary>Lets the job go after a run, with its outcome, next time and watermark.</summary>
    public Task ReleaseAsync(string id, SyncJobRunResult result, CancellationToken cancellationToken = default) =>
        Collection.UpdateOneAsync(F.Eq(x => x.Id, id), Builders<SyncJob>.Update
            .Set(x => x.LeaseUntil, null).Set(x => x.LastRunNumber, result.RunNumber).Set(x => x.LastRunStatus, result.RunStatus).Set(x => x.LastRunAt, result.RunAt)
            .Set(x => x.NextRunAt, result.NextRunAt).Set(x => x.FailedRunsInARow, result.FailedRunsInARow).Max(x => x.Watermark, result.Watermark),
            cancellationToken: cancellationToken);

    /// <summary>Jobs running now (holding a lease).</summary>
    public Task<long> CountRunningAsync(string? clientId, DateTime now, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(Visible(clientId) & F.Gt(x => x.LeaseUntil, now), cancellationToken: cancellationToken);

    /// <summary>Moves the watermark on (never back: pushes and pulls at the same time keep the highest).</summary>
    public Task RaiseWatermarkAsync(string id, string? watermark, CancellationToken cancellationToken = default) =>
        watermark is null ? Task.CompletedTask
            : Collection.UpdateOneAsync(F.Eq(x => x.Id, id), Builders<SyncJob>.Update.Max(x => x.Watermark, watermark), cancellationToken: cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<SyncJob>(Builders<SyncJob>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
                new CreateIndexOptions<SyncJob>
                {
                    Name = "ux_platform_integration_sync_job_code", Unique = true, Collation = new Collation("en", strength: CollationStrength.Secondary),
                    PartialFilterExpression = new BsonDocument("is_deleted", false)
                }),
            new CreateIndexModel<SyncJob>(Builders<SyncJob>.IndexKeys.Ascending(x => x.Status).Ascending(x => x.NextRunAt),
                new CreateIndexOptions { Name = "ix_platform_integration_sync_job_due" })
        ], cancellationToken);
}
