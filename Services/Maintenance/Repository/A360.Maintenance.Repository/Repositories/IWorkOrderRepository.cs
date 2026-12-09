
using WorkOrderEntity = A360.Maintenance.Domain.Entities.WorkOrder;
using A360.Repository.Repositories;

namespace A360.Maintenance.Repository.Repositories;

public interface IWorkOrderRepository : IMongoRepository<WorkOrderEntity>
{
    Task<IReadOnlyCollection<WorkOrderEntity>> GetByAssetIdAsync(string assetId, CancellationToken cancellationToken = default);

    Task<IReadOnlyCollection<WorkOrderEntity>> GetByAssetIdsAsync(IReadOnlyCollection<string> assetIds, CancellationToken cancellationToken = default);

    /// <summary>The work order created with this idempotency key, if any.</summary>
    Task<WorkOrderEntity?> GetByIdempotencyKeyAsync(string key, CancellationToken cancellationToken = default);
}
