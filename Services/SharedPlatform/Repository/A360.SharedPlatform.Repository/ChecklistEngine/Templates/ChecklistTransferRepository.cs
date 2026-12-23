using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.ChecklistEngine.Templates;

public sealed class ChecklistTransferRepository(IMongoDatabase database)
    : MongoRepository<ChecklistTransfer>(database.GetCollection<ChecklistTransfer>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_checklist_transfers";

    /// <summary>The client's latest imports and exports, newest first.</summary>
    public async Task<IReadOnlyList<ChecklistTransfer>> LatestAsync(string? clientId, int limit, CancellationToken cancellationToken = default)
    {
        var f = Builders<ChecklistTransfer>.Filter;
        return await Find(string.IsNullOrWhiteSpace(clientId) ? f.Empty : f.Eq(x => x.ClientId, clientId))
            .SortByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Limit(limit).ToListAsync(cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<ChecklistTransfer>(Builders<ChecklistTransfer>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.CreatedAt),
                new CreateIndexOptions { Name = "ix_platform_checklist_transfer_client" }),
            cancellationToken: cancellationToken);
}
