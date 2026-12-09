using A360.Contracts.Domain.Entities;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.Contracts.Repository.Repositories;

public interface IAssetFinancialProfileRepository : IMongoRepository<AssetFinancialProfile>
{
    Task<AssetFinancialProfile?> GetByAssetAsync(string assetId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AssetFinancialProfile>> GetByCostCenterAsync(string code, CancellationToken cancellationToken = default);

    /// <summary>Creates or replaces the asset's profile (joins the running transaction).</summary>
    Task SaveAsync(AssetFinancialProfile profile, CancellationToken cancellationToken = default);
}

public sealed class AssetFinancialProfileRepository(IMongoDatabase database)
    : MongoRepository<AssetFinancialProfile>(database.GetCollection<AssetFinancialProfile>(CollectionName)), IAssetFinancialProfileRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "asset_financial_profiles";

    public async Task<AssetFinancialProfile?> GetByAssetAsync(string assetId, CancellationToken cancellationToken = default) =>
        await Find(Builders<AssetFinancialProfile>.Filter.Eq(x => x.AssetId, assetId.Trim())).FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<AssetFinancialProfile>> GetByCostCenterAsync(string code, CancellationToken cancellationToken = default) =>
        await Find(Builders<AssetFinancialProfile>.Filter.Eq(x => x.CostCenterCode, code.Trim())).ToListAsync(cancellationToken);

    public async Task SaveAsync(AssetFinancialProfile profile, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(profile.Id))
        {
            await CreateAsync(profile, cancellationToken);
        }
        else
        {
            await UpdateAsync(profile.Id, profile, cancellationToken);
        }
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<AssetFinancialProfile>(Builders<AssetFinancialProfile>.IndexKeys.Ascending(x => x.AssetId),
                new CreateIndexOptions { Name = "ux_financial_profile_asset", Unique = true }),
            new CreateIndexModel<AssetFinancialProfile>(Builders<AssetFinancialProfile>.IndexKeys.Ascending(x => x.CostCenterCode),
                new CreateIndexOptions { Name = "ix_financial_profile_cost_center" })
        ], cancellationToken);
}
