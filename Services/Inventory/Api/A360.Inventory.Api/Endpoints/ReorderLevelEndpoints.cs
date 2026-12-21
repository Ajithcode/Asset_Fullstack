using System.Globalization;
using System.Text;
using MongoDB.Driver;
using A360.Domain.Entities;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Ledger;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;
using static A360.Inventory.Api.Endpoints.EndpointSupport;

namespace A360.Inventory.Api.Endpoints;

/// <summary>
/// Inventory › Minimum / Reorder Level: per item and warehouse minimum, reorder and maximum levels, their status
/// against stock, reorder suggestions, purchase requests, Stock vs Reorder Level chart, import / export and settings.
/// </summary>
public static class ReorderLevelEndpoints
{
    public const string Root = "/api/inventory/minimum-reorder-level";

    public static IEndpointRouteBuilder MapReorderLevelEndpoints(this IEndpointRouteBuilder routes)
    {
        var root = routes.MapGroup(Root).WithTags("Inventory · Minimum / Reorder Level");
        root.MapGet("/", ListAsync).WithName("ListReorderLevels");
        root.MapGet("/summary", SummaryAsync).WithName("ReorderLevelSummary");
        root.MapGet("/form-options", FormOptionsAsync).WithName("ReorderLevelFormOptions");
        root.MapGet("/suggestions", SuggestionsAsync).WithName("ReorderSuggestions");
        root.MapGet("/chart", ChartAsync).WithName("StockVsReorderLevel");
        root.MapGet("/export", ExportAsync).WithName("ExportReorderLevels");
        root.MapPost("/import", ImportAsync).WithName("ImportReorderLevels");
        root.MapGet("/settings", async (ReorderLevels svc, InventoryActor actor, CancellationToken ct) =>
            Results.Ok(ReorderSettingsResponse.From(await svc.SettingsAsync(actor, ct)))).WithName("GetReorderSettings");
        root.MapPut("/settings", (ReorderSettingsRequest request, ReorderLevels svc, InventoryActor actor, CancellationToken ct) =>
            svc.SaveSettingsAsync(request, actor, ct)).WithName("SaveReorderSettings");

        root.MapGet("/purchase-requests", ListRequestsAsync).WithName("ListReorderPurchaseRequests");
        root.MapGet("/purchase-requests/{id}", GetRequestAsync).WithName("GetReorderPurchaseRequest");
        root.MapPost("/purchase-requests", (CreatePurchaseRequest request, ReorderLevels svc, InventoryActor actor, CancellationToken ct) =>
            svc.CreateRequestAsync(request, actor, ct)).WithName("CreateReorderPurchaseRequest");
        root.MapPut("/purchase-requests/{id}/status", (string id, PurchaseRequestStatusRequest request, ReorderLevels svc, InventoryActor actor, CancellationToken ct) =>
            svc.SetRequestStatusAsync(id, request, actor, ct)).WithName("SetReorderPurchaseRequestStatus");
        root.MapDelete("/purchase-requests/{id}", (string id, ReorderLevels svc, InventoryActor actor, CancellationToken ct) =>
            svc.DeleteRequestAsync(id, actor, ct)).WithName("DeleteReorderPurchaseRequest");

        root.MapGet("/{id}", GetAsync).WithName("GetReorderLevel");
        root.MapPost("/", CreateAsync).WithName("SetReorderLevel");
        root.MapPut("/{id}", UpdateAsync).WithName("UpdateReorderLevel");
        root.MapDelete("/{id}", (string id, ReorderLevels svc, InventoryActor actor, CancellationToken ct) => svc.DeleteAsync(id, actor, ct)).WithName("DeleteReorderLevel");
        return routes;
    }

