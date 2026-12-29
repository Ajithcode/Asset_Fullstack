using System.Globalization;
using System.Text;
using MongoDB.Driver;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Ledger;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;
using static A360.Inventory.Api.Endpoints.EndpointSupport;

namespace A360.Inventory.Api.Endpoints;

/// <summary>
/// Inventory › Unit Cost: each item's valuation method, unit cost, stock and inventory value; Unit Cost Details
/// (Update Cost), Unit Cost History and Inventory Valuation. See <see cref="UnitCosts"/> for how the cost is worked out.
/// </summary>
public static class UnitCostEndpoints
{
    public const string Root = "/api/inventory/unit-cost";

    public static IEndpointRouteBuilder MapUnitCostEndpoints(this IEndpointRouteBuilder routes)
    {
        var root = routes.MapGroup(Root).WithTags("Inventory · Unit Cost");
        root.MapGet("/", ListAsync).WithName("ListUnitCosts");
        root.MapGet("/summary", SummaryAsync).WithName("UnitCostSummary");
        root.MapGet("/form-options", FormOptionsAsync).WithName("UnitCostFormOptions");
        root.MapGet("/export", ExportAsync).WithName("ExportUnitCosts");
        root.MapPost("/import", (ImportUnitCostsRequest request, UnitCosts costs, InventoryActor actor, CancellationToken ct) => costs.ImportAsync(request, actor, ct))
            .WithName("ImportUnitCosts");
        root.MapGet("/{itemId}", GetAsync).WithName("GetUnitCost");
        root.MapPut("/{itemId}", UpdateAsync).WithName("UpdateUnitCost");
        root.MapDelete("/{itemId}", (string itemId, UnitCosts costs, InventoryActor actor, CancellationToken ct) => costs.RemoveAsync(itemId, actor, ct))
            .WithName("RemoveUnitCost");
        root.MapGet("/{itemId}/history", HistoryAsync).WithName("UnitCostHistory");
        root.MapPost("/{itemId}/history", UpdateAsync).WithName("AddUnitCostEntry");
        root.MapDelete("/{itemId}/history/{entryId}", (string itemId, string entryId, UnitCosts costs, InventoryActor actor, CancellationToken ct) =>
            costs.DeleteEntryAsync(itemId, entryId, actor, ct)).WithName("DeleteUnitCostEntry");
        return routes;
    }

    /// <param name="search">Item code, name or category.</param>
    /// <param name="warehouseId">Only items held in the warehouse, with its stock and value.</param>
    /// <param name="valuationMethod">Weighted Average, FIFO or LIFO.</param>
    public static async Task<IResult> ListAsync(string? search, string? category, string? warehouseId, string? valuationMethod, int? page, int? pageSize,
        UnitCosts costs, InventoryActor actor, CancellationToken ct)
    {
        await costs.ApplyDueAsync(actor, ct);
        return Results.Ok(Paging.Slice(await costs.RowsAsync(actor, search, category, warehouseId, valuationMethod, ct), page, pageSize));
    }

    /// <summary>Inventory Valuation over the listed items: total stock and value, and the share of value by method.</summary>
    public static async Task<IResult> SummaryAsync(string? search, string? category, string? warehouseId, UnitCosts costs, InventoryActor actor,
        CancellationToken ct) =>
        Results.Ok(await costs.SummaryAsync(actor, search, category, warehouseId, ct));

    public static async Task<IResult> FormOptionsAsync(IInventoryItemRepository items, IWarehouseRepository warehouses, InventoryActor actor, CancellationToken ct)
    {
        var categories = (await items.FindAsync(ItemMasterEndpoints.ItemsOf(actor), cancellationToken: ct)).Select(i => i.Category).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList();
        return Results.Ok(new UnitCostFormOptions(ValuationMethods.All, categories, await WarehouseOptionsAsync(warehouses, actor, ct), UnitCostSources.All,
            DateTime.UtcNow.Date));
    }

    /// <summary>Unit Cost Details and Inventory Valuation of one item, with its cost under each method.</summary>
    public static async Task<IResult> GetAsync(string itemId, UnitCosts costs, InventoryActor actor, CancellationToken ct)
    {
        await costs.ApplyDueAsync(actor, ct);
        return await costs.DetailAsync(itemId, actor, ct) is { } detail ? Results.Ok(detail) : NotFound("Item");
    }

    public static Task<IResult> UpdateAsync(string itemId, UpdateUnitCostRequest request, UnitCosts costs, InventoryActor actor, CancellationToken ct) =>
        costs.UpdateAsync(itemId, request, actor, ct);

    public static async Task<IResult> HistoryAsync(string itemId, UnitCosts costs, InventoryActor actor, CancellationToken ct) =>
        await costs.HistoryAsync(itemId, actor, ct) is { } rows ? Results.Ok(rows) : NotFound("Item");

    /// <summary>The list, with the same filters, as CSV.</summary>
    public static async Task<IResult> ExportAsync(string? search, string? category, string? warehouseId, string? valuationMethod, UnitCosts costs,
        InventoryActor actor, CancellationToken ct)
    {
        var rows = await costs.RowsAsync(actor, search, category, warehouseId, valuationMethod, ct);
        var csv = new StringBuilder("Item Code,Item Name,Category,Valuation Method,Unit Cost,Currency,Current Stock,UOM,Inventory Value,Cost Source,Last Cost Update\r\n");
        static string N(double v) => v.ToString(CultureInfo.InvariantCulture);
        foreach (var r in rows)
        {
            csv.AppendJoin(',', new[]
            {
                r.ItemCode, r.ItemName, r.Category, r.ValuationMethod, N(r.UnitCost), r.Currency, N(r.CurrentStock), r.Uom, N(r.InventoryValue), r.CostSource,
                r.LastCostUpdate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            }.Select(CsvCell)).Append("\r\n");
        }

        return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray(), "text/csv",
            $"unit-cost-{DateTime.UtcNow:yyyy-MM-dd}.csv");
    }
}
