using A360.MasterDataManagement.Domain.Entities;
using A360.Repository.Repositories;

namespace A360.MasterDataManagement.Repository.Repositories;

public interface IAssetLifecycleStageRepository : IMongoRepository<AssetLifecycleStageDefinition>
{
    /// <summary>The client's stages in sequence order.</summary>
    Task<IReadOnlyList<AssetLifecycleStageDefinition>> GetAllAsync(string? clientId, CancellationToken cancellationToken = default);

    /// <summary>Replaces every stage of the client with <paramref name="stages"/> (Reset to defaults).</summary>
    Task ReplaceAllAsync(string? clientId, IReadOnlyCollection<AssetLifecycleStageDefinition> stages, CancellationToken cancellationToken = default);

    /// <summary>Renames <paramref name="oldCode"/> in other stages' next stages, or removes it when <paramref name="newCode"/> is null.</summary>
    Task ReplaceNextStageCodeAsync(string? clientId, string oldCode, string? newCode, CancellationToken cancellationToken = default);

    /// <summary>Registered assets (Asset service) per lifecycle stage name, case ignored.</summary>
    Task<IReadOnlyDictionary<string, long>> CountRegisteredAssetsAsync(CancellationToken cancellationToken = default);
}