    /// <param name="status">Below Minimum, At Reorder Level, Adequate or Overstock.</param>
    /// <param name="pageSize">Defaults to the Settings' rows per page.</param>
    public static async Task<IResult> ListAsync(string? search, string? warehouseId, string? status, string? category, string? itemId, int? page, int? pageSize,
        ReorderLevels svc, InventoryActor actor, CancellationToken ct)
    {
        var rows = await FilteredAsync(svc, actor, search, warehouseId, status, category, itemId, ct);
        return Results.Ok(Paging.Slice(rows, page, pageSize ?? (await svc.SettingsAsync(actor, ct)).RowsPerPage));
    }

    public static async Task<IResult> GetAsync(string id, ReorderLevels svc, InventoryActor actor, CancellationToken ct) =>
        (await svc.ViewsAsync(actor, null, null, ct, id)).SingleOrDefault() is { } row ? Results.Ok(row) : NotFound("Reorder level");

    /// <summary>Set Reorder Level: adds the row (201), or updates the item's row in that warehouse (200).</summary>
    public static async Task<IResult> CreateAsync(SaveReorderLevelRequest request, ReorderLevels svc, InventoryActor actor, CancellationToken ct)
    {
        var (row, created, error) = await svc.UpsertAsync(request, null, actor, ct);
        if (error is not null) return error;
        var view = (await svc.ViewsAsync(actor, null, null, ct, row!.Id)).Single();
        return created ? Results.Created($"{Root}/{row.Id}", view) : Results.Ok(view);
    }

    public static async Task<IResult> UpdateAsync(string id, SaveReorderLevelRequest request, ReorderLevels svc, InventoryActor actor, CancellationToken ct)
    {
        var (row, _, error) = await svc.UpsertAsync(request, id, actor, ct);
        return error ?? Results.Ok((await svc.ViewsAsync(actor, null, null, ct, row!.Id)).Single());
    }

    public static async Task<IResult> SummaryAsync(string? warehouseId, ReorderLevels svc, InventoryActor actor, CancellationToken ct)
    {
        var rows = await svc.ViewsAsync(actor, warehouseId, null, ct);
        var due = rows.Where(r => r.SuggestedQty > 0 && r.OpenRequestId is null).ToList();
        return Results.Ok(new ReorderSummary(rows.Count, rows.Count(r => r.Status == ReorderStatuses.BelowMinimum), rows.Count(r => r.Status == ReorderStatuses.AtReorderLevel),
            rows.Count(r => r.Status == ReorderStatuses.Adequate), rows.Count(r => r.Status == ReorderStatuses.Overstock), due.Count,
            rows.Count(r => r.OpenRequestId is not null), Math.Round(due.Sum(r => r.SuggestedQty * r.UnitCost), 2)));
    }

    /// <summary>Reorder Suggestions: rows at or below their reorder level, Below Minimum first. Rows already requested only with includeRequested.</summary>
    public static async Task<IResult> SuggestionsAsync(string? warehouseId, bool? includeRequested, ReorderLevels svc, InventoryActor actor, CancellationToken ct)
    {
        var rows = (await svc.ViewsAsync(actor, warehouseId, null, ct))
            .Where(r => r.SuggestedQty > 0 && (includeRequested == true || r.OpenRequestId is null))
            .OrderBy(r => r.Status == ReorderStatuses.BelowMinimum ? 0 : 1).ThenBy(r => r.CurrentStock - r.MinimumLevel).ThenBy(r => r.ItemCode)
            .Select(r => new ReorderSuggestionRow(r.Id, r.ItemCode, r.ItemName, r.Location, r.CurrentStock, r.MinimumLevel, r.ReorderLevel, r.SuggestedQty, r.ReorderMethod,
                r.Status, r.Status == ReorderStatuses.BelowMinimum ? "High" : "Medium", r.UnitCost, Math.Round(r.SuggestedQty * r.UnitCost, 2), r.PreferredSupplier,
                r.LeadTimeDays, r.OpenRequestNumber))
            .ToList();
        return Results.Ok(rows);
    }

