using LocationMasterEntity = A360.Wip.Domain.Entities.LocationMaster;
using A360.Repository.Repositories;

namespace A360.Wip.Repository.Repositories;

/// <summary>
/// Location Management store (collection location_masters), scoped by client. The hierarchy is small, so the API
/// loads a client's locations whole and builds the tree, roll-ups and filters in memory.
/// </summary>
public interface ILocationMasterRepository : IMongoRepository<LocationMasterEntity>
{
    Task<IReadOnlyCollection<LocationMasterEntity>> GetByAssetIdAsync(string assetId, CancellationToken cancellationToken = default);

    /// <summary>Every location of the client that is not deleted (all clients when clientId is blank).</summary>
    Task<IReadOnlyList<LocationMasterEntity>> GetAllForClientAsync(string? clientId, CancellationToken cancellationToken = default);

    /// <summary>Whether a location that is not deleted already has this code (case ignored).</summary>
    Task<bool> CodeExistsAsync(string? clientId, string code, string? excludeId, CancellationToken cancellationToken = default);

    /// <summary>The prefix followed by the next two-digit number; deleted locations count, so codes are never reused.</summary>
    Task<string> GetNextCodeAsync(string? clientId, string prefix, CancellationToken cancellationToken = default);

    Task<bool> SoftDeleteAsync(string id, string? deletedBy, CancellationToken cancellationToken = default);

    Task<long> SoftDeleteManyAsync(IReadOnlyCollection<string> ids, string? clientId, string? deletedBy, CancellationToken cancellationToken = default);
}
