using MongoDB.Driver;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;

namespace A360.Inventory.Api.Ledger;

/// <summary>What an item row needs besides the item and its stock.</summary>
/// <param name="OnOrder">Quantity on open purchase requests, by item id.</param>
/// <param name="LowOnlyBelow">The Item Master setting: an item exactly at its reorder level is not low yet.</param>
public sealed record ItemView(IReadOnlyDictionary<string, double> OnOrder, bool LowOnlyBelow);

public sealed class ItemInsights(IPurchaseRequestRepository requests, InventoryPreferences preferences)
{
    public async Task<Dictionary<string, double>> OnOrderAsync(InventoryActor actor, CancellationToken ct) =>
        (await requests.FindAsync(actor.Filter<InventoryPurchaseRequest>()
            & Builders<InventoryPurchaseRequest>.Filter.In(x => x.RequestStatus, PurchaseRequestStatuses.Open), cancellationToken: ct))
        .SelectMany(r => r.Lines).GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));

    public async Task<ItemView> ForAsync(InventoryActor actor, CancellationToken ct) =>
        new(await OnOrderAsync(actor, ct), (await preferences.GetAsync(actor.ClientId, ct)).ItemMaster.LowStockRule == ItemMasterPreferences.Below);
}
