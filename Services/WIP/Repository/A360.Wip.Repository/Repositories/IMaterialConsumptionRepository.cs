using MaterialConsumptionEntity = A360.Wip.Domain.Entities.MaterialConsumption;
using A360.Repository.Repositories;

namespace A360.Wip.Repository.Repositories;

/// <summary>Filters of the Material Consumption list. Null or blank values do not filter; dates are UTC and To is exclusive.</summary>
public sealed record MaterialConsumptionQuery(
    string? ClientId,
    string? Search,
    string? JobOrderId,
    string? Process,
    string? Location,
    DateTime? From,
    DateTime? To,
    string? Status);

public sealed record MaterialConsumptionSummary(long Consumptions, long Posted, long Pending, long Rejected, double PostedCost);

public sealed record MaterialConsumptionFilterOptions(
    IReadOnlyList<string> Processes,
    IReadOnlyList<string> Locations,
    IReadOnlyList<string> Materials);

public interface IMaterialConsumptionRepository : IMongoRepository<MaterialConsumptionEntity>
{
    Task<IReadOnlyCollection<MaterialConsumptionEntity>> GetByAssetIdAsync(string assetId, CancellationToken cancellationToken = default);

    Task<IReadOnlyCollection<MaterialConsumptionEntity>> GetByJobIdAsync(string jobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// One page of non-deleted records. sortBy is consumptionRef (default), jobOrder, process, materialCount,
    /// totalCost, consumedBy, consumedOn, status or createdAt.
    /// </summary>
    Task<(IReadOnlyList<MaterialConsumptionEntity> Items, long Total)> SearchAsync(
        MaterialConsumptionQuery query,
        string? sortBy,
        bool descending,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    /// <summary>Consumptions / Posted / Pending / Rejected. Every filter applies except Status.</summary>
    Task<MaterialConsumptionSummary> GetSummaryAsync(MaterialConsumptionQuery query, CancellationToken cancellationToken = default);

    Task<MaterialConsumptionFilterOptions> GetFilterOptionsAsync(string? clientId, CancellationToken cancellationToken = default);

    /// <summary>The next MC-NNNNNN (deleted records count, so references are never reused).</summary>
    Task<string> GetNextRefAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<bool> SoftDeleteAsync(string id, string? deletedBy, CancellationToken cancellationToken = default);
}
