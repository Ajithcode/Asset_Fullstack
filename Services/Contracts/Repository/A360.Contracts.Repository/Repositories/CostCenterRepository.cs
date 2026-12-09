using A360.Contracts.Domain.Entities;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.Contracts.Repository.Repositories;

/// <summary>A cost center as the ERP lists it.</summary>
public sealed record ErpCostCenter(string Code, string Name, string? Company, bool IsActive);

public sealed record CostCenterSyncResult(int Added, int Updated, int Deactivated);

public interface ICostCenterRepository : IMongoRepository<CostCenter>
{
    Task<CostCenter?> GetByCodeAsync(string code, string? clientId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CostCenter>> SearchAsync(bool? active, string? clientId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes the ERP-sourced cost centers match <paramref name="fromErp"/>: adds and updates them, and deactivates those
    /// the ERP no longer lists. Manual cost centers are left alone.
    /// </summary>
    Task<CostCenterSyncResult> SyncFromErpAsync(IReadOnlyList<ErpCostCenter> fromErp, string? clientId, DateTime now, CancellationToken cancellationToken = default);
}

public sealed class CostCenterRepository(IMongoDatabase database)
    : MongoRepository<CostCenter>(database.GetCollection<CostCenter>(CollectionName)), ICostCenterRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "cost_centers";

    public async Task<CostCenter?> GetByCodeAsync(string code, string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Builders<CostCenter>.Filter.Eq(x => x.Code, code.Trim()) & Builders<CostCenter>.Filter.Eq(x => x.ClientId, clientId)
                   & Builders<CostCenter>.Filter.Ne(x => x.IsDeleted, true))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<CostCenter>> SearchAsync(bool? active, string? clientId, CancellationToken cancellationToken = default)
    {
        var builder = Builders<CostCenter>.Filter;
        var query = builder.Ne(x => x.IsDeleted, true);
        if (active is { } value) query &= builder.Eq(x => x.IsActive, value);
        if (!string.IsNullOrWhiteSpace(clientId)) query &= builder.Or(builder.Eq(x => x.ClientId, clientId), builder.Eq(x => x.ClientId, null));
        return await Find(query).SortBy(x => x.Code).ToListAsync(cancellationToken);
    }

    public async Task<CostCenterSyncResult> SyncFromErpAsync(
        IReadOnlyList<ErpCostCenter> fromErp, string? clientId, DateTime now, CancellationToken cancellationToken = default)
    {
        int added = 0, updated = 0;
        var builder = Builders<CostCenter>.Filter;
        var listed = fromErp.Where(item => !string.IsNullOrWhiteSpace(item.Code)).DistinctBy(item => item.Code.Trim()).ToList();
        foreach (var item in listed)
        {
            var code = item.Code.Trim();
            var result = await Collection.UpdateOneAsync(
                builder.Eq(x => x.Code, code) & builder.Eq(x => x.ClientId, clientId),
                Builders<CostCenter>.Update
                    .Set(x => x.Name, string.IsNullOrWhiteSpace(item.Name) ? code : item.Name.Trim())
                    .Set(x => x.Company, item.Company)
                    .Set(x => x.IsActive, item.IsActive)
                    .Set(x => x.Source, CostCenterSources.Erp)
                    .Set(x => x.SyncedAt, now)
                    .Set(x => x.IsDeleted, false)
                    .Set(x => x.UpdatedAt, now)
                    .SetOnInsert(x => x.Status, "Active")
                    .SetOnInsert(x => x.CreatedAt, now)
                    .SetOnInsert(x => x.CreatedBy, "system (ERP)"),
                new UpdateOptions { IsUpsert = true }, cancellationToken);
            if (result.UpsertedId is not null) added++;
            else if (result.ModifiedCount > 0) updated++;
        }

        var codes = listed.Select(item => item.Code.Trim()).ToList();
        var gone = await Collection.UpdateManyAsync(
            builder.Eq(x => x.Source, CostCenterSources.Erp) & builder.Eq(x => x.ClientId, clientId)
            & builder.Eq(x => x.IsActive, true) & builder.Nin(x => x.Code, codes),
            Builders<CostCenter>.Update.Set(x => x.IsActive, false).Set(x => x.SyncedAt, now).Set(x => x.UpdatedAt, now),
            cancellationToken: cancellationToken);

        return new CostCenterSyncResult(added, updated, (int)gone.ModifiedCount);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<CostCenter>(
            Builders<CostCenter>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
            new CreateIndexOptions { Name = "ux_cost_center_code", Unique = true }), cancellationToken: cancellationToken);
}
