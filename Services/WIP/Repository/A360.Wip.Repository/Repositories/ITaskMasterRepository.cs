using TaskMasterEntity = A360.Wip.Domain.Entities.TaskMaster;
using A360.Repository.Repositories;

namespace A360.Wip.Repository.Repositories;

/// <summary>Filters of the Task Master list. Null or blank values do not filter.</summary>
public sealed record TaskMasterQuery(
    string? ClientId,
    string? Search,
    string? Category,
    string? TaskType,
    string? LinkedAssetType,
    string? Criticality,
    string? Status);

public sealed record TaskMasterFilterOptions(
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> TaskTypes,
    IReadOnlyList<string> LinkedAssetTypes,
    IReadOnlyList<string> SkillRoles);

public interface ITaskMasterRepository : IMongoRepository<TaskMasterEntity>
{
    /// <summary>
    /// One page of non-deleted tasks. sortBy is taskCode (default), taskName, category, taskType,
    /// linkedAssetType, estimatedTime, criticality, status or createdAt.
    /// </summary>
    Task<(IReadOnlyList<TaskMasterEntity> Items, long Total)> SearchAsync(
        TaskMasterQuery query,
        string? sortBy,
        bool descending,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    /// <summary>Total / Active / Draft / Inactive. Every filter applies except Status.</summary>
    Task<JobMasterSummary> GetSummaryAsync(TaskMasterQuery query, CancellationToken cancellationToken = default);

    Task<TaskMasterFilterOptions> GetFilterOptionsAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<bool> CodeExistsAsync(string? clientId, string taskCode, string? excludeId, CancellationToken cancellationToken = default);

    /// <summary>The next free code of the form TSK-NNN (deleted tasks count, so codes are never reused).</summary>
    Task<string> GetNextTaskCodeAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<bool> SoftDeleteAsync(string id, string? deletedBy, CancellationToken cancellationToken = default);

    Task<long> SoftDeleteManyAsync(IReadOnlyCollection<string> ids, string? clientId, string? deletedBy, CancellationToken cancellationToken = default);
}
