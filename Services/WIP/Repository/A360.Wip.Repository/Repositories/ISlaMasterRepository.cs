using SlaMasterEntity = A360.Wip.Domain.Entities.SlaMaster;
using A360.Repository.Repositories;

namespace A360.Wip.Repository.Repositories;

/// <summary>SLA store (collection sla_masters), scoped by client. SLAs are few, so the API filters them in memory.</summary>
public interface ISlaMasterRepository : IMongoRepository<SlaMasterEntity>
{
    Task<IReadOnlyCollection<SlaMasterEntity>> GetByAssetIdAsync(string assetId, CancellationToken cancellationToken = default);

    /// <summary>Every SLA of the client that is not deleted (all clients when clientId is blank).</summary>
    Task<IReadOnlyList<SlaMasterEntity>> GetAllForClientAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<bool> CodeExistsAsync(string? clientId, string code, string? excludeId, CancellationToken cancellationToken = default);

    /// <summary>SLA-{abbreviation}-NNN, numbered after the highest number in any SLA code (deleted ones count).</summary>
    Task<string> GetNextCodeAsync(string? clientId, string abbreviation, CancellationToken cancellationToken = default);

    Task<bool> SoftDeleteAsync(string id, string? deletedBy, CancellationToken cancellationToken = default);

    Task<long> SoftDeleteManyAsync(IReadOnlyCollection<string> ids, string? clientId, string? deletedBy, CancellationToken cancellationToken = default);
}
