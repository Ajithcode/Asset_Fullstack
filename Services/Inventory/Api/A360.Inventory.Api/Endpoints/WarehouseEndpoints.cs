using System.Text.RegularExpressions;
using MongoDB.Driver;
using A360.Domain.Entities;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Ledger;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;
using A360.Repository.Activity;
using static A360.Inventory.Api.Endpoints.EndpointSupport;

namespace A360.Inventory.Api.Endpoints;

/// <summary>
/// Inventory › Warehouse / Store / Bin: warehouses (WH-01), the stores inside them (ST-01) and their bins (BIN-A11),
/// with the Location Hierarchy tree and the Capacity &amp; Utilization tab. Stock figures come from the ledger.
/// </summary>
public static class WarehouseEndpoints
{
    public const string Route = "/api/inventory/warehouses";
    public const string StoreRoute = "/api/inventory/stores";
    public const string BinRoute = "/api/inventory/bins";

    public static IEndpointRouteBuilder MapWarehouseEndpoints(this IEndpointRouteBuilder routes)
    {
        var warehouses = routes.MapGroup(Route).WithTags("Inventory · Warehouse / Store / Bin");
        warehouses.MapGet("", ListAsync).WithName("ListInventoryWarehouses");
        warehouses.MapGet("/summary", SummaryAsync).WithName("InventoryWarehouseSummary");
        warehouses.MapGet("/form-options", FormOptionsAsync).WithName("InventoryWarehouseFormOptions");
        warehouses.MapGet("/hierarchy", HierarchyAsync).WithName("InventoryLocationHierarchy");
        warehouses.MapGet("/capacity", CapacityAsync).WithName("InventoryCapacityUtilization");
        warehouses.MapGet("/{id}", GetAsync).WithName("GetInventoryWarehouse");
        warehouses.MapPost("", CreateAsync).WithName("CreateInventoryWarehouse");
        warehouses.MapPut("/{id}/status", SetStatusAsync).WithName("SetInventoryWarehouseStatus");
        warehouses.MapPut("/{id}", UpdateAsync).WithName("UpdateInventoryWarehouse");
        warehouses.MapDelete("/{id}", DeleteAsync).WithName("DeleteInventoryWarehouse");
        warehouses.MapGet("/{id}/stores", (string id, string? search, string? status, string? storeType, int? page, int? pageSize, Places places, InventoryActor actor,
            CancellationToken ct) => ListStoresAsync(id, search, status, storeType, page, pageSize, places, actor, ct)).WithName("ListInventoryWarehouseStores");
        warehouses.MapGet("/{id}/bins", (string id, string? storeId, string? search, string? status, string? utilization, int? page, int? pageSize, Places places,
            InventoryActor actor, CancellationToken ct) => ListBinsAsync(id, storeId, search, status, utilization, page, pageSize, places, actor, ct))
            .WithName("ListInventoryWarehouseBins");

        var stores = routes.MapGroup(StoreRoute).WithTags("Inventory · Warehouse / Store / Bin");
        stores.MapGet("", ListStoresAsync).WithName("ListInventoryStores");
        stores.MapGet("/{id}", GetStoreAsync).WithName("GetInventoryStore");
        stores.MapPost("", CreateStoreAsync).WithName("CreateInventoryStore");
        stores.MapPut("/{id}", UpdateStoreAsync).WithName("UpdateInventoryStore");
        stores.MapDelete("/{id}", DeleteStoreAsync).WithName("DeleteInventoryStore");

        var bins = routes.MapGroup(BinRoute).WithTags("Inventory · Warehouse / Store / Bin");
        bins.MapGet("", ListBinsAsync).WithName("ListInventoryBins");
        bins.MapGet("/{id}", GetBinAsync).WithName("GetInventoryBin");
        bins.MapPost("", CreateBinAsync).WithName("CreateInventoryBin");
        bins.MapPut("/{id}", UpdateBinAsync).WithName("UpdateInventoryBin");
        bins.MapDelete("/{id}", DeleteBinAsync).WithName("DeleteInventoryBin");

        return routes;
    }

    // ================================================================ warehouses

