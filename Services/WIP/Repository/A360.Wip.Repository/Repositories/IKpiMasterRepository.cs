using A360.Wip.Domain.Entities;

namespace A360.Wip.Repository.Repositories;

public interface IKpiMasterRepository : IWipRepository<KpiMaster>
{
    Task<IReadOnlyCollection<KpiMaster>> GetByAssetIdAsync(string assetId, CancellationToken cancellationToken = default);
}

public interface IKpiReadingRepository : IWipRepository<KpiReading>
{
    /// <summary>Readings of the client measured in [from, to) (open ends allowed), optionally of one KPI, oldest first.</summary>
    Task<IReadOnlyList<KpiReading>> GetMeasuredAsync(string? clientId, string? kpiMasterId, DateTime? from, DateTime? to, CancellationToken cancellationToken = default);

    /// <summary>The latest reading of a KPI (by measured time), or null.</summary>
    Task<KpiReading?> GetLatestAsync(string kpiMasterId, CancellationToken cancellationToken = default);

    Task<long> SoftDeleteByKpiAsync(IReadOnlyCollection<string> kpiMasterIds, string? deletedBy, CancellationToken cancellationToken = default);
}
