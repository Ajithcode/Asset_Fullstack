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
/// Inventory › Item Master: the item list (code, name, category, UoM, current stock, status) and the Add / Edit Item
/// form. Current stock is the total on hand in the stock ledger; editing it posts an adjustment.
/// </summary>
public static class ItemMasterEndpoints
{
    public const string Route = "/api/inventory/item-master";
    private const string Entity = "InventoryItem";

    public static RouteGroupBuilder MapItemMasterEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup(Route).WithTags("Inventory · Item Master");

        group.MapGet("", ListAsync).WithName("ListItemMaster");
        group.MapGet("/summary", SummaryAsync).WithName("ItemMasterSummary");
        group.MapGet("/form-options", FormOptionsAsync).WithName("ItemMasterFormOptions");
        group.MapGet("/by-code/{code}", GetByCodeAsync).WithName("GetItemMasterByCode");
        group.MapGet("/{id}", GetAsync).WithName("GetItemMaster");
        group.MapPost("", CreateAsync).WithName("CreateItemMaster");
        group.MapPut("/status", SetStatusAsync).WithName("SetItemMasterStatus");
        group.MapPost("/{id}/documents", AttachDocumentAsync).WithName("AttachItemMasterDocument");
        group.MapDelete("/{id}/documents/{documentId}", RemoveDocumentAsync).WithName("RemoveItemMasterDocument");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateItemMaster");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteItemMaster");

        return group;
    }

    /// <param name="status">Active, Inactive, Low Stock or Out of Stock (the list's status badge).</param>
    /// <param name="sortBy">itemCode, itemName, category, uom, currentStock or createdAt (default: newest first).</param>
    public static async Task<IResult> ListAsync(
        string? search, string? category, string? itemGroup, string? uom, string? status, string? warehouseId, string? sortBy, string? sortDir,
        int? page, int? pageSize,
        IInventoryItemRepository items, IStockBalanceRepository balances, ItemInsights insights, InventoryActor actor, CancellationToken ct)
    {
        var view = await insights.ForAsync(actor, ct);
        var f = Builders<InventoryItem>.Filter;
        var filter = ItemsOf(actor);
        if (Text.Clean(category) is { } c) filter &= f.Regex(x => x.Category, Exact(c));
        if (Text.Clean(itemGroup) is { } g) filter &= Text.Is(g, "None") ? f.Eq(x => x.ItemGroup, null) : f.Regex(x => x.ItemGroup, Exact(g));
        if (Text.Clean(uom) is { } u) filter &= f.Regex(x => x.Uom, Exact(u));

        var stock = await StockByItemAsync(balances, actor, warehouseId, ct);
        var search_ = Text.Search(search);
        var wanted = Text.Clean(status);

        var rows = (await items.FindAsync(filter, cancellationToken: ct))
            .Where(i => Text.Matches(search_, i.ItemCode, i.ItemName, i.Category, i.ItemGroup, i.Brand, i.Model, i.PartNumber, i.Barcode))
            .Where(i => Text.Clean(warehouseId) is null || stock.ContainsKey(i.Id))
            .Select(i => ItemMasterResponse.From(i, stock.GetValueOrDefault(i.Id), view))
            .Where(r => wanted is null || Text.Is(r.DisplayStatus, wanted));

        var descending = Text.Is(sortDir, "desc");
        rows = (Text.Clean(sortBy)?.ToLowerInvariant()) switch
        {
            "itemcode" => descending ? rows.OrderByDescending(r => r.ItemCode) : rows.OrderBy(r => r.ItemCode),
            "itemname" => descending ? rows.OrderByDescending(r => r.ItemName) : rows.OrderBy(r => r.ItemName),
            "category" => descending ? rows.OrderByDescending(r => r.Category) : rows.OrderBy(r => r.Category),
            "uom" => descending ? rows.OrderByDescending(r => r.Uom) : rows.OrderBy(r => r.Uom),
            "currentstock" => descending ? rows.OrderByDescending(r => r.CurrentStock) : rows.OrderBy(r => r.CurrentStock),
            "createdat" when !descending => rows.OrderBy(r => r.CreatedAt),
            _ => rows.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.ItemCode),
        };

        return Results.Ok(Paging.Slice(rows.ToList(), page, pageSize));
    }

    public static async Task<IResult> SummaryAsync(IInventoryItemRepository items, IStockBalanceRepository balances, ItemInsights insights, InventoryActor actor,
        CancellationToken ct)
    {
        var view = await insights.ForAsync(actor, ct);
        var rows = await items.FindAsync(ItemsOf(actor), cancellationToken: ct);
        var stock = await StockByItemAsync(balances, actor, null, ct);
        var statuses = rows.Select(i => ItemDisplayStatuses.Of(i, stock.GetValueOrDefault(i.Id)?.OnHand ?? 0, view.LowOnlyBelow)).ToList();

        return Results.Ok(new ItemMasterSummary(
            rows.Count,
            statuses.Count(s => s == ItemDisplayStatuses.Active),
            statuses.Count(s => s == ItemDisplayStatuses.LowStock),
            statuses.Count(s => s == ItemDisplayStatuses.OutOfStock),
            statuses.Count(s => s == ItemDisplayStatuses.Inactive),
            Math.Round(rows.Sum(i => stock.GetValueOrDefault(i.Id)?.Value ?? 0), 2)));
    }

    public static async Task<IResult> FormOptionsAsync(
        IWarehouseRepository warehouses, ItemMasterLists lists, InventoryNumbers numbers, InventoryActor actor, CancellationToken ct)
    {
        await lists.EnsureDefaultsAsync(actor.ClientId, ct);

        // The dropdowns come from the Categories, Units of Measure, Item Groups and Attributes tabs (active entries).
        var categories = await lists.Categories.FindAsync(actor.Filter<ItemCategory>() & Builders<ItemCategory>.Filter.Ne(x => x.Status, RecordStatuses.Inactive),
            Builders<ItemCategory>.Sort.Ascending(x => x.SortOrder).Ascending(x => x.Name), cancellationToken: ct);
        var units = await lists.Units.FindAsync(actor.Filter<UnitOfMeasure>() & Builders<UnitOfMeasure>.Filter.Ne(x => x.Status, RecordStatuses.Inactive),
            Builders<UnitOfMeasure>.Sort.Ascending(x => x.SortOrder).Ascending(x => x.Code), cancellationToken: ct);
        var groups = await lists.Groups.FindAsync(actor.Filter<ItemGroup>() & Builders<ItemGroup>.Filter.Ne(x => x.Status, RecordStatuses.Inactive),
            Builders<ItemGroup>.Sort.Ascending(x => x.SortOrder).Ascending(x => x.Name), cancellationToken: ct);
        var attributes = await lists.Attributes.FindAsync(actor.Filter<ItemAttributeDefinition>() & Builders<ItemAttributeDefinition>.Filter.Ne(x => x.Status, RecordStatuses.Inactive),
            Builders<ItemAttributeDefinition>.Sort.Ascending(x => x.SortOrder).Ascending(x => x.Name), cancellationToken: ct);

        return Results.Ok(new ItemMasterFormOptions(
            await numbers.PeekItemCodeAsync(actor.ClientId, ct),
            categories.Select(c => c.Name).ToList(),
            groups.Select(g => g.Name).Prepend("None").ToList(),
            units.Select(u => u.Code).ToList(),
            await WarehouseOptionsAsync(warehouses, actor, ct),
            [RecordStatuses.Active, RecordStatuses.Inactive],
            ItemDisplayStatuses.All,
            SaveItemMasterRequest.DefaultLeadTimeDays,
            "INR",
            attributes.Select(a => ItemAttributeResponse.From(a, 0)).ToList()));
    }

    public static async Task<IResult> GetAsync(
        string id, IInventoryItemRepository items, IStockBalanceRepository balances, IStockTransactionRepository transactions, ItemInsights insights,
        InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var item = await items.GetByIdAsync(id, ct);
        if (!Visible(actor, item)) return NotFound("Item");
        await log.LogAsync(Entity, item!.Id, item.ItemCode, EventAction.Viewed, ct);
        return Results.Ok(await DetailAsync(item, balances, transactions, await insights.ForAsync(actor, ct), ct));
    }

    public static async Task<IResult> GetByCodeAsync(
        string code, IInventoryItemRepository items, IStockBalanceRepository balances, IStockTransactionRepository transactions, ItemInsights insights,
        InventoryActor actor, CancellationToken ct)
    {
        var item = await items.FindOneAsync(ItemsOf(actor) & Builders<InventoryItem>.Filter.Eq(x => x.ItemCode, code.Trim().ToUpperInvariant()), ct);
        return item is null ? NotFound("Item") : Results.Ok(await DetailAsync(item, balances, transactions, await insights.ForAsync(actor, ct), ct));
    }

    public static async Task<IResult> CreateAsync(SaveItemMasterRequest request, ItemCatalog catalog, ItemInsights insights, InventoryActor actor, IEventLogger log,
        CancellationToken ct)
    {
        var write = await catalog.CreateAsync(request, actor, null, ct);
        if (write.Problem is not null) return write.Problem;
        await log.LogAsync(Entity, write.Item!.Id, write.Item.ItemCode, EventAction.Created, ct);
        return Results.Created($"{Route}/{write.Item.Id}", ItemMasterResponse.From(write.Item, write.Stock, await insights.ForAsync(actor, ct)));
    }

    public static async Task<IResult> UpdateAsync(string id, SaveItemMasterRequest request, ItemCatalog catalog, ItemInsights insights, InventoryActor actor, IEventLogger log,
        CancellationToken ct)
    {
        var write = await catalog.UpdateAsync(id, request, actor, ct);
        if (write.Problem is not null) return write.Problem;
        await log.LogAsync(Entity, write.Item!.Id, write.Item.ItemCode, EventAction.Updated, ct);
        return Results.Ok(ItemMasterResponse.From(write.Item, write.Stock, await insights.ForAsync(actor, ct)));
    }

    /// <summary>Activates or deactivates items without sending the whole form; all of them or none.</summary>
    public static async Task<IResult> SetStatusAsync(ItemStatusRequest request, IInventoryItemRepository items, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var ids = (request.ItemIds ?? []).Select(Text.Clean).OfType<string>().Distinct().ToList();
        var errors = Text.Errors();
        if (ids.Count is 0 or > 500) errors["ItemIds"] = ["Give 1 to 500 items."];
        if (!Text.Is(request.Status, RecordStatuses.Active) && !Text.Is(request.Status, RecordStatuses.Inactive)) errors["Status"] = ["Status must be Active or Inactive."];
        if (errors.Count > 0) return Invalid(errors);

        var rows = await items.FindAsync(ItemsOf(actor) & Builders<InventoryItem>.Filter.In(x => x.Id, ids), cancellationToken: ct);
        if (rows.Count < ids.Count) return Problem(404, "Some items were not found.", ids.Except(rows.Select(r => r.Id)).ToList());
        var status = RecordStatuses.Of(request.Status);
        foreach (var item in rows.Where(i => i.Status != status))
        {
            item.Status = status;
            item.UpdatedBy = actor.UserName;
            item.UpdatedAt = DateTime.UtcNow;
            await items.UpdateAsync(item.Id, item, ct);
            await log.LogDetailedAsync(Entity, item.Id, item.ItemCode, EventAction.Updated, $"Status: {status}", ct);
        }

        return Results.Ok(new { updated = rows.Count, status });
    }

    /// <summary>Documents tab: attach.</summary>
    public static async Task<IResult> AttachDocumentAsync(string id, ItemDocumentRequest request, IInventoryItemRepository items, InventoryActor actor, IEventLogger log,
        CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);
        var item = await items.GetByIdAsync(id, ct);
        if (!Visible(actor, item)) return NotFound("Item");
        if (item!.Documents.Count >= 100) return Problem(409, $"{item.ItemCode} already has 100 documents.");

        item.Documents.Add(new ItemDocument { Name = request.Name!.Trim(), Type = Text.Clean(request.Type) ?? "Attachment", Url = Text.Clean(request.Url),
            SizeBytes = request.SizeBytes, AddedBy = actor.UserName, AddedAt = DateTime.UtcNow });
        await SaveDocumentsAsync(item, $"Document attached: {request.Name.Trim()}", items, actor, log, ct);
        return Results.Ok(item.Documents);
    }

    public static async Task<IResult> RemoveDocumentAsync(string id, string documentId, IInventoryItemRepository items, InventoryActor actor, IEventLogger log,
        CancellationToken ct)
    {
        var item = await items.GetByIdAsync(id, ct);
        if (!Visible(actor, item)) return NotFound("Item");
        if (item!.Documents.Find(d => d.Id == documentId) is not { } document) return NotFound("Document");
        item.Documents.Remove(document);
        await SaveDocumentsAsync(item, $"Document removed: {document.Name}", items, actor, log, ct);
        return Results.Ok(item.Documents);
    }

    private static async Task SaveDocumentsAsync(InventoryItem item, string change, IInventoryItemRepository items, InventoryActor actor, IEventLogger log,
        CancellationToken ct)
    {
        item.UpdatedBy = actor.UserName;
        item.UpdatedAt = DateTime.UtcNow;
        await items.UpdateAsync(item.Id, item, ct);
        await log.LogDetailedAsync(Entity, item.Id, item.ItemCode, EventAction.Updated, change, ct);
    }

    /// <summary>
    /// Deletes an item. One that still has stock or open reservations is refused; one with only past movements is
    /// archived (hidden, marked Inactive) so the ledger keeps its history; one never used is removed.
    /// </summary>
    public static async Task<IResult> DeleteAsync(string id, ItemCatalog catalog, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var write = await catalog.DeleteAsync(id, actor, ct);
        if (write.Problem is not null) return write.Problem;
        await log.LogAsync(Entity, id, write.Item!.ItemCode, EventAction.Deleted, ct);
        return Results.NoContent();
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>The caller's items that are not deleted.</summary>
    public static FilterDefinition<InventoryItem> ItemsOf(InventoryActor actor) =>
        actor.Filter<InventoryItem>() & Builders<InventoryItem>.Filter.Ne(x => x.IsDeleted, true);

    private static bool Visible(InventoryActor actor, InventoryItem? item) => actor.CanSee(item) && !item!.IsDeleted;

    private static MongoDB.Bson.BsonRegularExpression Exact(string text) =>
        new($"^{System.Text.RegularExpressions.Regex.Escape(text)}$", "i");

    public static async Task<ItemMasterDetailResponse> DetailAsync(InventoryItem item, IStockBalanceRepository balances, IStockTransactionRepository transactions,
        ItemView view, CancellationToken ct)
    {
        var rows = await balances.FindAsync(Builders<StockBalance>.Filter.Eq(x => x.ItemId, item.Id),
            Builders<StockBalance>.Sort.Ascending(x => x.WarehouseCode).Ascending(x => x.BinCode), cancellationToken: ct);
        var recent = await transactions.FindAsync(Builders<StockTransaction>.Filter.Eq(x => x.ItemId, item.Id),
            Builders<StockTransaction>.Sort.Descending(x => x.TransactionDate).Descending(x => x.CreatedAt), limit: 10, cancellationToken: ct);

        var stock = new ItemStock(rows.Sum(b => b.QuantityOnHand), rows.Sum(b => b.QuantityReserved), rows.Sum(b => b.QuantityOnHand * b.AverageCost));
        return new ItemMasterDetailResponse(ItemMasterResponse.From(item, stock, view),
            rows.Where(b => b.QuantityOnHand != 0 || b.QuantityReserved != 0).Select(StockBalanceResponse.From).ToList(),
            recent.Select(t => StockTransactionResponse.From(t)).ToList());
    }
}
