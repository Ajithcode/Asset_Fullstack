using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Availability;

namespace A360.MovementCustody.Integration.Maintenance;

public sealed class MaintenanceIntegrationSettings
{
    public const string SectionName = "Maintenance";

    /// <summary>Planned maintenance (work orders, downtime) overlapping the period blocks check-outs and reservations.</summary>
    public bool BlockPlannedMaintenance { get; set; } = true;

    /// <summary>Movement types that may move an asset under maintenance (taking it to the workshop).</summary>
    public List<string> MovementTypesAllowedDuringMaintenance { get; set; } = ["Repair / Service"];

    /// <summary>Check-in conditions that open a work order in Maintenance.</summary>
    public List<string> WorkOrderConditions { get; set; } = ["Damaged"];

    public string WorkOrderType { get; set; } = "Corrective";
    public string WorkOrderCategory { get; set; } = "Breakdown";
    public string WorkOrderPriority { get; set; } = "High";

    public bool OpensWorkOrder(string? condition) =>
        condition is not null && WorkOrderConditions.Any(item => string.Equals(item, condition.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// An asset under maintenance cannot be checked out, reserved or moved (except by a repair / service movement), and
/// planned maintenance in the period blocks check-outs and reservations. Runs inside the save transaction.
/// </summary>
public sealed class MaintenanceRule(IMaintenanceWindowReader windows, IAssetCatalog assets, MaintenanceIntegrationSettings settings) : IAvailabilityRule
{
    public int Order => 30;

    public async Task<IReadOnlyList<AvailabilityBlock>> CheckAsync(AvailabilityRequest request, CancellationToken cancellationToken)
    {
        var found = await assets.GetManyAsync(request.AssetIds, cancellationToken);
        var keyToAsset = new Dictionary<string, AssetSnapshot>(StringComparer.OrdinalIgnoreCase);
        foreach (var asset in found.Values)
        {
            if (request.Operation == AvailabilityOperation.Movement
                && request.MovementTypeOf(asset.Id) is { } type
                && settings.MovementTypesAllowedDuringMaintenance.Contains(type, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var key in asset.Keys)
            {
                keyToAsset.TryAdd(key, asset);
            }
        }

        if (keyToAsset.Count == 0)
        {
            return [];
        }

        var to = request.ToUtc > request.FromUtc ? request.ToUtc : request.FromUtc.AddMinutes(1);
        var overlapping = await windows.GetAsync(keyToAsset.Keys.ToList(), request.FromUtc, to, cancellationToken);
        var planned = settings.BlockPlannedMaintenance && request.Operation != AvailabilityOperation.Movement;

        return overlapping
            .Where(window => window.Ongoing || planned)
            .Select(window => (Window: window, Asset: keyToAsset.GetValueOrDefault(window.AssetReference)))
            .Where(item => item.Asset is not null)
            .Select(item => new AvailabilityBlock(
                item.Asset!.Id,
                SourceModules.Maintenance,
                item.Window.Ongoing
                    ? $"{item.Asset.Code} is under maintenance ({item.Window.Source.ToLowerInvariant()}{(item.Window.Title is null ? "" : $": {item.Window.Title}")})"
                    : $"{item.Asset.Code} has maintenance planned {item.Window.Start:dd MMM yyyy HH:mm}–{item.Window.End:dd MMM yyyy HH:mm} UTC",
                item.Window.Reference))
            .DistinctBy(block => (block.AssetId, block.Reference, block.Reason))
            .ToList();
    }
}
