using ProcessStageEntity = A360.Wip.Domain.Entities.ProcessStage;
using A360.Repository.Repositories;

namespace A360.Wip.Repository.Repositories;

/// <summary>Filters of the Process Stage / Routing list. Null or blank values do not filter.</summary>
public sealed record ProcessStageQuery(
    string? ClientId,
    string? ProcessMasterId,
    string? Search,
    string? StageType,
    string? Status);

public sealed record ProcessStageSummary(long Stages, long RoutingRules, long Active, long Inactive, long Draft);

public interface IProcessStageRepository : IMongoRepository<ProcessStageEntity>
{
    /// <summary>
    /// One page of non-deleted stages. sortBy is sequence (default), stageNo, stageName, stageType,
    /// plannedDuration, status or createdAt.
    /// </summary>
    Task<(IReadOnlyList<ProcessStageEntity> Items, long Total)> SearchAsync(
        ProcessStageQuery query,
        string? sortBy,
        bool descending,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    /// <summary>Stages / Routing Rules / Active / Inactive / Draft. Every filter applies except Status.</summary>
    Task<ProcessStageSummary> GetSummaryAsync(ProcessStageQuery query, CancellationToken cancellationToken = default);

    /// <summary>Every non-deleted stage of a process, by sequence.</summary>
    Task<IReadOnlyList<ProcessStageEntity>> GetByProcessAsync(string processMasterId, CancellationToken cancellationToken = default);

    Task<int> CountByProcessAsync(string processMasterId, CancellationToken cancellationToken = default);

    /// <summary>Distinct Owner Roles in use on the client's non-deleted stages.</summary>
    Task<IReadOnlyList<string>> GetOwnerRolesAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<bool> StageNoExistsAsync(string processMasterId, string stageNo, string? excludeId, CancellationToken cancellationToken = default);

    Task<bool> SequenceExistsAsync(string processMasterId, int sequence, string? excludeId, CancellationToken cancellationToken = default);

    /// <summary>The next free STG-NN within the process (deleted stages count, so numbers are never reused).</summary>
    Task<string> GetNextStageNoAsync(string processMasterId, CancellationToken cancellationToken = default);

    /// <summary>One past the highest sequence among the process's non-deleted stages.</summary>
    Task<int> GetNextSequenceAsync(string processMasterId, CancellationToken cancellationToken = default);

    /// <summary>Non-deleted stages whose routing points at the given stage.</summary>
    Task<IReadOnlyList<ProcessStageEntity>> GetRoutingToAsync(string stageId, CancellationToken cancellationToken = default);

    Task<bool> SoftDeleteAsync(string id, string? deletedBy, CancellationToken cancellationToken = default);

    Task<long> SoftDeleteManyAsync(IReadOnlyCollection<string> ids, string? clientId, string? deletedBy, CancellationToken cancellationToken = default);
}
