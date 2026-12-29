using System.Globalization;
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
/// Inventory › Spare Parts &amp; Consumables: the same items as the Item Master, seen by type (All Items / Spare Parts /
/// Consumables) with part number, reorder level, preferred supplier, unit cost, and a consumption chart per item.
/// Items of other types (tools, raw material …) are not shown here.
/// </summary>
public static class SparePartEndpoints
{
    public const string Route = "/api/inventory/spare-parts";
    private const string Entity = "InventoryItem";
    private static readonly string[] Consumed = [StockTransactionTypes.Issue, StockTransactionTypes.Consumption, StockTransactionTypes.Scrap];

    public static RouteGroupBuilder MapSparePartEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup(Route).WithTags("Inventory · Spare Parts & Consumables");

        group.MapGet("", ListAsync).WithName("ListSpareParts");
        group.MapGet("/summary", SummaryAsync).WithName("SparePartSummary");
        group.MapGet("/form-options", FormOptionsAsync).WithName("SparePartFormOptions");
        group.MapGet("/{id}", GetAsync).WithName("GetSparePart");
        group.MapGet("/purchase-requests", ListPurchaseRequestsAsync).WithName("ListSparePartPurchaseRequests");
        group.MapPost("/purchase-requests", (CreateItemPurchaseRequests request, ReorderLevels svc, InventoryActor actor, CancellationToken ct) =>
            svc.CreateItemRequestsAsync(request, actor, ct)).WithName("CreateSparePartPurchaseRequests");
        group.MapPut("/purchase-requests/{id}/status", (string id, PurchaseRequestStatusRequest request, ReorderLevels svc, InventoryActor actor, CancellationToken ct) =>
            svc.SetRequestStatusAsync(id, request, actor, ct)).WithName("SetSparePartPurchaseRequestStatus");
        group.MapPost("", CreateAsync).WithName("CreateSparePart");
        group.MapPut("/status", ItemMasterEndpoints.SetStatusAsync).WithName("SetSparePartStatus");
        group.MapPost("/{id}/documents", ItemMasterEndpoints.AttachDocumentAsync).WithName("AttachSparePartDocument");
        group.MapDelete("/{id}/documents/{documentId}", ItemMasterEndpoints.RemoveDocumentAsync).WithName("RemoveSparePartDocument");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateSparePart");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteSparePart");

        return group;
    }

    /// <summary>The screen's type for an item, or null when the item is not a spare part / consumable.</summary>
    public static string? TypeOf(InventoryItem item) =>
        item.ItemType is null ? SparePartTypes.Infer(item.Category) : SparePartTypes.Of(item.ItemType);

    /// <param name="type">All (default), Spare Part or Consumable: the screen's tabs and "All Types" filter.</param>
    /// <param name="status">Active, Low Stock, Out of Stock or Inactive.</param>
    /// <param name="sortBy">itemCode, itemName, type, category, currentStock, reorderLevel, unitCost or createdAt (default: newest first).</param>
    public static async Task<IResult> ListAsync(
        string? type, string? search, string? category, string? status, string? supplier, string? sortBy, string? sortDir, int? page, int? pageSize,
        IInventoryItemRepository items, IStockBalanceRepository balances, ItemInsights insights, InventoryActor actor, CancellationToken ct)
    {
        string? wantedType = null;
        if (Text.Clean(type) is { } t && !Text.Is(t, "All") && !Text.Is(t, "All Types") && !Text.Is(t, "All Items"))
        {
            wantedType = SparePartTypes.Of(t);
            if (wantedType is null) return Problem(400, "Type must be All, Spare Part or Consumable.");
        }

        var view = await insights.ForAsync(actor, ct);
        var stock = await StockByItemAsync(balances, actor, null, ct);
        var search_ = Text.Search(search);
        var wanted = Text.Clean(status);

        var rows = (await items.FindAsync(ItemMasterEndpoints.ItemsOf(actor), cancellationToken: ct))
            .Select(i => (Item: i, Type: TypeOf(i)))
            .Where(x => x.Type is not null && (wantedType is null || x.Type == wantedType))
            .Where(x => Text.Clean(category) is not { } c || Text.Is(x.Item.Category, c))
            .Where(x => Text.Clean(supplier) is not { } s || Text.Is(x.Item.PreferredSupplier, s))
            .Where(x => Text.Matches(search_, x.Item.ItemCode, x.Item.ItemName, x.Item.PartNumber))
            .Select(x => SparePartResponse.From(x.Item, x.Type!, stock.GetValueOrDefault(x.Item.Id), view))
            .Where(r => wanted is null || Text.Is(r.DisplayStatus, wanted));

        var descending = Text.Is(sortDir, "desc");
        rows = (Text.Clean(sortBy)?.ToLowerInvariant()) switch
        {
            "itemcode" => descending ? rows.OrderByDescending(r => r.ItemCode) : rows.OrderBy(r => r.ItemCode),
            "itemname" => descending ? rows.OrderByDescending(r => r.ItemName) : rows.OrderBy(r => r.ItemName),
            "type" => descending ? rows.OrderByDescending(r => r.Type) : rows.OrderBy(r => r.Type),
            "category" => descending ? rows.OrderByDescending(r => r.Category) : rows.OrderBy(r => r.Category),
            "currentstock" => descending ? rows.OrderByDescending(r => r.CurrentStock) : rows.OrderBy(r => r.CurrentStock),
            "reorderlevel" => descending ? rows.OrderByDescending(r => r.ReorderLevel) : rows.OrderBy(r => r.ReorderLevel),
            "unitcost" => descending ? rows.OrderByDescending(r => r.UnitCost) : rows.OrderBy(r => r.UnitCost),
            "createdat" when !descending => rows.OrderBy(r => r.CreatedAt),
            _ => rows.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.ItemCode),
        };

        return Results.Ok(Paging.Slice(rows.ToList(), page, pageSize));
    }

    public static async Task<IResult> SummaryAsync(IInventoryItemRepository items, IStockBalanceRepository balances, InventoryActor actor, CancellationToken ct)
    {
        var stock = await StockByItemAsync(balances, actor, null, ct);
        var rows = (await items.FindAsync(ItemMasterEndpoints.ItemsOf(actor), cancellationToken: ct))
            .Select(i => (Item: i, Type: TypeOf(i)))
            .Where(x => x.Type is not null)
            .Select(x => (x.Type, Status: ItemDisplayStatuses.Of(x.Item, stock.GetValueOrDefault(x.Item.Id)?.OnHand ?? 0),
                Value: stock.GetValueOrDefault(x.Item.Id)?.Value ?? 0))
            .ToList();

        return Results.Ok(new SparePartSummary(
            rows.Count,
            rows.Count(r => r.Type == SparePartTypes.SparePart),
            rows.Count(r => r.Type == SparePartTypes.Consumable),
            rows.Count(r => r.Status == ItemDisplayStatuses.LowStock),
            rows.Count(r => r.Status == ItemDisplayStatuses.OutOfStock),
            rows.Count(r => r.Status == ItemDisplayStatuses.Inactive),
            Math.Round(rows.Sum(r => r.Value), 2)));
    }

    public static async Task<IResult> FormOptionsAsync(
        IInventoryItemRepository items, IStockTransactionRepository transactions, IWarehouseRepository warehouses, ItemMasterLists lists, InventoryNumbers numbers,
        InventoryActor actor, CancellationToken ct)
    {
        await lists.EnsureDefaultsAsync(actor.ClientId, ct);
        var categories = await lists.Categories.FindAsync(actor.Filter<ItemCategory>() & Builders<ItemCategory>.Filter.Ne(x => x.Status, RecordStatuses.Inactive),
            Builders<ItemCategory>.Sort.Ascending(x => x.SortOrder).Ascending(x => x.Name), cancellationToken: ct);
        var units = await lists.Units.FindAsync(actor.Filter<UnitOfMeasure>() & Builders<UnitOfMeasure>.Filter.Ne(x => x.Status, RecordStatuses.Inactive),
            Builders<UnitOfMeasure>.Sort.Ascending(x => x.SortOrder).Ascending(x => x.Code), cancellationToken: ct);

        // Suppliers named on items and on goods receipts, until the Supplier submodule exists.
        var itemSuppliers = (await items.FindAsync(ItemMasterEndpoints.ItemsOf(actor), cancellationToken: ct)).Select(i => i.PreferredSupplier);
        var receiptSuppliers = (await transactions.FindAsync(actor.Filter<StockTransaction>()
            & Builders<StockTransaction>.Filter.Eq(x => x.TransactionType, StockTransactionTypes.Receipt), cancellationToken: ct)).Select(x => x.Supplier);
        var suppliers = itemSuppliers.Concat(receiptSuppliers).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList();

        return Results.Ok(new SparePartFormOptions(
            await numbers.PeekSparePartCodeAsync(SparePartTypes.SparePart, actor.ClientId, ct),
            await numbers.PeekSparePartCodeAsync(SparePartTypes.Consumable, actor.ClientId, ct),
            SparePartTypes.All,
            categories.Select(c => c.Name).ToList(),
            units.Select(u => u.Code).ToList(),
            suppliers,
            await WarehouseOptionsAsync(warehouses, actor, ct),
            [RecordStatuses.Active, RecordStatuses.Inactive],
            ItemDisplayStatuses.All,
            SaveItemMasterRequest.DefaultLeadTimeDays,
            "INR"));
    }

    public static async Task<IResult> GetAsync(
        string id, ItemCatalog catalog, IStockBalanceRepository balances, IStockTransactionRepository transactions, ItemInsights insights, InventoryActor actor,
        IEventLogger log, CancellationToken ct)
    {
        var item = await catalog.FindAsync(id, actor, ct);
        if (item is null || TypeOf(item) is not { } type) return NotFound("Item");

        var stock = await catalog.TotalsAsync(id, ct);
        var rows = await balances.FindAsync(Builders<StockBalance>.Filter.Eq(x => x.ItemId, id),
            Builders<StockBalance>.Sort.Ascending(x => x.WarehouseCode).Ascending(x => x.BinCode), cancellationToken: ct);
        var recent = await transactions.FindAsync(Builders<StockTransaction>.Filter.Eq(x => x.ItemId, id),
            Builders<StockTransaction>.Sort.Descending(x => x.TransactionDate).Descending(x => x.CreatedAt), limit: 10, cancellationToken: ct);

        // Consumption chart: the last 6 calendar months, entries that still stand.
        var firstMonth = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-5);
        var used = await transactions.FindAsync(Builders<StockTransaction>.Filter.Eq(x => x.ItemId, id)
            & Builders<StockTransaction>.Filter.In(x => x.TransactionType, Consumed)
            & Builders<StockTransaction>.Filter.Ne(x => x.Status, StockTransactionStatuses.Reversed)
            & Builders<StockTransaction>.Filter.Gte(x => x.TransactionDate, firstMonth), cancellationToken: ct);
        var consumption = Enumerable.Range(0, 6).Select(n => firstMonth.AddMonths(n)).Select(m => new MonthlyConsumption(
                m.ToString("yyyy-MM"), m.ToString("MMM", CultureInfo.InvariantCulture),
                used.Where(x => x.TransactionDate.Year == m.Year && x.TransactionDate.Month == m.Month).Sum(x => x.Quantity)))
            .ToList();

        var average = Math.Round(consumption.Average(c => c.Quantity), 2);
        double? daysOfCover = average > 0 ? Math.Round(stock.Available / (average / 30.0), 1) : null;

        await log.LogAsync(Entity, item.Id, item.ItemCode, EventAction.Viewed, ct);
        return Results.Ok(new SparePartDetailResponse(
            SparePartResponse.From(item, type, stock, await insights.ForAsync(actor, ct)),
            consumption,
            average,
            daysOfCover,
            Reorder(item, stock),
            rows.Where(b => b.QuantityOnHand != 0 || b.QuantityReserved != 0).Select(StockBalanceResponse.From).ToList(),
            recent.Select(t => StockTransactionResponse.From(t)).ToList()));
    }

    public static async Task<IResult> CreateAsync(SaveSparePartRequest request, ItemCatalog catalog, InventoryNumbers numbers, ItemInsights insights, InventoryActor actor,
        IEventLogger log,
        CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);

        var type = request.CanonicalType!;
        var write = await catalog.CreateAsync(request.ToItemRequest(null), actor, (clientId, token) => numbers.SparePartCodeAsync(type, clientId, token), ct);
        if (write.Problem is not null) return write.Problem;

        await log.LogAsync(Entity, write.Item!.Id, write.Item.ItemCode, EventAction.Created, ct);
        return Results.Created($"{Route}/{write.Item.Id}", SparePartResponse.From(write.Item, type, write.Stock, await insights.ForAsync(actor, ct)));
    }

    public static async Task<IResult> UpdateAsync(string id, SaveSparePartRequest request, ItemCatalog catalog, ItemInsights insights, InventoryActor actor, IEventLogger log,
        CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);

        var existing = await catalog.FindAsync(id, actor, ct);
        if (existing is null || TypeOf(existing) is null) return NotFound("Item");

        var write = await catalog.UpdateAsync(id, request.ToItemRequest(existing), actor, ct, item => TypeOf(item) is not null);
        if (write.Problem is not null) return write.Problem;

        await log.LogAsync(Entity, write.Item!.Id, write.Item.ItemCode, EventAction.Updated, ct);
        return Results.Ok(SparePartResponse.From(write.Item, request.CanonicalType!, write.Stock, await insights.ForAsync(actor, ct)));
    }

    /// <summary>Purchase Requests: every requested line, newest first. Cancelled ones only when asked for.</summary>
    /// <param name="status">Pending, Approved, Ordered, Received or Cancelled.</param>
    public static async Task<IResult> ListPurchaseRequestsAsync(string? itemId, string? status, int? page, int? pageSize, IPurchaseRequestRepository requests,
        InventoryActor actor, CancellationToken ct)
    {
        var filter = actor.Filter<InventoryPurchaseRequest>();
        if (Text.Clean(status) is { } s && !Text.Is(s, "All"))
        {
            if (PurchaseRequestStatuses.Of(s) is not { } wanted) return Problem(400, $"Status must be Pending or one of: {string.Join(", ", PurchaseRequestStatuses.All)}.");
            filter &= Builders<InventoryPurchaseRequest>.Filter.Eq(x => x.RequestStatus, wanted);
        }
        else
        {
            filter &= Builders<InventoryPurchaseRequest>.Filter.Ne(x => x.RequestStatus, PurchaseRequestStatuses.Cancelled);
        }

        var rows = (await requests.FindAsync(filter, Builders<InventoryPurchaseRequest>.Sort.Descending(x => x.CreatedAt), cancellationToken: ct))
            .SelectMany(ItemPurchaseRequestRow.From)
            .Where(r => Text.Clean(itemId) is not { } id || r.ItemId == id)
            .ToList();
        return Results.Ok(Paging.Slice(rows, page, pageSize));
    }

    public static async Task<IResult> DeleteAsync(string id, ItemCatalog catalog, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var write = await catalog.DeleteAsync(id, actor, ct, item => TypeOf(item) is not null);
        if (write.Problem is not null) return write.Problem;
        await log.LogAsync(Entity, id, write.Item!.ItemCode, EventAction.Deleted, ct);
        return Results.NoContent();
    }
}
