using AssetSubTypeEntity = A360.MasterDataManagement.Domain.Entities.AssetSubType;
using A360.Repository.Repositories;

namespace A360.MasterDataManagement.Repository.Repositories;

public interface IAssetSubTypeRepository : IMongoRepository<AssetSubTypeEntity>
{
    Task<IReadOnlyCollection<AssetSubTypeEntity>> SearchAsync(AssetSubTypeFilter filter, CancellationToken cancellationToken = default);

    /// <summary>Counts for the cards above the list: total, active, the rest (inactive) and distinct parent asset types.</summary>
    Task<AssetSubTypeSummary> GetSummaryAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<AssetSubTypeEntity?> GetByCodeAsync(string code, string? clientId, CancellationToken cancellationToken = default);

    Task<bool> NameExistsUnderAssetTypeAsync(string name, string assetTypeId, string? clientId, string? excludeId, CancellationToken cancellationToken = default);

    Task<bool> AnyWithAssetTypeAsync(string assetTypeId, CancellationToken cancellationToken = default);

    /// <summary>Keeps the copied asset type name and category in step when the asset type changes.</summary>
    Task UpdateAssetTypeAsync(string assetTypeId, string assetTypeName, Domain.ValueObjects.MasterDataReference? category, CancellationToken cancellationToken = default);

    /// <summary>Registered assets (Asset service) per sub type name, case ignored; deleted assets are not counted.</summary>
    Task<IReadOnlyDictionary<string, long>> CountRegisteredAssetsAsync(CancellationToken cancellationToken = default);
}

public sealed record AssetSubTypeFilter(
    string? Search,
    string? Status,
    string? AssetTypeId,
    string? CategoryId,
    string? ClientId);

public sealed record AssetSubTypeSummary(
    int Total,
    int Active,
    int Inactive,
    int ParentAssetTypes);
