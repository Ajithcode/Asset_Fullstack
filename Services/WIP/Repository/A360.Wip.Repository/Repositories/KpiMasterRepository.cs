using A360.Repository.Repositories;
using A360.Wip.Domain.Entities;
using MongoDB.Driver;

namespace A360.Wip.Repository.Repositories;

/// <summary>KPI store (collection kpi_masters), scoped by client.</summary>
public sealed class KpiMasterRepository : WipRepositoryBase<KpiMaster>,
    IKpiMasterRepository,
    IMongoIndexConfigurator
{
    public const string CollectionName = "kpi_masters";

    public KpiMasterRepository(IMongoDatabase database)
        : base(database.GetCollection<KpiMaster>(CollectionName))
    {
    }

    public async Task<IReadOnlyCollection<KpiMaster>> GetByAssetIdAsync(string assetId, CancellationToken cancellationToken = default) =>
        await Collection.Find(Filter.Eq(x => x.AssetId, assetId) & NotDeleted).ToListAsync(cancellationToken);

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        var indexes = new[]
        {
            new CreateIndexModel<KpiMaster>(
                Builders<KpiMaster>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.KpiId),
                new CreateIndexOptions { Name = "ix_kpi_master_client_reference" }),

            new CreateIndexModel<KpiMaster>(
                Builders<KpiMaster>.IndexKeys.Ascending(x => x.AssetId),
                new CreateIndexOptions { Name = "ix_kpi_master_asset" })
        };

        await Collection.Indexes.CreateManyAsync(indexes, cancellationToken);
    }
}

/// <summary>KPI actual values (collection kpi_readings), scoped by client.</summary>
public sealed class KpiReadingRepository : WipRepositoryBase<KpiReading>,
    IKpiReadingRepository,
    IMongoIndexConfigurator
{
    public const string CollectionName = "kpi_readings";

    public KpiReadingRepository(IMongoDatabase database)
        : base(database.GetCollection<KpiReading>(CollectionName))
    {
    }

    public async Task<IReadOnlyList<KpiReading>> GetMeasuredAsync(string? clientId, string? kpiMasterId, DateTime? from, DateTime? to, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter(clientId) & NotDeleted;

        if (!string.IsNullOrWhiteSpace(kpiMasterId))
        {
            filter &= Filter.Eq(x => x.KpiMasterId, kpiMasterId);
        }

        if (from is { } f)
        {
            filter &= Filter.Gte(x => x.MeasuredAt, f);
        }

        if (to is { } t)
        {
            filter &= Filter.Lt(x => x.MeasuredAt, t);
        }

        return await Collection.Find(filter).SortBy(x => x.MeasuredAt).ToListAsync(cancellationToken);
    }

    public async Task<KpiReading?> GetLatestAsync(string kpiMasterId, CancellationToken cancellationToken = default) =>
        await Collection.Find(Filter.Eq(x => x.KpiMasterId, kpiMasterId) & NotDeleted)
            .SortByDescending(x => x.MeasuredAt)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<long> SoftDeleteByKpiAsync(IReadOnlyCollection<string> kpiMasterIds, string? deletedBy, CancellationToken cancellationToken = default)
    {
        if (kpiMasterIds.Count == 0)
        {
            return 0;
        }

        var result = await Collection.UpdateManyAsync(
            Filter.In(x => x.KpiMasterId, kpiMasterIds) & NotDeleted,
            Builders<KpiReading>.Update
                .Set(x => x.IsDeleted, true)
                .Set(x => x.DeletedAt, DateTime.UtcNow)
                .Set(x => x.UpdatedAt, DateTime.UtcNow)
                .Set(x => x.UpdatedBy, deletedBy),
            cancellationToken: cancellationToken);

        return result.IsAcknowledged ? result.ModifiedCount : 0;
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        await Collection.Indexes.CreateManyAsync(
            new[]
            {
                new CreateIndexModel<KpiReading>(
                    Builders<KpiReading>.IndexKeys.Ascending(x => x.KpiMasterId).Descending(x => x.MeasuredAt),
                    new CreateIndexOptions { Name = "ix_kpi_reading_kpi_measured" }),

                new CreateIndexModel<KpiReading>(
                    Builders<KpiReading>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.MeasuredAt),
                    new CreateIndexOptions { Name = "ix_kpi_reading_client_measured" })
            },
            cancellationToken);
}
