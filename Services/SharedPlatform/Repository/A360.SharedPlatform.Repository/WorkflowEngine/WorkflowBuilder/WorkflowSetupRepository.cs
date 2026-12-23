using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.WorkflowEngine.WorkflowBuilder;

public sealed class WorkflowSetupRepository(IMongoDatabase database)
    : MongoRepository<WorkflowSetup>(database.GetCollection<WorkflowSetup>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_workflow_setup";

    /// <summary>The client's own settings; null until first saved.</summary>
    public async Task<WorkflowSetup?> GetForAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Builders<WorkflowSetup>.Filter.Eq(x => x.ClientId, clientId)).FirstOrDefaultAsync(cancellationToken);

    /// <summary>The settings in force: the client's own, else the shared ones, else the defaults.</summary>
    public async Task<WorkflowSetup> InForceAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await GetForAsync(clientId, cancellationToken)
        ?? (clientId is null ? null : await GetForAsync(null, cancellationToken))
        ?? new WorkflowSetup();

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<WorkflowSetup>(Builders<WorkflowSetup>.IndexKeys.Ascending(x => x.ClientId),
                new CreateIndexOptions { Name = "ux_platform_workflow_setup_client", Unique = true }),
            cancellationToken: cancellationToken);
}
