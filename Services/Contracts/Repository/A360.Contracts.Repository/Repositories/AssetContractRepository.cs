using A360.Contracts.Domain.Entities;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.Contracts.Repository.Repositories;

public sealed record AssetContractFilter(string? AssetId, string? ContractType, string? Status, string? Counterparty, string? ClientId);

public interface IAssetContractRepository : IMongoRepository<AssetContract>
{
    Task<IReadOnlyList<AssetContract>> SearchAsync(AssetContractFilter filter, CancellationToken cancellationToken = default);

    /// <summary>Active contracts ending (or due back) between now and <paramref name="until"/>.</summary>
    Task<IReadOnlyList<AssetContract>> GetEndingAsync(DateTime now, DateTime until, CancellationToken cancellationToken = default);
}

public sealed class AssetContractRepository(IMongoDatabase database)
    : MongoRepository<AssetContract>(database.GetCollection<AssetContract>(CollectionName)), IAssetContractRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "asset_contracts";

    public async Task<IReadOnlyList<AssetContract>> SearchAsync(AssetContractFilter filter, CancellationToken cancellationToken = default)
    {
        var builder = Builders<AssetContract>.Filter;
        var query = builder.Ne(x => x.IsDeleted, true);
        if (!string.IsNullOrWhiteSpace(filter.AssetId)) query &= builder.AnyEq(x => x.AssetIds, filter.AssetId.Trim());
        if (!string.IsNullOrWhiteSpace(filter.ContractType)) query &= builder.Eq(x => x.ContractType, filter.ContractType.Trim());
        if (!string.IsNullOrWhiteSpace(filter.Status)) query &= builder.Eq(x => x.Status, filter.Status.Trim());
        if (!string.IsNullOrWhiteSpace(filter.Counterparty)) query &= builder.Eq(x => x.Counterparty, filter.Counterparty.Trim());
        if (!string.IsNullOrWhiteSpace(filter.ClientId)) query &= builder.Eq(x => x.ClientId, filter.ClientId);
        return await Find(query).SortByDescending(x => x.StartDate).Limit(1000).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AssetContract>> GetEndingAsync(DateTime now, DateTime until, CancellationToken cancellationToken = default)
    {
        var builder = Builders<AssetContract>.Filter;
        return await Find(builder.Ne(x => x.IsDeleted, true) & builder.Eq(x => x.Status, ContractStatuses.Active)
                          & builder.Or(
                              builder.And(builder.Gte(x => x.EndDate, now), builder.Lte(x => x.EndDate, until)),
                              builder.And(builder.Gte(x => x.ReturnDueDate, now), builder.Lte(x => x.ReturnDueDate, until))))
            .SortBy(x => x.EndDate).ToListAsync(cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<AssetContract>(Builders<AssetContract>.IndexKeys.Ascending(x => x.AssetIds).Ascending(x => x.Status),
                new CreateIndexOptions { Name = "ix_contract_assets" }),
            new CreateIndexModel<AssetContract>(Builders<AssetContract>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ContractNumber),
                new CreateIndexOptions { Name = "ix_contract_number" })
        ], cancellationToken);
}
