using ProcessMasterEntity = A360.Wip.Domain.Entities.ProcessMaster;
using A360.Repository.Repositories;

namespace A360.Wip.Repository.Repositories;

/// <summary>Filters of the Process Master list. Null or blank values do not filter.</summary>
public sealed record ProcessMasterQuery(
    string? ClientId,
    string? Search,
    string? Category,
    string? OperationType,
    string? LinkedAssetType,
    string? Status);

public sealed record ProcessMasterFilterOptions(
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> OperationTypes,
    IReadOnlyList<string> LinkedAssetTypes);

public interface IProcessMasterRepository : IMongoRepository<ProcessMasterEntity>
{
    /// <summary>
    /// One page of non-deleted processes. sortBy is processCode (default), processName, category, operationType,
    /// linkedAssetType, estimatedDuration, stages, slaTarget, version, status or createdAt.
    /// </summary>
    Task<(IReadOnlyList<ProcessMasterEntity> Items, long Total)> SearchAsync(
        ProcessMasterQuery query,
        string? sortBy,
        bool descending,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    /// <summary>Total / Active / Draft / Inactive. Every filter applies except Status.</summary>
    Task<JobMasterSummary> GetSummaryAsync(ProcessMasterQuery query, CancellationToken cancellationToken = default);

    Task<ProcessMasterFilterOptions> GetFilterOptionsAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<bool> CodeExistsAsync(string? clientId, string processCode, string? excludeId, CancellationToken cancellationToken = default);

    /// <summary>The next free code of the form PRC-NNN (deleted processes count, so codes are never reused).</summary>
    Task<string> GetNextProcessCodeAsync(string? clientId, CancellationToken cancellationToken = default);

    /// <summary>Stores the number of stages the process has (kept in step by Process Stage / Routing).</summary>
    Task SetStageCountAsync(string id, int stageCount, CancellationToken cancellationToken = default);

    Task<bool> SoftDeleteAsync(string id, string? deletedBy, CancellationToken cancellationToken = default);

    Task<long> SoftDeleteManyAsync(IReadOnlyCollection<string> ids, string? clientId, string? deletedBy, CancellationToken cancellationToken = default);
}
