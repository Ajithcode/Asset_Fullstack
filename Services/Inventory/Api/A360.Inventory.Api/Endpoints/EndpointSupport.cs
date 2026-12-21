using MongoDB.Driver;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Ledger;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;

namespace A360.Inventory.Api.Endpoints;

internal static class EndpointSupport
{
    public const string Module = InventoryNumbers.Module;

    public static IResult Problem(int status, string message, object? detail = null) =>
        Results.Json(detail is null ? new { message } : new { message, detail }, statusCode: status);

    public static IResult Invalid(Dictionary<string, string[]> errors) => Results.ValidationProblem(errors);

    public static IResult NotFound(string what) => Problem(404, $"{what} not found.");

    public static IResult Map<T, TResponse>(LedgerResult<T> result, Func<T, bool, TResponse> map, string location)
    {
        if (!result.Ok) return Problem(result.StatusCode, result.Error ?? "Request refused.", result.Detail);
        var body = map(result.Value!, result.Duplicate);
        return result.StatusCode == 201 ? Results.Created(location, body) : Results.Ok(body);
    }

    public static bool IsDuplicateKey(MongoWriteException exception) => exception.WriteError?.Category == ServerErrorCategory.DuplicateKey;

    /// <summary>Stock totals per item (on hand, reserved, value) over the caller's balances, optionally one warehouse.</summary>
    public static async Task<Dictionary<string, ItemStock>> StockByItemAsync(IStockBalanceRepository balances, InventoryActor actor, string? warehouseId,
        CancellationToken ct)
    {
        var filter = actor.Filter<StockBalance>();
        if (Text.Clean(warehouseId) is { } wid) filter &= Builders<StockBalance>.Filter.Eq(x => x.WarehouseId, wid);
        var rows = await balances.FindAsync(filter, cancellationToken: ct);
        return rows.GroupBy(b => b.ItemId).ToDictionary(
            g => g.Key,
            g => new ItemStock(g.Sum(b => b.QuantityOnHand), g.Sum(b => b.QuantityReserved), g.Sum(b => b.QuantityOnHand * b.AverageCost)));
    }

    public static async Task<List<Option>> WarehouseOptionsAsync(IWarehouseRepository warehouses, InventoryActor actor, CancellationToken ct)
    {
        var rows = await warehouses.FindAsync(actor.Filter<Warehouse>() & Builders<Warehouse>.Filter.Ne(x => x.Status, RecordStatuses.Inactive),
            Builders<Warehouse>.Sort.Ascending(x => x.Code), cancellationToken: ct);
        return rows.Select(w => new Option(w.Id, $"{w.Code} – {w.Name}")).ToList();
    }

    public static ReorderSuggestion? Reorder(InventoryItem item, ItemStock stock)
    {
        var level = StockLevels.Of(item, stock.OnHand);
        if (level is not (StockLevels.LowStock or StockLevels.OutOfStock)) return null;

        // Order up to the maximum when one is set; else the reorder quantity; else back above the reorder level.
        var target = item.MaximumStock > 0 ? item.MaximumStock : Math.Max(item.ReorderLevel, item.MinimumStock) + item.ReorderQuantity;
        var suggested = Math.Max(item.ReorderQuantity, target - stock.Available);
        if (suggested <= 0) suggested = Math.Max(1, Math.Max(item.ReorderLevel, item.MinimumStock) - stock.Available + 1);

        return new ReorderSuggestion(item.Id, item.ItemCode, item.ItemName, item.Uom, item.Category, item.IsCritical, stock.OnHand, stock.Reserved, stock.Available,
            item.ReorderLevel, item.MinimumStock, item.MaximumStock, Math.Ceiling(suggested), Math.Round(Math.Ceiling(suggested) * item.UnitCost, 2),
            item.PreferredSupplier, item.LeadTimeDays, level);
    }

    /// <summary>The warehouse, and the bin by id or by code within it.</summary>
    public static async Task<(Warehouse?, StorageBin?, IResult?)> WarehouseBinAsync(string warehouseId, string binId, string? clientId, IWarehouseRepository warehouses,
        IStorageBinRepository bins, CancellationToken ct)
    {
        var warehouse = await warehouses.GetByIdAsync(warehouseId.Trim(), ct);
        if (warehouse is null || warehouse.ClientId != clientId) return (null, null, Problem(400, "Warehouse not found."));

        var key = binId.Trim();
        var bin = MongoDB.Bson.ObjectId.TryParse(key, out _) ? await bins.GetByIdAsync(key, ct) : null;
        if (bin is null || bin.WarehouseId != warehouse.Id)
        {
            bin = await bins.FindOneAsync(Builders<StorageBin>.Filter.Eq(x => x.WarehouseId, warehouse.Id)
                & Builders<StorageBin>.Filter.Regex(x => x.Code, new MongoDB.Bson.BsonRegularExpression($"^{System.Text.RegularExpressions.Regex.Escape(key)}$", "i")), ct);
        }

        return bin is null ? (null, null, Problem(400, $"Bin {key} not found in {warehouse.Code}.")) : (warehouse, bin, null);
    }

    /// <summary>A CSV cell: quoted when needed; text a spreadsheet would run as a formula (=, +, -, @) gets an apostrophe.</summary>
    public static string CsvCell(string? value)
    {
        if (value is null) return string.Empty;
        var formula = value.Length > 0 && value[0] is '=' or '+' or '-' or '@'
            && !double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _);
        return formula || value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? $"\"{(formula ? "'" : "")}{value.Replace("\"", "\"\"")}\"" : value;
    }
}
