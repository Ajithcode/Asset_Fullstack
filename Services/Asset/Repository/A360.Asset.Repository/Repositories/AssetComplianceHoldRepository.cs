using A360.Asset.Domain.Entities;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.Asset.Repository.Repositories;

public interface IAssetComplianceHoldRepository : IMongoRepository<AssetComplianceHold>
{
    Task<IReadOnlyList<AssetComplianceHold>> SearchAsync(string? assetId, bool? active, string? clientId, CancellationToken cancellationToken = default);
}

public sealed class AssetComplianceHoldRepository(IMongoDatabase database)
    : MongoRepository<AssetComplianceHold>(database.GetCollection<AssetComplianceHold>(CollectionName)), IAssetComplianceHoldRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "asset_compliance_holds";

    public async Task<IReadOnlyList<AssetComplianceHold>> SearchAsync(string? assetId, bool? active, string? clientId, CancellationToken cancellationToken = default)
    {
        var builder = Builders<AssetComplianceHold>.Filter;
        var query = builder.Ne(x => x.IsDeleted, true);
        if (!string.IsNullOrWhiteSpace(assetId)) query &= builder.Eq(x => x.AssetRegistrationId, assetId.Trim());
        if (active is { } value) query &= builder.Eq(x => x.Active, value);
        if (!string.IsNullOrWhiteSpace(clientId)) query &= builder.Eq(x => x.ClientId, clientId);
        return await Find(query).SortByDescending(x => x.From).Limit(1000).ToListAsync(cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<AssetComplianceHold>(
            Builders<AssetComplianceHold>.IndexKeys.Ascending(x => x.AssetRegistrationId).Ascending(x => x.Active),
            new CreateIndexOptions { Name = "ix_compliance_hold_asset" }), cancellationToken: cancellationToken);
}
