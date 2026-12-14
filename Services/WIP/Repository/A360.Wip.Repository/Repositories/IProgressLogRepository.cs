using ProgressLogEntity = A360.Wip.Domain.Entities.ProgressLog;

namespace A360.Wip.Repository.Repositories;

public interface IProgressLogRepository : IWipRepository<ProgressLogEntity>
{
    Task<IReadOnlyCollection<ProgressLogEntity>> GetByAssetIdAsync(string assetId, CancellationToken cancellationToken = default);

    /// <summary>A job order's updates, newest first (by id or Job Order No.).</summary>
    Task<IReadOnlyCollection<ProgressLogEntity>> GetByJobIdAsync(string jobId, CancellationToken cancellationToken = default);

    Task<IReadOnlyCollection<ProgressLogEntity>> GetByTaskIdAsync(string taskId, CancellationToken cancellationToken = default);

    /// <summary>Per job order id: its newest update and its update count.</summary>
    Task<IReadOnlyDictionary<string, (ProgressLogEntity Latest, int Count)>> GetLatestByJobAsync(string? clientId, CancellationToken cancellationToken = default);
}