    /// <summary>Stock vs Reorder Level: the rows on the list's page (same filters), or one item's warehouses.</summary>
    public static async Task<IResult> ChartAsync(string? search, string? warehouseId, string? status, string? category, string? itemId, int? page, int? pageSize,
        ReorderLevels svc, InventoryActor actor, CancellationToken ct)
    {
        var rows = await FilteredAsync(svc, actor, search, warehouseId, status, category, itemId, ct);
        var slice = Paging.Slice(rows, page, pageSize ?? (await svc.SettingsAsync(actor, ct)).RowsPerPage);
        return Results.Ok(slice.Items.Select(r => new ReorderChartPoint(r.Id, r.ItemCode, r.Location, r.CurrentStock, r.ReorderLevel, r.MinimumLevel, r.MaximumLevel,
            r.Status)).ToList());
    }

    /// <param name="itemId">Item picked: its own levels and stock in <paramref name="warehouseId"/>, and its existing row there (the form will update it).</param>
    public static async Task<IResult> FormOptionsAsync(string? itemId, string? warehouseId, ReorderLevels svc, IInventoryItemRepository items,
        IWarehouseRepository warehouses, IStorageBinRepository bins, IStockBalanceRepository balances, InventoryActor actor, CancellationToken ct)
    {
        var s = await svc.SettingsAsync(actor, ct);
        var itemRows = await items.FindAsync(ItemMasterEndpoints.ItemsOf(actor), Builders<InventoryItem>.Sort.Ascending(x => x.ItemCode), cancellationToken: ct);
        var binRows = Text.Clean(warehouseId) is { } w
            ? await bins.FindAsync(actor.Filter<StorageBin>() & Builders<StorageBin>.Filter.Eq(x => x.WarehouseId, w)
                & Builders<StorageBin>.Filter.Ne(x => x.Status, RecordStatuses.Inactive), Builders<StorageBin>.Sort.Ascending(x => x.Code), cancellationToken: ct)
            : [];

        ReorderLevelResponse? existing = null;
        ReorderItemDefaults? defaults = null;
        if (itemRows.FirstOrDefault(i => i.Id == Text.Clean(itemId)) is { } item)
        {
            if (Text.Clean(warehouseId) is { } wid)
            {
                existing = (await svc.ViewsAsync(actor, wid, item.Id, ct)).SingleOrDefault();
                var here = await balances.FindAsync(Builders<StockBalance>.Filter.Eq(x => x.ItemId, item.Id) & Builders<StockBalance>.Filter.Eq(x => x.WarehouseId, wid),
                    cancellationToken: ct);
                defaults = new ReorderItemDefaults(item.ItemCode, item.ItemName, item.Uom, here.Sum(b => b.QuantityOnHand), here.Count > 0, item.MinimumStock,
                    item.ReorderLevel, item.MaximumStock > 0 ? item.MaximumStock : null, item.ReorderQuantity, item.LeadTimeDays ?? s.DefaultLeadTimeDays,
                    here.Where(b => b.BinId != "").OrderByDescending(b => b.QuantityOnHand).FirstOrDefault()?.BinId);
            }
        }

        return Results.Ok(new ReorderFormOptions(
            itemRows.Select(i => new Option(i.Id, $"{i.ItemCode} – {i.ItemName}")).ToList(),
            await WarehouseOptionsAsync(warehouses, actor, ct),
            binRows.Select(b => new Option(b.Id, b.Code)).ToList(),
            ReorderMethods.All,
            ReorderStatuses.All,
            itemRows.Select(i => i.Category).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList(),
            s.DefaultLeadTimeDays,
            s.DefaultReorderMethod,
            existing,
            defaults));
    }

