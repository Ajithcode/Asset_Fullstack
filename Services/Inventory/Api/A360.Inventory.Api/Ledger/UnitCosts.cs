using MongoDB.Driver;
using A360.Domain.Entities;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;
using A360.Repository.Activity;
using static A360.Inventory.Api.Endpoints.EndpointSupport;

namespace A360.Inventory.Api.Ledger;

/// <summary>
/// Unit Cost: an item's cost under its valuation method, worked out from the stock ledger, and costs set by hand.
/// <list type="bullet">
/// <item>Weighted Average: the ledger's moving average cost of the stock on hand.</item>
/// <item>FIFO: stock on hand is valued at the newest receipts (the oldest were issued first).</item>
/// <item>LIFO: stock on hand is valued at the oldest receipts (the newest were issued first).</item>
/// </list>
/// The cost in use is the latest Manual Update, unless a receipt came in after its effective day; then it is the
/// method's cost. With neither, it is the Item Master cost. Manual updates also set the Item Master unit cost, which
/// other screens use for estimates. The ledger's own stock value is not changed.
/// </summary>
public sealed class UnitCosts(
    IInventoryItemRepository items,
    IUnitCostEntryRepository history,
    IStockBalanceRepository balances,
    IStockTransactionRepository transactions,
    IEventLogger log)
{
    private static readonly string[] Inbound = [StockTransactionTypes.Receipt, StockTransactionTypes.Return, StockTransactionTypes.AdjustmentIn];

    /// <summary>Everything the costing needs for a set of items, read once.</summary>
    private sealed record Book(Dictionary<string, List<StockBalance>> Stock, Dictionary<string, List<StockTransaction>> Layers,
        Dictionary<string, List<UnitCostEntry>> Entries);

    private async Task<Book> ReadAsync(IReadOnlyCollection<string> itemIds, CancellationToken ct)
    {
        var stock = (await balances.FindAsync(Builders<StockBalance>.Filter.In(x => x.ItemId, itemIds), cancellationToken: ct))
            .GroupBy(b => b.ItemId).ToDictionary(g => g.Key, g => g.ToList());
        var layers = (await transactions.FindAsync(Builders<StockTransaction>.Filter.In(x => x.ItemId, itemIds)
                & Builders<StockTransaction>.Filter.In(x => x.TransactionType, Inbound) & Builders<StockTransaction>.Filter.Ne(x => x.Status, StockTransactionStatuses.Reversed),
                Builders<StockTransaction>.Sort.Ascending(x => x.TransactionDate), cancellationToken: ct))
            .GroupBy(t => t.ItemId).ToDictionary(g => g.Key, g => g.ToList());
        var entries = (await history.FindAsync(Builders<UnitCostEntry>.Filter.In(x => x.ItemId, itemIds),
                Builders<UnitCostEntry>.Sort.Descending(x => x.EffectiveDate).Descending(x => x.CreatedAt), cancellationToken: ct))
            .GroupBy(e => e.ItemId).ToDictionary(g => g.Key, g => g.ToList());
        return new Book(stock, layers, entries);
    }

    // ================================================================ costing

    /// <summary>The unit cost of the stock on hand under <paramref name="method"/>; null when nothing is on hand.</summary>
    public static double? MethodCost(string method, IReadOnlyList<StockBalance> stock, IReadOnlyList<StockTransaction> layers)
    {
        var onHand = stock.Sum(b => b.QuantityOnHand);
        if (onHand <= 1e-9) return null;
        if (method == ValuationMethods.WeightedAverage) return Math.Round(stock.Sum(b => b.QuantityOnHand * b.AverageCost) / onHand, 4);

        // Value what is left from the newest layers (FIFO) or the oldest (LIFO).
        var ordered = method == ValuationMethods.Fifo ? layers.OrderByDescending(t => t.TransactionDate) : layers.OrderBy(t => t.TransactionDate);
        double left = onHand, value = 0;
        foreach (var layer in ordered)
        {
            var take = Math.Min(left, layer.Quantity);
            value += take * layer.UnitCost;
            left -= take;
            if (left <= 1e-9) break;
        }

        // Stock with no receipt behind it (opening balances) is valued at the ledger's average.
        if (left > 1e-9) value += left * (stock.Sum(b => b.QuantityOnHand * b.AverageCost) / onHand);
        return Math.Round(value / onHand, 4);
    }

    private static (double Cost, string Source, DateTime? At, string? AtSource) Current(InventoryItem item, Book book, DateTime today)
    {
        var stock = book.Stock.GetValueOrDefault(item.Id) ?? [];
        var layers = book.Layers.GetValueOrDefault(item.Id) ?? [];
        var manual = (book.Entries.GetValueOrDefault(item.Id) ?? []).FirstOrDefault(e => e.EffectiveDate.Date <= today);
        var lastReceipt = layers.LastOrDefault();
        var method = ValuationMethods.Of(item);
        var methodCost = MethodCost(method, stock, layers);

        if (manual is not null && (methodCost is null || lastReceipt is null || manual.EffectiveDate.Date >= lastReceipt.TransactionDate.Date))
        {
            return (manual.UnitCost, UnitCostSources.Entered.Contains(manual.Source) ? manual.Source : UnitCostSources.Manual, manual.EffectiveDate, manual.Source);
        }

        if (methodCost is { } cost) return (cost, method, lastReceipt?.TransactionDate, lastReceipt is null ? null : SourceOf(lastReceipt));
        if (lastReceipt is not null) return (lastReceipt.UnitCost, SourceOf(lastReceipt), lastReceipt.TransactionDate, SourceOf(lastReceipt));
        return (item.UnitCost, UnitCostSources.ItemMaster, item.CostUpdatedAt ?? item.UpdatedAt ?? item.CreatedAt, UnitCostSources.ItemMaster);
    }

    private static string SourceOf(StockTransaction t) => t.TransactionType switch
    {
        StockTransactionTypes.Receipt => UnitCostSources.Purchase,
        StockTransactionTypes.Return => UnitCostSources.Return,
        _ => UnitCostSources.Adjustment,
    };

    private static UnitCostRow Row(InventoryItem item, Book book, string? warehouseId, DateTime today)
    {
        var (cost, source, at, atSource) = Current(item, book, today);
        var held = (book.Stock.GetValueOrDefault(item.Id) ?? []).Where(b => warehouseId is null || b.WarehouseId == warehouseId).ToList();
        var stock = held.Sum(b => b.QuantityOnHand);
        var main = held.Where(b => b.QuantityOnHand > 0).GroupBy(b => b.WarehouseId).MaxBy(g => g.Sum(b => b.QuantityOnHand))?.First();
        var method = ValuationMethods.Of(item);
        return new UnitCostRow(item.Id, item.ItemCode, item.ItemName, item.Description, item.Category, ItemDisplayStatuses.IconOf(item.Category), item.Uom, method,
            ValuationMethods.Short(method), Math.Round(cost, 2), source, item.Currency ?? "INR", stock, Math.Round(cost * stock, 2), at, atSource,
            main?.WarehouseId, main?.WarehouseCode);
    }

    // ================================================================ reads

    /// <param name="warehouseId">Only items held in this warehouse, with its stock and value.</param>
    public async Task<List<UnitCostRow>> RowsAsync(InventoryActor actor, string? search, string? category, string? warehouseId, string? method, CancellationToken ct)
    {
        var pattern = Text.Search(search);
        var itemRows = (await items.FindAsync(Endpoints.ItemMasterEndpoints.ItemsOf(actor), Builders<InventoryItem>.Sort.Ascending(x => x.ItemCode), cancellationToken: ct))
            .Where(i => Text.Matches(pattern, i.ItemCode, i.ItemName, i.Category, i.Description))
            .Where(i => Text.Clean(category) is not { } c || Text.Is(c, "All") || Text.Is(i.Category, c))
            .Where(i => Text.Clean(method) is not { } m || Text.Is(m, "All") || ValuationMethods.Of(i) == ValuationMethods.Parse(m))
            .ToList();
        var book = await ReadAsync(itemRows.Select(i => i.Id).ToList(), ct);
        var warehouse = Text.Clean(warehouseId) is { } w && !Text.Is(w, "All") ? w : null;
        var today = DateTime.UtcNow.Date;
        return itemRows
            .Where(i => warehouse is null || (book.Stock.GetValueOrDefault(i.Id) ?? []).Any(b => b.WarehouseId == warehouse && b.QuantityOnHand > 0))
            .Select(i => Row(i, book, warehouse, today))
            .ToList();
    }

    public async Task<UnitCostSummary> SummaryAsync(InventoryActor actor, string? search, string? category, string? warehouseId, CancellationToken ct)
    {
        var rows = await RowsAsync(actor, search, category, warehouseId, null, ct);
        var total = rows.Sum(r => r.InventoryValue);
        var since = DateTime.UtcNow.Date.AddDays(-30);
        var scheduled = await history.CountAsync(actor.Filter<UnitCostEntry>() & Builders<UnitCostEntry>.Filter.Gt(x => x.EffectiveDate, DateTime.UtcNow.Date), ct);
        return new UnitCostSummary(rows.Count, rows.Sum(r => r.CurrentStock), Math.Round(total, 2), rows.FirstOrDefault()?.Currency ?? "INR",
            ValuationMethods.All.Select(m =>
            {
                var mine = rows.Where(r => r.ValuationMethod == m).ToList();
                var value = mine.Sum(r => r.InventoryValue);
                return new MethodShare(m, ValuationMethods.Short(m), mine.Count, Math.Round(value, 2), total > 0 ? Math.Round(100 * value / total, 1) : 0);
            }).ToList(),
            rows.Count(r => r.UnitCost <= 0), rows.Count(r => r.LastCostUpdate >= since), (int)scheduled);
    }

    public async Task<UnitCostDetail?> DetailAsync(string itemId, InventoryActor actor, CancellationToken ct)
    {
        var item = await items.GetByIdAsync(itemId, ct);
        if (!actor.CanSee(item) || item!.IsDeleted) return null;
        var book = await ReadAsync([item.Id], ct);
        var today = DateTime.UtcNow.Date;
        var row = Row(item, book, null, today);
        var stock = book.Stock.GetValueOrDefault(item.Id) ?? [];
        var layers = book.Layers.GetValueOrDefault(item.Id) ?? [];
        var methods = ValuationMethods.All.Select(m => MethodCost(m, stock, layers) is { } c
            ? new MethodCost(m, Math.Round(c, 2), Math.Round(c * row.CurrentStock, 2), m == row.ValuationMethod)
            : new MethodCost(m, null, null, m == row.ValuationMethod)).ToList();
        var historyRows = History(item, book, today);
        // The cost the one in effect replaced (a manual entry keeps the cost that was in use when it was set).
        var previous = historyRows.FirstOrDefault(h => h.Status == "Current")?.PreviousUnitCost ?? row.UnitCost;
        return new UnitCostDetail(row, Math.Round(previous, 2), today, methods, historyRows.LastOrDefault(h => h.Status == "Scheduled"), historyRows.Take(10).ToList());
    }

    public async Task<List<UnitCostHistoryRow>?> HistoryAsync(string itemId, InventoryActor actor, CancellationToken ct)
    {
        var item = await items.GetByIdAsync(itemId, ct);
        if (!actor.CanSee(item)) return null;
        return History(item!, await ReadAsync([item!.Id], ct), DateTime.UtcNow.Date);
    }

    /// <summary>Manual updates and method changes, with the ledger's receipts, newest first. The first one in effect is Current.</summary>
    private static List<UnitCostHistoryRow> History(InventoryItem item, Book book, DateTime today)
    {
        var manual = (book.Entries.GetValueOrDefault(item.Id) ?? []).ToList();
        var latestManual = manual.FirstOrDefault(e => e.EffectiveDate.Date <= today);
        var rows = manual.Select(e => (At: e.EffectiveDate, Created: e.CreatedAt ?? e.EffectiveDate, Row: new UnitCostHistoryRow(e.Id, Math.Round(e.UnitCost, 2),
                Math.Round(e.PreviousUnitCost, 2), e.EffectiveDate, e.Source, null, e.ValuationMethod, null, e.Remarks, "", e.EffectiveDate.Date > today || e == latestManual,
                e.CreatedBy)))
            .Concat((book.Layers.GetValueOrDefault(item.Id) ?? []).Select(t => (At: t.TransactionDate, Created: t.CreatedAt ?? t.TransactionDate,
                Row: new UnitCostHistoryRow(null, Math.Round(t.UnitCost, 2), null, t.TransactionDate.Date, SourceOf(t), t.ReferenceNumber ?? t.TransactionNumber, null,
                    t.Quantity, t.Supplier, "", false, t.CreatedBy))))
            .OrderByDescending(x => x.At.Date).ThenByDescending(x => x.Created)
            .Select(x => x.Row)
            .ToList();

        var current = false;
        for (var i = 0; i < rows.Count; i++)
        {
            var status = rows[i].EffectiveDate.Date > today ? "Scheduled" : current ? "Superseded" : "Current";
            current |= status == "Current";
            var previous = rows[i].PreviousUnitCost ?? (i + 1 < rows.Count ? rows[i + 1].UnitCost : null);
            rows[i] = rows[i] with { Status = status, PreviousUnitCost = previous };
        }

        return rows;
    }

    // ================================================================ writes

    /// <summary>
    /// Update Cost: changes the method (a Method Change entry) and / or sets a new cost from the effective day (a
    /// Manual Update entry). A cost effective today or earlier also becomes the Item Master unit cost.
    /// </summary>
    public async Task<IResult> UpdateAsync(string itemId, UpdateUnitCostRequest request, InventoryActor actor, CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);
        var item = await items.GetByIdAsync(itemId, ct);
        if (!actor.CanSee(item) || item!.IsDeleted) return NotFound("Item");

        var today = DateTime.UtcNow.Date;
        var book = await ReadAsync([item.Id], ct);
        var (current, _, _, _) = Current(item, book, today);
        var method = ValuationMethods.Parse(request.ValuationMethod)!;
        var oldMethod = ValuationMethods.Of(item);
        var day = DateTime.SpecifyKind(request.EffectiveDate!.Value.Date, DateTimeKind.Utc);
        var remarks = Text.Clean(request.Remarks);
        var costChanges = request.UnitCost is { } newCost && (Math.Abs(newCost - current) > 1e-9 || day > today);
        if (method == oldMethod && !costChanges) return Problem(400, "Nothing to update: the method and unit cost are unchanged.");

        var now = DateTime.UtcNow;
        UnitCostEntry Entry(string source, double cost) => new()
        {
            ItemId = item.Id, ItemCode = item.ItemCode, UnitCost = cost, PreviousUnitCost = current, EffectiveDate = source == UnitCostSources.MethodChange ? today : day,
            ValuationMethod = method, PreviousValuationMethod = oldMethod, Source = source, Remarks = remarks, ClientId = item.ClientId, TenantId = item.TenantId,
            CreatedBy = actor.UserName, CreatedAt = now, Status = RecordStatuses.Active,
        };

        if (method != oldMethod)
        {
            item.ValuationMethod = method;
            // The cost under the new method, unless a cost is being set as well.
            var stock = book.Stock.GetValueOrDefault(item.Id) ?? [];
            var switched = MethodCost(method, stock, book.Layers.GetValueOrDefault(item.Id) ?? []) ?? current;
            if (!costChanges) await history.CreateAsync(Entry(UnitCostSources.MethodChange, Math.Round(switched, 4)), ct);
        }

        if (costChanges)
        {
            await history.CreateAsync(Entry(request.CanonicalSource!, request.UnitCost!.Value), ct);
            if (day <= today) item.UnitCost = request.UnitCost.Value;
        }

        item.CostUpdatedAt = now;
        item.UpdatedBy = actor.UserName;
        item.UpdatedAt = now;
        await items.UpdateAsync(item.Id, item, ct);
        await log.LogDetailedAsync("InventoryItem", item.Id, item.ItemCode, EventAction.Updated,
            $"Unit cost {current:0.##} → {(costChanges ? request.UnitCost!.Value : current):0.##} from {day:dd MMM yyyy} ({method}){(remarks is null ? "" : $": {remarks}")}", ct);
        return Results.Ok(await DetailAsync(item.Id, actor, ct));
    }

    /// <summary>Imports unit costs effective today, item by item: a row that cannot be used is reported and the others still count.</summary>
    public async Task<IResult> ImportAsync(ImportUnitCostsRequest request, InventoryActor actor, CancellationToken ct)
    {
        var rows = (request.Rows ?? []).Select((r, i) => (Row: i + 1, Data: r, Problem: (string?)null)).ToList();
        if (Text.Clean(request.Csv) is { } csv)
        {
            var lines = csv.TrimStart('\uFEFF').Split('\n').Select(l => l.TrimEnd('\r')).ToList();
            var header = ReorderLevels.SplitCsv(lines[0]).Select(h => h.Trim()).ToList();
            var (code, cost, method) = (header.FindIndex(h => Text.Is(h, "Item Code")), header.FindIndex(h => h.StartsWith("Unit Cost", StringComparison.OrdinalIgnoreCase)),
                header.FindIndex(h => Text.Is(h, "Valuation Method")));
            if (code < 0 || cost < 0) return Invalid(new() { ["Csv"] = ["The file needs Item Code and Unit Cost columns."] });
            for (var i = 1; i < lines.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                var cells = ReorderLevels.SplitCsv(lines[i]);
                string? Cell(int index) => index >= 0 && index < cells.Count ? Text.Clean(cells[index]) : null;
                var number = double.TryParse(Cell(cost), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : (double?)null;
                rows.Add((i + 1, new ImportUnitCostRow(Cell(code), number, Cell(method)), number is null ? "Unit Cost is not a number." : null));
            }
        }

        if (rows.Count is 0 or > 2000) return Invalid(new() { ["Rows"] = ["Give 1 to 2000 rows."] });

        var known = (await items.FindAsync(Endpoints.ItemMasterEndpoints.ItemsOf(actor), cancellationToken: ct)).ToLookup(i => i.ItemCode.ToUpperInvariant());
        var skipped = new List<ImportProblem>();
        var seen = new HashSet<string>();
        int updated = 0, unchanged = 0;
        foreach (var (row, data, unreadable) in rows)
        {
            var code = Text.Clean(data.ItemCode)?.ToUpperInvariant();
            var item = code is null ? null : known[code].FirstOrDefault();
            var reason = code is null ? "Item Code is missing."
                : item is null ? "Item not found."
                : unreadable ?? (data.UnitCost is not > 0 ? "Unit Cost must be more than zero." : !seen.Add(code) ? "The item is in the file twice; the first row was used." : null);
            if (reason is not null)
            {
                skipped.Add(new ImportProblem(row, code, reason));
                continue;
            }

            var method = Text.Clean(data.ValuationMethod) ?? ValuationMethods.Of(item!);
            var same = ValuationMethods.Parse(method) == ValuationMethods.Of(item!)
                && Math.Abs(Current(item!, await ReadAsync([item!.Id], ct), DateTime.UtcNow.Date).Cost - data.UnitCost!.Value) <= 1e-9;
            if (same)
            {
                unchanged++;
                continue;
            }

            var result = await UpdateAsync(item!.Id, new UpdateUnitCostRequest(method, data.UnitCost, DateTime.UtcNow.Date, null, UnitCostSources.Import), actor, ct);
            if (result is IStatusCodeHttpResult { StatusCode: 200 }) updated++;
            else skipped.Add(new ImportProblem(row, code, string.Join(" ", ReorderLevels.Messages(result))));
        }

        return Results.Ok(new ImportUnitCostsResult(updated, unchanged, skipped));
    }

    /// <summary>
    /// Removes a scheduled cost, or undoes the latest manual one (the Item Master cost goes back to what it replaced).
    /// Older entries and Purchase (GRN) costs are history and stay.
    /// </summary>
    public async Task<IResult> DeleteEntryAsync(string itemId, string entryId, InventoryActor actor, CancellationToken ct)
    {
        var item = await items.GetByIdAsync(itemId, ct);
        if (!actor.CanSee(item)) return NotFound("Item");
        var entry = await history.GetByIdAsync(entryId, ct);
        if (entry is null || entry.ItemId != item!.Id) return NotFound("Unit cost entry");

        var today = DateTime.UtcNow.Date;
        var latest = (await history.FindAsync(Builders<UnitCostEntry>.Filter.Eq(x => x.ItemId, item.Id) & Builders<UnitCostEntry>.Filter.Lte(x => x.EffectiveDate, today),
            Builders<UnitCostEntry>.Sort.Descending(x => x.EffectiveDate).Descending(x => x.CreatedAt), limit: 1, cancellationToken: ct)).FirstOrDefault();
        var scheduled = entry.EffectiveDate.Date > today;
        if (!scheduled && latest?.Id != entry.Id) return Problem(409, "Only a scheduled cost or the latest manual cost can be removed; older entries are kept as history.");

        await history.DeleteAsync(entry.Id, ct);
        if (!scheduled)
        {
            item.UnitCost = entry.PreviousUnitCost;
            if (entry.Source == UnitCostSources.MethodChange) item.ValuationMethod = entry.PreviousValuationMethod;
            item.UpdatedBy = actor.UserName;
            item.UpdatedAt = DateTime.UtcNow;
            await items.UpdateAsync(item.Id, item, ct);
        }

        await log.LogDetailedAsync("InventoryItem", item.Id, item.ItemCode, EventAction.Updated,
            $"Unit cost entry of {entry.EffectiveDate:dd MMM yyyy} ({entry.UnitCost:0.##}) removed", ct);
        return Results.NoContent();
    }

    /// <summary>
    /// Remove Unit Cost: takes the entered costs off an item, which is then listed without one. An item with stock or
    /// receipts gets its cost from those, so it is refused (set a new cost instead).
    /// </summary>
    public async Task<IResult> RemoveAsync(string itemId, InventoryActor actor, CancellationToken ct)
    {
        var item = await items.GetByIdAsync(itemId, ct);
        if (!actor.CanSee(item) || item!.IsDeleted) return NotFound("Item");
        var book = await ReadAsync([item.Id], ct);
        if (book.Layers.ContainsKey(item.Id) || (book.Stock.GetValueOrDefault(item.Id) ?? []).Any(b => b.QuantityOnHand > 0))
        {
            return Problem(409, $"The unit cost of {item.ItemCode} comes from its stock receipts and cannot be removed. Set a new cost instead.");
        }

        var (before, _, _, _) = Current(item, book, DateTime.UtcNow.Date);
        foreach (var entry in book.Entries.GetValueOrDefault(item.Id) ?? []) await history.DeleteAsync(entry.Id, ct);
        item.UnitCost = 0;
        item.CostUpdatedAt = item.UpdatedAt = DateTime.UtcNow;
        item.UpdatedBy = actor.UserName;
        await items.UpdateAsync(item.Id, item, ct);
        await log.LogDetailedAsync("InventoryItem", item.Id, item.ItemCode, EventAction.Updated, $"Unit cost {before:0.##} removed", ct);
        return Results.NoContent();
    }

    /// <summary>Scheduled costs whose day has come become the Item Master cost (run on every read; idempotent).</summary>
    public async Task ApplyDueAsync(InventoryActor actor, CancellationToken ct)
    {
        var today = DateTime.UtcNow.Date;
        var due = await history.FindAsync(actor.Filter<UnitCostEntry>() & Builders<UnitCostEntry>.Filter.In(x => x.Source, UnitCostSources.Entered)
            & Builders<UnitCostEntry>.Filter.Lte(x => x.EffectiveDate, today) & Builders<UnitCostEntry>.Filter.Gte(x => x.EffectiveDate, today.AddDays(-400)),
            Builders<UnitCostEntry>.Sort.Descending(x => x.EffectiveDate).Descending(x => x.CreatedAt), cancellationToken: ct);
        foreach (var latest in due.GroupBy(e => e.ItemId).Select(g => g.First()))
        {
            var item = await items.GetByIdAsync(latest.ItemId, ct);
            // Already applied, or the cost was set again on or after its day.
            if (item is null || item.CostUpdatedAt >= latest.EffectiveDate || Math.Abs(item.UnitCost - latest.UnitCost) < 1e-9) continue;
            item.UnitCost = latest.UnitCost;
            item.CostUpdatedAt = DateTime.UtcNow;
            await items.UpdateAsync(item.Id, item, ct);
        }
    }
}
