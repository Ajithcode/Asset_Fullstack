using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.WorkflowEngine.Approvals;

public sealed class WorkflowDelegationRepository(IMongoDatabase database)
    : MongoRepository<WorkflowDelegation>(database.GetCollection<WorkflowDelegation>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_workflow_delegations";

    private static FilterDefinitionBuilder<WorkflowDelegation> F => Builders<WorkflowDelegation>.Filter;

    private static FilterDefinition<WorkflowDelegation> Of(string? clientId) => F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId);

    /// <summary>What a person handed over, newest first.</summary>
    public async Task<IReadOnlyList<WorkflowDelegation>> FromAsync(string? clientId, IReadOnlyCollection<string> keys, CancellationToken cancellationToken = default) =>
        await Find(Of(clientId) & F.AnyIn(x => x.FromKeys, keys)).SortByDescending(x => x.CreatedAt).Limit(200).ToListAsync(cancellationToken);

    /// <summary>What a person may act on for others now.</summary>
    public async Task<IReadOnlyList<WorkflowDelegation>> ActiveToAsync(
        string? clientId, IReadOnlyCollection<string> keys, DateTime now, CancellationToken cancellationToken = default) =>
        keys.Count == 0
            ? []
            : await Find(Of(clientId) & F.AnyIn(x => x.ToKeys, keys) & F.Eq(x => x.EndedAt, null) & F.Lte(x => x.StartsAt, now) & F.Gt(x => x.EndsAt, now))
                .Limit(200).ToListAsync(cancellationToken);

    public async Task<WorkflowDelegation?> GetForAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Of(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<WorkflowDelegation>(Builders<WorkflowDelegation>.IndexKeys.Ascending(x => x.ToKeys).Ascending(x => x.EndsAt),
                new CreateIndexOptions { Name = "ix_platform_workflow_delegation_to" }),
            new CreateIndexModel<WorkflowDelegation>(Builders<WorkflowDelegation>.IndexKeys.Ascending(x => x.FromKeys),
                new CreateIndexOptions { Name = "ix_platform_workflow_delegation_from" })
        ], cancellationToken);
}
