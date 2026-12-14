using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.IntegrationEngine.DataSync;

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
