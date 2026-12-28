using MongoDB.Driver;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;

namespace A360.Inventory.Api.Ledger;

/// <summary>Loads a caller's warehouses, stores, bins and stock in one go, for the Warehouse / Store / Bin screen.</summary>
public sealed class Places(
    IWarehouseRepository warehouses,
    IInventoryStoreRepository stores,
    IStorageBinRepository bins,
    IStockBalanceRepository balances,
    IInventoryItemRepository items,
    InventoryPreferences preferences)
{
    public async Task<PlaceMap> LoadAsync(InventoryActor actor, CancellationToken ct) => new(
        await warehouses.FindAsync(actor.Filter<Warehouse>(), Builders<Warehouse>.Sort.Ascending(x => x.Code), cancellationToken: ct),
        await stores.FindAsync(actor.Filter<InventoryStore>(), Builders<InventoryStore>.Sort.Ascending(x => x.Code), cancellationToken: ct),
        await bins.FindAsync(actor.Filter<StorageBin>(), Builders<StorageBin>.Sort.Ascending(x => x.Code), cancellationToken: ct),
        await balances.FindAsync(actor.Filter<StockBalance>(), cancellationToken: ct),
        (await items.FindAsync(actor.Filter<InventoryItem>(), cancellationToken: ct)).ToDictionary(i => i.Id),
        (await preferences.GetAsync(actor.ClientId, ct)).Warehouse.NearFullPercent);
}

/// <summary>A snapshot of the places and the stock in them; builds the screen's responses.</summary>
public sealed class PlaceMap(
    List<Warehouse> warehouses, List<InventoryStore> stores, List<StorageBin> bins, List<StockBalance> balances, Dictionary<string, InventoryItem> items,
    double nearFull)
{
    /// <summary>Settings: percent from which a place is Near Full.</summary>
    public double NearFull => nearFull;
    public List<Warehouse> Warehouses => warehouses;
    public List<InventoryStore> Stores => stores;
    public List<StorageBin> Bins => bins;
    public List<StockBalance> Balances => balances;

    private readonly ILookup<string, StockBalance> byBin = balances.Where(b => b.BinId != string.Empty).ToLookup(b => b.BinId);

    public BinResponse Bin(StorageBin bin)
    {
        var rows = byBin[bin.Id].ToList();
        return BinResponse.From(bin, rows.Sum(b => b.QuantityOnHand), rows.Count > 0, nearFull);
    }

    public StoreResponse Store(InventoryStore store)
    {
        var storeBins = bins.Where(b => b.StoreId == store.Id).ToList();
        var binIds = storeBins.Select(b => b.Id).ToHashSet();
        return StoreResponse.From(store, warehouses.FirstOrDefault(w => w.Id == store.WarehouseId), storeBins.Select(Bin).ToList(),
            Figures(balances.Where(b => binIds.Contains(b.BinId)).ToList()), nearFull);
    }

    public WarehouseResponse Warehouse(Warehouse warehouse) =>
        WarehouseResponse.From(warehouse, stores.Count(s => s.WarehouseId == warehouse.Id), bins.Count(b => b.WarehouseId == warehouse.Id),
            Figures(balances.Where(b => b.WarehouseId == warehouse.Id).ToList()), bins.Where(b => b.WarehouseId == warehouse.Id).Sum(b => b.OccupiedVolume), nearFull);

    public WarehouseDetailResponse Detail(Warehouse warehouse) =>
        new(Warehouse(warehouse),
            stores.Where(s => s.WarehouseId == warehouse.Id).Select(Store).ToList(),
            bins.Where(b => b.WarehouseId == warehouse.Id).Select(Bin).ToList());

    /// <summary>Totals over some balances; an item is low / out of stock when its quantity here is at or under its reorder level / zero.</summary>
    private StockFigures Figures(IReadOnlyList<StockBalance> rows)
    {
        if (rows.Count == 0) return StockFigures.None;
        var perItem = rows.GroupBy(b => b.ItemId).Select(g => (Item: items.GetValueOrDefault(g.Key), OnHand: g.Sum(b => b.QuantityOnHand))).ToList();
        return new StockFigures(
            rows.Sum(b => b.QuantityOnHand),
            rows.Sum(b => b.QuantityAvailable),
            rows.Sum(b => b.QuantityReserved),
            perItem.Count(p => p.OnHand > 0),
            perItem.Count(p => p.Item is not null && p.OnHand > 0 && StockLevels.Of(p.Item, p.OnHand) == StockLevels.LowStock),
            perItem.Count(p => p.OnHand <= 0),
            Math.Round(rows.Sum(b => b.QuantityOnHand * b.AverageCost), 2));
    }
}
