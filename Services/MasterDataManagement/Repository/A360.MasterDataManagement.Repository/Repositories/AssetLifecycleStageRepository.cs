using A360.MasterDataManagement.Domain.Entities;
using MongoDB.Driver;
using A360.Repository.Repositories;

namespace A360.MasterDataManagement.Repository.Repositories;

public sealed class AssetLifecycleStageRepository : MongoRepository<AssetLifecycleStageDefinition>,
    IAssetLifecycleStageRepository,
    IMongoIndexConfigurator
{
    public const string CollectionName = "master_asset_lifecycle_stages";

    // Registered assets keep their stage by name in classification.lifecycle_stage.
    private const string LifecycleStageField = "classification.lifecycle_stage";

    public AssetLifecycleStageRepository(IMongoDatabase database)
        : base(database.GetCollection<AssetLifecycleStageDefinition>(CollectionName))
    {
    }

    public async Task<IReadOnlyList<AssetLifecycleStageDefinition>> GetAllAsync(
        string? clientId,
        CancellationToken cancellationToken = default)
    {
        return await Collection
            .Find(x => x.ClientId == clientId)
            .SortBy(x => x.Sequence)
            .ToListAsync(cancellationToken);
    }

    public async Task ReplaceAllAsync(
        string? clientId,
        IReadOnlyCollection<AssetLifecycleStageDefinition> stages,
        CancellationToken cancellationToken = default)
    {
        await Collection.DeleteManyAsync(x => x.ClientId == clientId, cancellationToken);

        if (stages.Count > 0)
        {
            await Collection.InsertManyAsync(stages, cancellationToken: cancellationToken);
        }
    }

    public async Task ReplaceNextStageCodeAsync(
        string? clientId,
        string oldCode,
        string? newCode,
        CancellationToken cancellationToken = default)
    {
        var builder = Builders<AssetLifecycleStageDefinition>.Filter;
        var filter = builder.Eq(x => x.ClientId, clientId) & builder.AnyEq(x => x.NextStages, oldCode);

        if (newCode is not null)
        {
            await Collection.UpdateManyAsync(
                filter,
                Builders<AssetLifecycleStageDefinition>.Update.AddToSet(x => x.NextStages, newCode),
                cancellationToken: cancellationToken);
        }

        await Collection.UpdateManyAsync(
            filter,
            Builders<AssetLifecycleStageDefinition>.Update.Pull(x => x.NextStages, oldCode),
            cancellationToken: cancellationToken);
    }

    public Task<IReadOnlyDictionary<string, long>> CountRegisteredAssetsAsync(
        CancellationToken cancellationToken = default)
    {
        return RegisteredAssetUsage.CountByAsync(Collection.Database, cancellationToken, LifecycleStageField);
    }

    public async Task CreateIndexesAsync(
        CancellationToken cancellationToken = default)
    {
        await Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<AssetLifecycleStageDefinition>(
                Builders<AssetLifecycleStageDefinition>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
                new CreateIndexOptions { Name = "ix_master_asset_lifecycle_stage_client_code" }),
            new CreateIndexModel<AssetLifecycleStageDefinition>(
                Builders<AssetLifecycleStageDefinition>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Sequence),
                new CreateIndexOptions { Name = "ix_master_asset_lifecycle_stage_client_sequence" })
        ], cancellationToken);
    }
}
