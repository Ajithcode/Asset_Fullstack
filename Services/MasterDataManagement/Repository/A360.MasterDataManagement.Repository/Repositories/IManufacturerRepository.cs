using ManufacturerEntity = A360.MasterDataManagement.Domain.Entities.Manufacturer;
using A360.Repository.Repositories;

namespace A360.MasterDataManagement.Repository.Repositories;

public interface IManufacturerRepository : IMongoRepository<ManufacturerEntity>
{
    /// <summary>All manufacturers and the active ones, for the cards above the list.</summary>
    Task<(int Total, int Active)> CountAsync(string? clientId, CancellationToken cancellationToken = default);

    /// <summary>Manufacturers listing the asset type on their Default Settings tab.</summary>
    Task<IReadOnlyCollection<string>> IdsSupplyingAssetTypeAsync(string assetTypeId, CancellationToken cancellationToken = default);

    /// <summary>Registered assets (Asset service) per manufacturer name, case ignored.</summary>
    Task<IReadOnlyDictionary<string, long>> CountRegisteredAssetsAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyCollection<ManufacturerEntity>> SearchAsync(ManufacturerFilter filter, CancellationToken cancellationToken = default);

    Task<ManufacturerEntity?> GetByCodeAsync(string code, string? clientId, CancellationToken cancellationToken = default);
}

public sealed record ManufacturerFilter(
    string? Search,
    string? Status,
    string? Country,
    string? ClientId);
