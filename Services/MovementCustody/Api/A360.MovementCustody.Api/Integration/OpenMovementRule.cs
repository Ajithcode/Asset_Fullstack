using A360.MovementCustody.Integration.Availability;
using A360.MovementCustody.Repository.Repositories;

namespace A360.MovementCustody.Api.Integration;

/// <summary>
/// An asset can be in one open movement (Requested, Approved or In Transit) at a time. Runs inside the save
/// transaction, so two requests for the same asset cannot both be saved.
/// </summary>
public sealed class OpenMovementRule(IAssetMovementRepository movements) : IAvailabilityRule
{
    public int Order => 20;

    public async Task<IReadOnlyList<AvailabilityBlock>> CheckAsync(AvailabilityRequest request, CancellationToken cancellationToken)
    {
        if (request.Operation != AvailabilityOperation.Movement)
        {
            return [];
        }

        var assetIds = request.AssetIds.ToHashSet(StringComparer.Ordinal);
        var open = await movements.GetOpenForAssetsAsync(assetIds, request.ExcludeMovementId, cancellationToken);

        return open
            .SelectMany(movement => movement.Assets
                .Where(asset => assetIds.Contains(asset.AssetId))
                .Select(asset => new AvailabilityBlock(asset.AssetId, "Movement & Custody",
                    $"{asset.AssetTag ?? asset.AssetId} is already in an open movement", movement.MovementNumber)))
            .DistinctBy(block => (block.AssetId, block.Reference))
            .ToList();
    }
}
