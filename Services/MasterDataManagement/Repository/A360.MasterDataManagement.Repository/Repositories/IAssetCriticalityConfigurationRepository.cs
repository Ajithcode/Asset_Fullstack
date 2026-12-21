using A360.MasterDataManagement.Domain.Entities;
using A360.Repository.Repositories;

namespace A360.MasterDataManagement.Repository.Repositories;

public interface IAssetCriticalityConfigurationRepository : IMongoRepository<AssetCriticalityConfiguration>
{
    Task<AssetCriticalityConfiguration?> GetForClientAsync(string? clientId, CancellationToken cancellationToken = default);

    /// <summary>Replaces the stored configuration only while it is still at <paramref name="expectedVersion"/>; false otherwise.</summary>
    Task<bool> ReplaceIfVersionAsync(AssetCriticalityConfiguration configuration, int expectedVersion, CancellationToken cancellationToken = default);
}
