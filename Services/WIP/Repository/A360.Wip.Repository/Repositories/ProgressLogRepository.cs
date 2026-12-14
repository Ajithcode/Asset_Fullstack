using MongoDB.Driver;
using A360.Repository.Repositories;
using ProgressLogEntity = A360.Wip.Domain.Entities.ProgressLog;

namespace A360.Wip.Repository.Repositories;

/// <summary>Progress Log store (collection progress_logs), scoped by client.</summary>
public sealed class ProgressLogRepository : WipRepositoryBase<ProgressLogEntity>,
    IProgressLogRepository,
    IMongoIndexConfigurator
{
    public const string CollectionName = "progress_logs";

    public ProgressLogRepository(IMongoDatabase database)
        : base(database.GetCollection<ProgressLogEntity>(CollectionName))
    {
    }

    public async Task<IReadOnlyCollection<ProgressLogEntity>> GetByAssetIdAsync(string assetId, CancellationToken cancellationToken = default) =>
        await Collection.Find(Filter.Eq(x => x.AssetId, assetId) & NotDeleted)
            .SortByDescending(x => x.Timestamp)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyCollection<ProgressLogEntity>> GetByJobIdAsync(string jobId, CancellationToken cancellationToken = default) =>
        await Collection.Find((Filter.Eq(x => x.JobId, jobId) | Filter.Eq(x => x.JobOrderNo, jobId)) & NotDeleted)
            .SortByDescending(x => x.Timestamp)
            .ThenByDescending(x => x.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyCollection<ProgressLogEntity>> GetByTaskIdAsync(string taskId, CancellationToken cancellationToken = default) =>
        await Collection.Find(Filter.Eq(x => x.TaskId, taskId) & NotDeleted)
            .SortByDescending(x => x.Timestamp)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<string, (ProgressLogEntity Latest, int Count)>> GetLatestByJobAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var logs = await Collection.Find(ClientFilter(clientId) & NotDeleted & Filter.Ne(x => x.JobId, null))
            .SortByDescending(x => x.Timestamp)
            .ThenByDescending(x => x.CreatedAt)
            .ToListAsync(cancellationToken);

        return logs
            .GroupBy(l => l.JobId!)
            .ToDictionary(g => g.Key, g => (g.First(), g.Count()));
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        var indexes = new[]
        {
            new CreateIndexModel<ProgressLogEntity>(
                Builders<ProgressLogEntity>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.LogId),
                new CreateIndexOptions { Name = "ix_progress_log_client_reference" }),

            new CreateIndexModel<ProgressLogEntity>(
                Builders<ProgressLogEntity>.IndexKeys.Ascending(x => x.AssetId),
                new CreateIndexOptions { Name = "ix_progress_log_asset" }),

            new CreateIndexModel<ProgressLogEntity>(
                Builders<ProgressLogEntity>.IndexKeys.Ascending(x => x.JobId),
                new CreateIndexOptions { Name = "ix_progress_log_job" }),

            new CreateIndexModel<ProgressLogEntity>(
                Builders<ProgressLogEntity>.IndexKeys.Ascending(x => x.TaskId).Ascending(x => x.Timestamp),
                new CreateIndexOptions { Name = "ix_progress_log_task_timestamp" })
        };

        await Collection.Indexes.CreateManyAsync(indexes, cancellationToken);
    }
}