    public static async Task<IResult> ImportAsync(ImportReorderLevelsRequest request, ReorderLevels svc, InventoryActor actor, CancellationToken ct)
    {
        if (request.Rows is not { Count: > 0 } && Text.Clean(request.Csv) is null) return Invalid(new() { ["Rows"] = ["Give rows or CSV text to import."] });
        if ((request.Rows?.Count ?? 0) + (request.Csv?.Count(c => c == '\n') ?? 0) > 5000) return Problem(400, "At most 5000 rows are imported at once.");
        return Results.Ok(await svc.ImportAsync(request, actor, ct));
    }

    /// <summary>Export: the list, with the same filters, as CSV (re-importable).</summary>
    public static async Task<IResult> ExportAsync(string? search, string? warehouseId, string? status, string? category, string? itemId, ReorderLevels svc,
        InventoryActor actor, CancellationToken ct)
    {
        var rows = await FilteredAsync(svc, actor, search, warehouseId, status, category, itemId, ct);
        var csv = new StringBuilder("Item Code,Item Name,Category,Warehouse,Bin,Current Stock,Minimum Level,Reorder Level,Maximum Level,Reorder Quantity,Lead Time,Reorder Method,Status,Suggested Qty\r\n");
        static string N(double? v) => v?.ToString(CultureInfo.InvariantCulture) ?? "";
        foreach (var r in rows)
        {
            csv.AppendJoin(',', new[]
            {
                r.ItemCode, r.ItemName, r.Category, r.WarehouseCode, r.BinCode, N(r.CurrentStock), N(r.MinimumLevel), N(r.ReorderLevel), N(r.MaximumLevel),
                N(r.ReorderQuantity), r.LeadTimeDays.ToString(CultureInfo.InvariantCulture), r.ReorderMethod, r.Status, N(r.SuggestedQty),
            }.Select(Cell)).Append("\r\n");
        }

        return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray(), "text/csv",
            $"reorder-levels-{DateTime.UtcNow:yyyy-MM-dd}.csv");
    }

    public static async Task<IResult> ListRequestsAsync(string? status, int? page, int? pageSize, IPurchaseRequestRepository requests, InventoryActor actor,
        CancellationToken ct)
    {
        var filter = actor.Filter<InventoryPurchaseRequest>();
        if (Text.Clean(status) is { } s && !Text.Is(s, "All")) filter &= Builders<InventoryPurchaseRequest>.Filter.Eq(x => x.RequestStatus, s);
        var rows = await requests.FindAsync(filter, Builders<InventoryPurchaseRequest>.Sort.Descending(x => x.CreatedAt), cancellationToken: ct);
        return Results.Ok(Paging.Slice(rows.Select(PurchaseRequestResponse.From).ToList(), page, pageSize));
    }

    public static async Task<IResult> GetRequestAsync(string id, IPurchaseRequestRepository requests, InventoryActor actor, CancellationToken ct)
    {
        var pr = await requests.GetByIdAsync(id, ct);
        return actor.CanSee(pr) ? Results.Ok(PurchaseRequestResponse.From(pr!)) : NotFound("Purchase request");
    }

    private static async Task<List<ReorderLevelResponse>> FilteredAsync(ReorderLevels svc, InventoryActor actor, string? search, string? warehouseId, string? status,
        string? category, string? itemId, CancellationToken ct)
    {
        var pattern = Text.Search(search);
        return (await svc.ViewsAsync(actor, warehouseId, itemId, ct))
            .Where(r => Text.Matches(pattern, r.ItemCode, r.ItemName, r.Specification, r.Category, r.Location))
            .Where(r => Text.Clean(status) is not { } s || Text.Is(s, "All") || Text.Is(r.Status, s))
            .Where(r => Text.Clean(category) is not { } c || Text.Is(c, "All") || Text.Is(r.Category, c))
            .ToList();
    }

    private static string Cell(string? value)
    {
        if (value is null) return string.Empty;
        var formula = value.Length > 0 && value[0] is '=' or '+' or '-' or '@' && !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
        return formula || value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? $"\"{(formula ? "'" : "")}{value.Replace("\"", "\"\"")}\"" : value;
    }
}
