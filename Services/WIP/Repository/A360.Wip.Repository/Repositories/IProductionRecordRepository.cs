using A360.Wip.Domain.Entities;

namespace A360.Wip.Repository.Repositories;

public interface IProductionRecordRepository : IWipRepository<ProductionRecord>
{
    Task<IReadOnlyCollection<ProductionRecord>> GetByJobIdAsync(string jobId, CancellationToken cancellationToken = default);
}
