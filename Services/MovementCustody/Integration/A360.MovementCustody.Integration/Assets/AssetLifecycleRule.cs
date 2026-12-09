using A360.MovementCustody.Integration.Availability;

namespace A360.MovementCustody.Integration.Assets;

/// <summary>Only Active assets can be checked out, reserved or moved; Retired, Disposed and Lost assets are blocked.</summary>
public sealed class AssetLifecycleRule(IAssetCatalog assets) : IAvailabilityRule
{
    public int Order => 0;

    public async Task<IReadOnlyList<AvailabilityBlock>> CheckAsync(AvailabilityRequest request, CancellationToken cancellationToken)
    {
        var found = await assets.GetManyAsync(request.AssetIds, cancellationToken);
        var blocks = new List<AvailabilityBlock>();
        foreach (var assetId in request.AssetIds)
        {
            if (!found.TryGetValue(assetId, out var asset))
            {
                blocks.Add(new AvailabilityBlock(assetId, SourceModules.Assets, "The asset does not exist or was deleted"));
            }
            else if (!asset.IsTransactable)
            {
                blocks.Add(new AvailabilityBlock(asset.Id, SourceModules.Assets, $"{asset.Code} is {asset.Lifecycle}"));
            }
        }

        return blocks;
    }
}
