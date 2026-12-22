using JobMasterEntity = A360.Wip.Domain.Entities.JobMaster;
using A360.Repository.Repositories;

namespace A360.Wip.Repository.Repositories;

/// <summary>Filters of the Job Master (Template) list. Null or blank values do not filter.</summary>
public sealed record JobMasterQuery(
    string? ClientId,
    string? Search,
    string? Category,
    string? OperationType,
    string? LinkedAssetType,
    string? JobType,
    string? Status);

public sealed record JobMasterSummary(long Total, long Active, long Draft, long Inactive);

public sealed record JobMasterFilterOptions(
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> OperationTypes,
    IReadOnlyList<string> LinkedAssetTypes,
    IReadOnlyList<string>? Recurrences = null);

public interface IJobMasterRepository : IMongoRepository<JobMasterEntity>
{
    /// <summary>One page of non-deleted templates matching the query, newest first, and the total match count.</summary>
    Task<(IReadOnlyList<JobMasterEntity> Items, long Total)> SearchAsync(
        JobMasterQuery query,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<JobMasterSummary> GetSummaryAsync(JobMasterQuery query, CancellationToken cancellationToken = default);

    Task<JobMasterFilterOptions> GetFilterOptionsAsync(string? clientId, CancellationToken cancellationToken = default);

    /// <summary>Whether a non-deleted template of the client already uses this code (case ignored), other than excludeId.</summary>
    Task<bool> CodeExistsAsync(string? clientId, string templateCode, string? excludeId, CancellationToken cancellationToken = default);

    /// <summary>The next free code of the form JOB-TMP-NNN for the client.</summary>
    Task<string> GetNextTemplateCodeAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<IReadOnlyCollection<JobMasterEntity>> GetActiveByAssetTypeAsync(
        string? clientId,
        string assetType,
        CancellationToken cancellationToken = default);

    /// <summary>Marks a template deleted; returns false when it does not exist or is already deleted.</summary>
    /// <summary>Templates (not deleted) whose SLA is one of these SLA Master ids.</summary>
    Task<IReadOnlyList<JobMasterEntity>> GetBySlaMasterIdsAsync(
        string? clientId, IReadOnlyCollection<string> slaMasterIds, CancellationToken cancellationToken = default);

    /// <summary>Job templates (not deleted) whose SLA &amp; KPIs section lists any of these KPIs.</summary>
    Task<IReadOnlyList<JobMasterEntity>> GetByKpiMasterIdsAsync(
        string? clientId, IReadOnlyCollection<string> kpiMasterIds, CancellationToken cancellationToken = default);

    Task<bool> SoftDeleteAsync(string id, string? deletedBy, CancellationToken cancellationToken = default);

    Task<long> SoftDeleteManyAsync(IReadOnlyCollection<string> ids, string? clientId, string? deletedBy, CancellationToken cancellationToken = default);
}
