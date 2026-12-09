using A360.Repository.Repositories;
using A360.Wip.Domain.Entities;
using MongoDB.Driver;

namespace A360.Wip.Repository.Repositories;

public sealed record WipAllocationFilter(string? AssetId, string? JobId, string? ProjectId, string? Status, string? ClientId);

public interface IWipAssetAllocationRepository : IMongoRepository<WipAssetAllocation>
{
    Task<IReadOnlyList<WipAssetAllocation>> SearchAsync(WipAllocationFilter filter, CancellationToken cancellationToken = default);

    /// <summary>Active allocations of the asset overlapping from–to (to null: open-ended), other than <paramref name="excludeId"/>.</summary>
    Task<IReadOnlyList<WipAssetAllocation>> GetActiveOverlappingAsync(
        string assetId, DateTime from, DateTime? to, string? excludeId, CancellationToken cancellationToken = default);
}

public sealed class WipAssetAllocationRepository(IMongoDatabase database)
    : MongoRepository<WipAssetAllocation>(database.GetCollection<WipAssetAllocation>(CollectionName)), IWipAssetAllocationRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "wip_asset_allocations";

    public async Task<IReadOnlyList<WipAssetAllocation>> SearchAsync(WipAllocationFilter filter, CancellationToken cancellationToken = default)
    {
        var builder = Builders<WipAssetAllocation>.Filter;
        var query = builder.Ne(x => x.IsDeleted, true);
        if (!string.IsNullOrWhiteSpace(filter.AssetId)) query &= builder.Eq(x => x.AssetId, filter.AssetId.Trim());
        if (!string.IsNullOrWhiteSpace(filter.JobId)) query &= builder.Eq(x => x.JobId, filter.JobId.Trim());
        if (!string.IsNullOrWhiteSpace(filter.ProjectId)) query &= builder.Eq(x => x.ProjectId, filter.ProjectId.Trim());
        if (!string.IsNullOrWhiteSpace(filter.Status)) query &= builder.Eq(x => x.Status, filter.Status.Trim());
        if (!string.IsNullOrWhiteSpace(filter.ClientId)) query &= builder.Eq(x => x.ClientId, filter.ClientId);
        return await Find(query).SortByDescending(x => x.AllocatedFrom).Limit(1000).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<WipAssetAllocation>> GetActiveOverlappingAsync(
        string assetId, DateTime from, DateTime? to, string? excludeId, CancellationToken cancellationToken = default)
    {
        var builder = Builders<WipAssetAllocation>.Filter;
        var query = builder.Eq(x => x.AssetId, assetId) & builder.Eq(x => x.Status, WipAllocationStatus.Active) & builder.Ne(x => x.IsDeleted, true)
                    & builder.Or(builder.Eq(x => x.AllocatedTo, null), builder.Gt(x => x.AllocatedTo, from));
        if (to is { } end) query &= builder.Lt(x => x.AllocatedFrom, end);
        if (excludeId is not null) query &= builder.Ne(x => x.Id, excludeId);
        return await Find(query).ToListAsync(cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<WipAssetAllocation>(
                Builders<WipAssetAllocation>.IndexKeys.Ascending(x => x.AssetId).Ascending(x => x.Status),
                new CreateIndexOptions { Name = "ix_wip_allocation_asset" }),
            new CreateIndexModel<WipAssetAllocation>(
                Builders<WipAssetAllocation>.IndexKeys.Ascending(x => x.JobId),
                new CreateIndexOptions { Name = "ix_wip_allocation_job" })
        ], cancellationToken);
}