    public static async Task<IResult> ListAsync(
        string? search, string? status, string? warehouseType, string? location, int? page, int? pageSize, Places places, InventoryActor actor, CancellationToken ct)
    {
        var map = await places.LoadAsync(actor, ct);
        var search_ = Text.Search(search);
        var rows = map.Warehouses
            .Where(w => Text.Clean(status) is not { } s || w.Status == RecordStatuses.Of(s))
            .Where(w => Text.Clean(warehouseType) is not { } t || Text.Is(w.WarehouseType, t))
            .Where(w => Text.Clean(location) is not { } l || (w.LocationName ?? string.Empty).Contains(l, StringComparison.OrdinalIgnoreCase))
            .Where(w => Text.Matches(search_, w.Code, w.Name, w.LocationName, w.ManagerName, w.WarehouseType))
            .Select(map.Warehouse)
            .ToList();
        return Results.Ok(Paging.Slice(rows, page, pageSize));
    }

    public static async Task<IResult> SummaryAsync(Places places, InventoryActor actor, CancellationToken ct)
    {
        var map = await places.LoadAsync(actor, ct);
        var active = map.Warehouses.Count(w => w.Status != RecordStatuses.Inactive);
        return Results.Ok(new WarehouseSummary(map.Warehouses.Count, active, map.Warehouses.Count - active, map.Stores.Count, map.Bins.Count,
            map.Balances.Sum(b => b.QuantityOnHand), Math.Round(map.Balances.Sum(b => b.QuantityOnHand * b.AverageCost), 2)));
    }

    /// <param name="warehouseId">The warehouse chosen on the Add Store / Add Bin form: lists its stores.</param>
    /// <param name="storeId">The store chosen on the Add Bin form: suggests its next bin code.</param>
    public static async Task<IResult> FormOptionsAsync(string? warehouseId, string? storeId, Places places, InventoryActor actor, CancellationToken ct)
    {
        var map = await places.LoadAsync(actor, ct);
        var warehouse = Text.Clean(warehouseId);
        var store = Text.Clean(storeId) is { } sid ? map.Stores.FirstOrDefault(s => s.Id == sid) : null;
        warehouse ??= store?.WarehouseId;

        return Results.Ok(new WarehouseFormOptions(
            NextCode("WH", map.Warehouses.Select(w => w.Code)),
            NextCode("ST", map.Stores.Select(s => s.Code)),
            store is null ? null : NextBinCode(store, map.Bins.Where(b => b.WarehouseId == store.WarehouseId).ToList()),
            InventoryLists.WarehouseTypes,
            InventoryLists.StoreTypes,
            map.Warehouses.Where(w => w.Status != RecordStatuses.Inactive).Select(w => new Option(w.Id, $"{w.Code} – {w.Name}")).ToList(),
            map.Stores.Where(s => s.Status != RecordStatuses.Inactive && (warehouse is null || s.WarehouseId == warehouse))
                .Select(s => new Option(s.Id, $"{s.Code} – {s.Name}")).ToList(),
            [RecordStatuses.Active, RecordStatuses.Inactive]));
    }

    /// <summary>The Warehouse Details panel: details, stock tiles, and the Stores and Bins tabs.</summary>
    public static async Task<IResult> GetAsync(string id, Places places, InventoryActor actor, CancellationToken ct)
    {
        var map = await places.LoadAsync(actor, ct);
        var warehouse = map.Warehouses.FirstOrDefault(w => w.Id == id);
        if (warehouse is null) return NotFound("Warehouse");
        return Results.Ok(map.Detail(warehouse));
    }

    public static async Task<IResult> CreateAsync(SaveWarehouseRequest request, IWarehouseRepository warehouses, InventoryActor actor, IEventLogger log,
        CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);

        var clientId = actor.ClientFor(request.ClientId);
        var warehouse = new Warehouse { ClientId = clientId, TenantId = actor.TenantId, CreatedBy = actor.UserName, CreatedAt = DateTime.UtcNow };
        request.ApplyTo(warehouse);

        var codes = (await warehouses.FindAsync(Builders<Warehouse>.Filter.Eq(x => x.ClientId, clientId), cancellationToken: ct)).Select(w => w.Code).ToList();
        warehouse.Code = Text.Clean(request.Code)?.ToUpperInvariant() ?? NextCode("WH", codes);
        if (codes.Contains(warehouse.Code, StringComparer.OrdinalIgnoreCase)) return Problem(409, $"Warehouse code {warehouse.Code} is already used.");

        try
        {
            await warehouses.CreateAsync(warehouse, ct);
        }
        catch (MongoWriteException exception) when (IsDuplicateKey(exception))
        {
            return Problem(409, $"Warehouse code {warehouse.Code} is already used.");
        }

