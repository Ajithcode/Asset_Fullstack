using A360.MasterDataManagement.Domain.Entities;
using MongoDB.Driver;
using A360.Repository.Repositories;

namespace A360.MasterDataManagement.Repository.Repositories;

public sealed class AssetCriticalityConfigurationRepository : MongoRepository<AssetCriticalityConfiguration>,
    IAssetCriticalityConfigurationRepository,
    IMongoIndexConfigurator
{
    public const string CollectionName = "master_asset_criticality_configurations";

    public AssetCriticalityConfigurationRepository(IMongoDatabase database)
        : base(database.GetCollection<AssetCriticalityConfiguration>(CollectionName))
    {
    }

    public async Task<AssetCriticalityConfiguration?> GetForClientAsync(
        string? clientId,
        CancellationToken cancellationToken = default)
    {
        return await Collection
            .Find(x => x.ClientId == clientId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> ReplaceIfVersionAsync(
        AssetCriticalityConfiguration configuration,
        int expectedVersion,
        CancellationToken cancellationToken = default)
    {
        var result = await Collection.ReplaceOneAsync(
            x => x.Id == configuration.Id && x.Version == expectedVersion,
            configuration,
            cancellationToken: cancellationToken);

        return result.MatchedCount == 1;
    }

    public async Task CreateIndexesAsync(
        CancellationToken cancellationToken = default)
    {
        await Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<AssetCriticalityConfiguration>(
                Builders<AssetCriticalityConfiguration>.IndexKeys.Ascending(x => x.ClientId),
                new CreateIndexOptions { Name = "ix_master_asset_criticality_configuration_client", Unique = true }),
            cancellationToken: cancellationToken);
    }
}