        await log.LogAsync("InventoryWarehouse", warehouse.Id, warehouse.Code, EventAction.Created, ct);
        return Results.Created($"{Route}/{warehouse.Id}", WarehouseResponse.From(warehouse));
    }

    public static async Task<IResult> UpdateAsync(
        string id, SaveWarehouseRequest request, IWarehouseRepository warehouses, IInventoryStoreRepository stores, IStorageBinRepository bins,
        IStockBalanceRepository balances, Places places, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);

        var warehouse = await warehouses.GetByIdAsync(id, ct);
        if (!actor.CanSee(warehouse)) return NotFound("Warehouse");

        var oldCode = warehouse!.Code;
        request.ApplyTo(warehouse);
        if (Text.Clean(request.Code) is { } code) warehouse.Code = code.ToUpperInvariant();

        if (oldCode != warehouse.Code)
        {
            // Codes are copied onto balances and ledger entries, so a warehouse with stock history keeps its code.
            if (await balances.CountAsync(Builders<StockBalance>.Filter.Eq(x => x.WarehouseId, id), ct) > 0)
            {
                return Problem(409, $"Warehouse {oldCode} has stock history; its code cannot change.");
            }

            if (await CodeTakenAsync(warehouses, warehouse.ClientId, warehouse.Code, warehouse.Id, ct)) return Problem(409, $"Warehouse code {warehouse.Code} is already used.");
        }

        warehouse.UpdatedBy = actor.UserName;
        warehouse.UpdatedAt = DateTime.UtcNow;
        await warehouses.UpdateAsync(warehouse.Id, warehouse, ct);

        if (oldCode != warehouse.Code)
        {
            foreach (var store in await stores.FindAsync(Builders<InventoryStore>.Filter.Eq(x => x.WarehouseId, id), cancellationToken: ct))
            {
                store.WarehouseCode = warehouse.Code;
                await stores.UpdateAsync(store.Id, store, ct);
            }

            foreach (var bin in await bins.FindAsync(Builders<StorageBin>.Filter.Eq(x => x.WarehouseId, id), cancellationToken: ct))
            {
                bin.WarehouseCode = warehouse.Code;
                await bins.UpdateAsync(bin.Id, bin, ct);
            }
        }

        await log.LogAsync("InventoryWarehouse", warehouse.Id, warehouse.Code, EventAction.Updated, ct);
        var map = await places.LoadAsync(actor, ct);
        return Results.Ok(map.Warehouse(warehouse));
    }

    /// <summary>Active or Inactive, without the form's other fields (a warehouse made automatically has no capacity yet).</summary>
    public static async Task<IResult> SetStatusAsync(string id, WarehouseStatusRequest request, IWarehouseRepository warehouses, Places places, InventoryActor actor,
        IEventLogger log, CancellationToken ct)
    {
        if (!Text.Is(request.Status, RecordStatuses.Active) && !Text.Is(request.Status, RecordStatuses.Inactive))
        {
            return Invalid(new() { ["Status"] = ["Status must be Active or Inactive."] });
        }

        var warehouse = await warehouses.GetByIdAsync(id, ct);
        if (!actor.CanSee(warehouse)) return NotFound("Warehouse");
        warehouse!.Status = RecordStatuses.Of(request.Status);
        warehouse.UpdatedBy = actor.UserName;
        warehouse.UpdatedAt = DateTime.UtcNow;
        await warehouses.UpdateAsync(id, warehouse, ct);
        await log.LogDetailedAsync("InventoryWarehouse", id, warehouse.Code, EventAction.Updated, warehouse.Status, ct);
        return Results.Ok((await places.LoadAsync(actor, ct)).Warehouse(warehouse));
    }

    /// <summary>Deletes a warehouse never used for stock, with its stores and bins; one with stock history is refused (set it Inactive).</summary>
    public static async Task<IResult> DeleteAsync(
        string id, IWarehouseRepository warehouses, IInventoryStoreRepository stores, IStorageBinRepository bins, IStockBalanceRepository balances,
        IStockTransactionRepository transactions, IStockReservationRepository reservations, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var warehouse = await warehouses.GetByIdAsync(id, ct);
        if (!actor.CanSee(warehouse)) return NotFound("Warehouse");

        var used = await balances.CountAsync(Builders<StockBalance>.Filter.Eq(x => x.WarehouseId, id), ct) > 0
                   || await transactions.CountAsync(Builders<StockTransaction>.Filter.Eq(x => x.WarehouseId, id) | Builders<StockTransaction>.Filter.Eq(x => x.ToWarehouseId, id), ct) > 0
                   || await reservations.CountAsync(Builders<StockReservation>.Filter.Eq(x => x.WarehouseId, id), ct) > 0;
        if (used) return Problem(409, $"Warehouse {warehouse!.Code} has stock or stock history and cannot be deleted. Set it Inactive instead.");

        foreach (var bin in await bins.FindAsync(Builders<StorageBin>.Filter.Eq(x => x.WarehouseId, id), cancellationToken: ct)) await bins.DeleteAsync(bin.Id, ct);
        foreach (var store in await stores.FindAsync(Builders<InventoryStore>.Filter.Eq(x => x.WarehouseId, id), cancellationToken: ct)) await stores.DeleteAsync(store.Id, ct);
        await warehouses.DeleteAsync(id, ct);

        await log.LogAsync("InventoryWarehouse", id, warehouse!.Code, EventAction.Deleted, ct);
        return Results.NoContent();
    }

    // ================================================================ hierarchy and capacity

    /// <summary>Location Hierarchy: Warehouse › Store › Bin. A search keeps matching nodes and the branches leading to them.</summary>
    public static async Task<IResult> HierarchyAsync(string? search, string? status, Places places, InventoryActor actor, CancellationToken ct)
    {
        var map = await places.LoadAsync(actor, ct);
        var search_ = Text.Search(search);
        bool Shown(BaseEntity e) => Text.Clean(status) is not { } s || e.Status == RecordStatuses.Of(s);

        var tree = new List<HierarchyNode>();
        foreach (var warehouse in map.Warehouses.Where(Shown))
        {
            var warehouseHit = Text.Matches(search_, warehouse.Code, warehouse.Name);
            var storeNodes = new List<HierarchyNode>();
            foreach (var store in map.Stores.Where(s => s.WarehouseId == warehouse.Id && Shown(s)))
            {
                var storeHit = warehouseHit || Text.Matches(search_, store.Code, store.Name);
                var binNodes = map.Bins.Where(b => b.StoreId == store.Id && Shown(b))
                    .Where(b => storeHit || Text.Matches(search_, b.Code, b.Name))
                    .Select(b => BinNode(map.Bin(b)))
                    .ToList();
                if (storeHit || binNodes.Count > 0) storeNodes.Add(StoreNode(map.Store(store), binNodes));
            }

            // Bins made before stores existed hang straight off the warehouse.
            var looseBins = map.Bins.Where(b => b.WarehouseId == warehouse.Id && b.StoreId is null && Shown(b))
                .Where(b => warehouseHit || Text.Matches(search_, b.Code, b.Name))
                .Select(b => BinNode(map.Bin(b)));
            var children = storeNodes.Concat(looseBins).ToList();
            if (!warehouseHit && children.Count == 0) continue;

            var response = map.Warehouse(warehouse);
            tree.Add(new HierarchyNode("Warehouse", warehouse.Id, warehouse.Code, warehouse.Name, response.Label, response.Status, response.Stock.TotalQuantity,
                response.Utilization, children));
        }

        return Results.Ok(tree);
    }

    /// <summary>Capacity &amp; Utilization: every warehouse, store and bin with how full it is.</summary>
    /// <param name="level">Warehouse, Store or Bin; default all.</param>
    /// <param name="utilization">Full, Near Full, Available, Empty or Not Set.</param>
    public static async Task<IResult> CapacityAsync(string? level, string? warehouseId, string? utilization, Places places, InventoryActor actor, CancellationToken ct)
    {
        var map = await places.LoadAsync(actor, ct);
        var rows = new List<CapacityRow>();
        foreach (var warehouse in map.Warehouses.Where(w => Text.Clean(warehouseId) is not { } id || w.Id == id))
        {
            rows.Add(new CapacityRow("Warehouse", warehouse.Id, warehouse.Code, warehouse.Name, null, map.Warehouse(warehouse).Utilization));
            foreach (var store in map.Stores.Where(s => s.WarehouseId == warehouse.Id))
            {
                rows.Add(new CapacityRow("Store", store.Id, store.Code, store.Name, warehouse.Code, map.Store(store).Utilization));
            }

            foreach (var bin in map.Bins.Where(b => b.WarehouseId == warehouse.Id))
            {
                rows.Add(new CapacityRow("Bin", bin.Id, bin.Code, bin.Name ?? bin.Code, bin.StoreCode ?? warehouse.Code, map.Bin(bin).Utilization));
            }
        }

        var warehouseRows = rows.Where(r => r.Level == "Warehouse").ToList();
        var overall = Utilization.Of(
            warehouseRows.Any(r => r.Utilization.CapacityItems is > 0) ? warehouseRows.Sum(r => r.Utilization.CapacityItems ?? 0) : null,
            warehouseRows.Sum(r => r.Utilization.ItemsStored),
            warehouseRows.Any(r => r.Utilization.CapacityVolume is > 0) ? warehouseRows.Sum(r => r.Utilization.CapacityVolume ?? 0) : null,
            warehouseRows.Sum(r => r.Utilization.OccupiedVolume), map.NearFull);

        var shown = rows.Where(r => Text.Clean(level) is not { } l || Text.Is(r.Level, l))
            .Where(r => Text.Clean(utilization) is not { } u || Text.Is(r.Utilization.Status, u))
            .ToList();
        return Results.Ok(new CapacityReport(overall, shown.Count(r => r.Utilization.Status == "Full"), shown.Count(r => r.Utilization.Status == "Near Full"),
            shown.Count(r => r.Utilization.Status == "Empty"), shown));
    }

    private static HierarchyNode StoreNode(StoreResponse s, IReadOnlyList<HierarchyNode> bins) =>
        new("Store", s.Id, s.Code, s.Name, s.Label, s.Status, s.Utilization.ItemsStored, s.Utilization, bins);

    private static HierarchyNode BinNode(BinResponse b) =>
        new("Bin", b.Id, b.Code, b.Name ?? b.Code, b.Label, b.Status, b.CurrentItemCount, b.Utilization, []);

    // ================================================================ stores

    public static async Task<IResult> ListStoresAsync(
        string? warehouseId, string? search, string? status, string? storeType, int? page, int? pageSize, Places places, InventoryActor actor, CancellationToken ct)
    {
        var map = await places.LoadAsync(actor, ct);
        var search_ = Text.Search(search);
        var rows = map.Stores
            .Where(s => Text.Clean(warehouseId) is not { } w || s.WarehouseId == w)
            .Where(s => Text.Clean(status) is not { } st || s.Status == RecordStatuses.Of(st))
            .Where(s => Text.Clean(storeType) is not { } t || Text.Is(s.StoreType, t))
            .Where(s => Text.Matches(search_, s.Code, s.Name, s.InCharge, s.WarehouseCode))
            .Select(map.Store)
            .ToList();
        return Results.Ok(Paging.Slice(rows, page, pageSize));
    }

    public static async Task<IResult> GetStoreAsync(string id, Places places, InventoryActor actor, CancellationToken ct)
    {
        var map = await places.LoadAsync(actor, ct);
        var store = map.Stores.FirstOrDefault(s => s.Id == id);
        return store is null ? NotFound("Store") : Results.Ok(map.Store(store));
    }

    public static async Task<IResult> CreateStoreAsync(SaveStoreRequest request, IWarehouseRepository warehouses, IInventoryStoreRepository stores, Places places,
        InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);

        var warehouse = await warehouses.GetByIdAsync(request.WarehouseId!.Trim(), ct);
        if (!actor.CanSee(warehouse)) return Problem(400, "Warehouse not found.");
        if (warehouse!.Status == RecordStatuses.Inactive) return Problem(400, $"Warehouse {warehouse.Code} is inactive.");

        var store = new InventoryStore
        {
            WarehouseId = warehouse.Id, WarehouseCode = warehouse.Code, ClientId = warehouse.ClientId, TenantId = warehouse.TenantId,
            CreatedBy = actor.UserName, CreatedAt = DateTime.UtcNow,
        };
        request.ApplyTo(store);

        var codes = (await stores.FindAsync(Builders<InventoryStore>.Filter.Eq(x => x.ClientId, warehouse.ClientId), cancellationToken: ct)).Select(s => s.Code).ToList();
        store.Code = Text.Clean(request.Code)?.ToUpperInvariant() ?? NextCode("ST", codes);
        if (codes.Contains(store.Code, StringComparer.OrdinalIgnoreCase)) return Problem(409, $"Store code {store.Code} is already used.");

        try
        {
            await stores.CreateAsync(store, ct);
        }
        catch (MongoWriteException exception) when (IsDuplicateKey(exception))
        {
            return Problem(409, $"Store code {store.Code} is already used.");
        }

        await log.LogAsync("InventoryStore", store.Id, store.Code, EventAction.Created, ct);
        var map = await places.LoadAsync(actor, ct);
        return Results.Created($"{StoreRoute}/{store.Id}", map.Store(store));
    }

    /// <summary>Edits a store. It can move to another warehouse only while it has no bins.</summary>
    public static async Task<IResult> UpdateStoreAsync(string id, SaveStoreRequest request, IWarehouseRepository warehouses, IInventoryStoreRepository stores,
        IStorageBinRepository bins, Places places, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);

        var store = await stores.GetByIdAsync(id, ct);
        if (!actor.CanSee(store)) return NotFound("Store");

        var storeBins = await bins.FindAsync(Builders<StorageBin>.Filter.Eq(x => x.StoreId, id), cancellationToken: ct);
        if (request.WarehouseId!.Trim() != store!.WarehouseId)
        {
            if (storeBins.Count > 0) return Problem(409, $"Store {store.Code} has {storeBins.Count} bin(s); move or delete them before moving the store to another warehouse.");
            var warehouse = await warehouses.GetByIdAsync(request.WarehouseId.Trim(), ct);
            if (warehouse is null || warehouse.ClientId != store.ClientId) return Problem(400, "Warehouse not found.");
            (store.WarehouseId, store.WarehouseCode) = (warehouse.Id, warehouse.Code);
        }

        var oldCode = store.Code;
        request.ApplyTo(store);
        if (Text.Clean(request.Code) is { } code) store.Code = code.ToUpperInvariant();
        if (oldCode != store.Code)
        {
            var taken = await stores.CountAsync(Builders<InventoryStore>.Filter.Eq(x => x.ClientId, store.ClientId) & Builders<InventoryStore>.Filter.Eq(x => x.Code, store.Code)
                & Builders<InventoryStore>.Filter.Ne(x => x.Id, id), ct);
            if (taken > 0) return Problem(409, $"Store code {store.Code} is already used.");
        }

        store.UpdatedBy = actor.UserName;
        store.UpdatedAt = DateTime.UtcNow;
        await stores.UpdateAsync(store.Id, store, ct);

        foreach (var bin in storeBins.Where(b => b.StoreCode != store.Code))
        {
            bin.StoreCode = store.Code;
            await bins.UpdateAsync(bin.Id, bin, ct);
        }

        await log.LogAsync("InventoryStore", store.Id, store.Code, EventAction.Updated, ct);
        var map = await places.LoadAsync(actor, ct);
        return Results.Ok(map.Store(store));
    }

    public static async Task<IResult> DeleteStoreAsync(string id, IInventoryStoreRepository stores, IStorageBinRepository bins, InventoryActor actor, IEventLogger log,
        CancellationToken ct)
    {
        var store = await stores.GetByIdAsync(id, ct);
        if (!actor.CanSee(store)) return NotFound("Store");

        var binCount = await bins.CountAsync(Builders<StorageBin>.Filter.Eq(x => x.StoreId, id), ct);
        if (binCount > 0) return Problem(409, $"Store {store!.Code} has {binCount} bin(s). Delete or move them first, or set the store Inactive.");

        await stores.DeleteAsync(id, ct);
        await log.LogAsync("InventoryStore", id, store!.Code, EventAction.Deleted, ct);
        return Results.NoContent();
    }

    // ================================================================ bins

    /// <param name="utilization">Full, Near Full, Available, Empty or Not Set.</param>
    public static async Task<IResult> ListBinsAsync(
        string? warehouseId, string? storeId, string? search, string? status, string? utilization, int? page, int? pageSize, Places places, InventoryActor actor,
        CancellationToken ct)
    {
        var map = await places.LoadAsync(actor, ct);
        var search_ = Text.Search(search);
        var rows = map.Bins
            .Where(b => Text.Clean(warehouseId) is not { } w || b.WarehouseId == w)
            .Where(b => Text.Clean(storeId) is not { } s || b.StoreId == s)
            .Where(b => Text.Clean(status) is not { } st || b.Status == RecordStatuses.Of(st))
            .Where(b => Text.Matches(search_, b.Code, b.Name, b.StoreCode, b.WarehouseCode, b.Zone, b.Rack))
            .Select(map.Bin)
            .Where(b => Text.Clean(utilization) is not { } u || Text.Is(b.Utilization.Status, u))
            .ToList();
        return Results.Ok(Paging.Slice(rows, page, pageSize));
    }

    public static async Task<IResult> GetBinAsync(string id, Places places, InventoryActor actor, CancellationToken ct)
    {
        var map = await places.LoadAsync(actor, ct);
        var bin = map.Bins.FirstOrDefault(b => b.Id == id);
        return bin is null ? NotFound("Bin") : Results.Ok(map.Bin(bin));
    }

    public static async Task<IResult> CreateBinAsync(SaveBinRequest request, IWarehouseRepository warehouses, IInventoryStoreRepository stores,
        IStorageBinRepository bins, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);

        var (warehouse, store, problem) = await PlaceAsync(request, warehouses, stores, actor, ct);
        if (problem is not null) return problem;

        var bin = new StorageBin
        {
            WarehouseId = warehouse!.Id, WarehouseCode = warehouse.Code, StoreId = store!.Id, StoreCode = store.Code,
            ClientId = warehouse.ClientId, TenantId = warehouse.TenantId, CreatedBy = actor.UserName, CreatedAt = DateTime.UtcNow,
        };
        request.ApplyTo(bin);

        if (await BinCodeTakenAsync(bins, warehouse.Id, bin.Code, null, ct)) return Problem(409, $"Bin {bin.Code} already exists in {warehouse.Code}.");

        try
        {
            await bins.CreateAsync(bin, ct);
        }
        catch (MongoWriteException exception) when (IsDuplicateKey(exception))
        {
            return Problem(409, $"Bin {bin.Code} already exists in {warehouse.Code}.");
        }

        await log.LogAsync("InventoryBin", bin.Id, $"{warehouse.Code}/{bin.Code}", EventAction.Created, ct);
        return Results.Created($"{BinRoute}/{bin.Id}", BinResponse.From(bin));
    }

    /// <summary>Edits a bin. Once it has stock history its code and warehouse are fixed (both are copied onto stock records); its store can still change.</summary>
    public static async Task<IResult> UpdateBinAsync(string id, SaveBinRequest request, IWarehouseRepository warehouses, IInventoryStoreRepository stores,
        IStorageBinRepository bins, IStockBalanceRepository balances, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);

        var bin = await bins.GetByIdAsync(id, ct);
        if (!actor.CanSee(bin)) return NotFound("Bin");

        var (warehouse, store, problem) = await PlaceAsync(request, warehouses, stores, actor, ct);
        if (problem is not null) return problem;

        var (oldCode, oldWarehouse) = (bin!.Code, bin.WarehouseId);
        request.ApplyTo(bin);
        var rows = await balances.FindAsync(Builders<StockBalance>.Filter.Eq(x => x.BinId, id), cancellationToken: ct);
        if (rows.Count > 0 && oldWarehouse != warehouse!.Id) return Problem(409, $"Bin {oldCode} has stock history; it cannot move to another warehouse.");
        if (rows.Count > 0 && oldCode != bin.Code) return Problem(409, $"Bin {oldCode} has stock history; its code cannot change.");

        (bin.WarehouseId, bin.WarehouseCode, bin.StoreId, bin.StoreCode) = (warehouse!.Id, warehouse.Code, store!.Id, store.Code);
        if ((oldCode != bin.Code || oldWarehouse != bin.WarehouseId) && await BinCodeTakenAsync(bins, bin.WarehouseId, bin.Code, bin.Id, ct))
        {
            return Problem(409, $"Bin {bin.Code} already exists in {warehouse.Code}.");
        }

        bin.UpdatedBy = actor.UserName;
        bin.UpdatedAt = DateTime.UtcNow;
        await bins.UpdateAsync(bin.Id, bin, ct);
        await log.LogAsync("InventoryBin", bin.Id, $"{warehouse.Code}/{bin.Code}", EventAction.Updated, ct);
        return Results.Ok(BinResponse.From(bin, rows.Sum(b => b.QuantityOnHand), rows.Count > 0));
    }

    public static async Task<IResult> DeleteBinAsync(string id, IStorageBinRepository bins, IStockBalanceRepository balances, IStockTransactionRepository transactions,
        InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var bin = await bins.GetByIdAsync(id, ct);
        if (!actor.CanSee(bin)) return NotFound("Bin");

        var used = await balances.CountAsync(Builders<StockBalance>.Filter.Eq(x => x.BinId, id), ct) > 0
                   || await transactions.CountAsync(Builders<StockTransaction>.Filter.Eq(x => x.BinId, id) | Builders<StockTransaction>.Filter.Eq(x => x.ToBinId, id), ct) > 0;
        if (used) return Problem(409, $"Bin {bin!.Code} has stock or stock history and cannot be deleted. Set it Inactive instead.");

        await bins.DeleteAsync(id, ct);
        await log.LogAsync("InventoryBin", id, $"{bin!.WarehouseCode}/{bin.Code}", EventAction.Deleted, ct);
        return Results.NoContent();
    }

    // ================================================================ helpers

    /// <summary>The warehouse and store a bin form names; the store must belong to the warehouse.</summary>
    private static async Task<(Warehouse?, InventoryStore?, IResult?)> PlaceAsync(SaveBinRequest request, IWarehouseRepository warehouses,
        IInventoryStoreRepository stores, InventoryActor actor, CancellationToken ct)
    {
        var warehouse = await warehouses.GetByIdAsync(request.WarehouseId!.Trim(), ct);
        if (!actor.CanSee(warehouse)) return (null, null, Problem(400, "Warehouse not found."));
        var store = await stores.GetByIdAsync(request.StoreId!.Trim(), ct);
        if (store is null || store.WarehouseId != warehouse!.Id) return (null, null, Problem(400, $"Store not found in warehouse {warehouse!.Code}."));
        return (warehouse, store, null);
    }

    /// <summary>The next code in a PREFIX-01 series (WH-04 after WH-03), ignoring codes outside the series.</summary>
    public static string NextCode(string prefix, IEnumerable<string> codes)
    {
        var pattern = new Regex($"^{prefix}-(\\d+)$", RegexOptions.IgnoreCase);
        var max = codes.Select(c => pattern.Match(c)).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value)).DefaultIfEmpty(0).Max();
        return $"{prefix}-{max + 1:D2}";
    }

    /// <summary>
    /// The suggested code for a new bin in <paramref name="store"/>: the store's highest bin code plus one (BIN-A13 →
    /// BIN-A14), else BIN-A{store number}1 (ST-02 → BIN-A21); skips codes already used in the warehouse.
    /// </summary>
    public static string NextBinCode(InventoryStore store, IReadOnlyList<StorageBin> warehouseBins)
    {
        var numbered = warehouseBins.Where(b => b.StoreId == store.Id).Select(b => Regex.Match(b.Code, @"^(.*?)(\d+)$")).Where(m => m.Success)
            .MaxBy(m => long.Parse(m.Groups[2].Value));
        string Make(long n) => numbered is null ? $"BIN-A{n}" : $"{numbered.Groups[1].Value}{n.ToString().PadLeft(numbered.Groups[2].Value.Length, '0')}";

        long next;
        if (numbered is not null) next = long.Parse(numbered.Groups[2].Value) + 1;
        else
        {
            var storeNumber = Regex.Match(store.Code, @"(\d+)$") is { Success: true } m ? int.Parse(m.Groups[1].Value) : 1;
            next = storeNumber * 10 + 1;
        }

        while (warehouseBins.Any(b => Text.Is(b.Code, Make(next)))) next++;
        return Make(next);
    }

    private static async Task<bool> CodeTakenAsync(IWarehouseRepository warehouses, string? clientId, string code, string? exceptId, CancellationToken ct)
    {
        var filter = Builders<Warehouse>.Filter.Eq(x => x.ClientId, clientId) & Builders<Warehouse>.Filter.Eq(x => x.Code, code);
        if (exceptId is not null) filter &= Builders<Warehouse>.Filter.Ne(x => x.Id, exceptId);
        return await warehouses.CountAsync(filter, ct) > 0;
    }

    private static async Task<bool> BinCodeTakenAsync(IStorageBinRepository bins, string warehouseId, string code, string? exceptId, CancellationToken ct)
    {
        var filter = Builders<StorageBin>.Filter.Eq(x => x.WarehouseId, warehouseId) & Builders<StorageBin>.Filter.Eq(x => x.Code, code);
        if (exceptId is not null) filter &= Builders<StorageBin>.Filter.Ne(x => x.Id, exceptId);
        return await bins.CountAsync(filter, ct) > 0;
    }
}
