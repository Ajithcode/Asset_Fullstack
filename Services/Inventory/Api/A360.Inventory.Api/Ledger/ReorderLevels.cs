using System.Globalization;
using MongoDB.Driver;
using A360.Domain.Entities;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Endpoints;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;
using A360.Repository.Activity;
using static A360.Inventory.Api.Endpoints.EndpointSupport;

namespace A360.Inventory.Api.Ledger;

/// <summary>
/// Minimum / Reorder Level: one level row per item and warehouse, its status against the stock, reorder suggestions
/// by method, and purchase requests raised from them.
/// </summary>
public sealed class ReorderLevels(
    IReorderLevelRepository levels,
    IReorderSettingsRepository settings,
    IPurchaseRequestRepository requests,
    IInventoryItemRepository items,
    IWarehouseRepository warehouses,
    IStorageBinRepository bins,
    IStockBalanceRepository balances,
    IStockTransactionRepository transactions,
    InventoryNumbers numbers,
    IEventLogger log,
    ItemInsights insights,
    InventoryPreferences preferences)
{
    private static readonly string[] Usage = [StockTransactionTypes.Issue, StockTransactionTypes.Consumption];

    // ================================================================ settings

    public async Task<ReorderSettings> SettingsAsync(InventoryActor actor, CancellationToken ct) =>
        await settings.FindOneAsync(Builders<ReorderSettings>.Filter.Eq(x => x.ClientId, actor.ClientId), ct) ?? new ReorderSettings();

    public async Task<IResult> SaveSettingsAsync(ReorderSettingsRequest request, InventoryActor actor, CancellationToken ct)
    {
        var s = await SettingsAsync(actor, ct);
        var errors = Text.Errors();
        if (request.DefaultLeadTimeDays is < 0 or > 365) errors[nameof(request.DefaultLeadTimeDays)] = ["Default Lead Time must be between 0 and 365 days."];
        var method = Text.Clean(request.DefaultReorderMethod) is null ? s.DefaultReorderMethod : ReorderMethods.Of(request.DefaultReorderMethod);
        if (method is null) errors[nameof(request.DefaultReorderMethod)] = [$"Reorder Method must be one of: {string.Join(", ", ReorderMethods.All)}."];
        if (request.RowsPerPage is { } rows && !ReorderSettingsResponse.PageSizes.Contains(rows))
        {
            errors[nameof(request.RowsPerPage)] = [$"Rows per page must be one of: {string.Join(", ", ReorderSettingsResponse.PageSizes)}."];
        }

        if (request.ConsumptionWindowDays is < 7 or > 730) errors[nameof(request.ConsumptionWindowDays)] = ["Consumption window must be 7 to 730 days."];
        if (request.CoverDays is < 0 or > 365) errors[nameof(request.CoverDays)] = ["Cover days must be 0 to 365."];
        if (errors.Count > 0) return Invalid(errors);

        s.DefaultLeadTimeDays = request.DefaultLeadTimeDays ?? s.DefaultLeadTimeDays;
        s.DefaultReorderMethod = method!;
        s.RowsPerPage = request.RowsPerPage ?? s.RowsPerPage;
        s.ConsumptionWindowDays = request.ConsumptionWindowDays ?? s.ConsumptionWindowDays;
        s.CoverDays = request.CoverDays ?? s.CoverDays;
        s.UpdatedBy = actor.UserName;
        s.UpdatedAt = DateTime.UtcNow;
        if (s.Id is null)
        {
            (s.ClientId, s.TenantId, s.CreatedBy, s.CreatedAt) = (actor.ClientId, actor.TenantId, actor.UserName, DateTime.UtcNow);
            await settings.CreateAsync(s, ct);
        }
        else
        {
            await settings.UpdateAsync(s.Id, s, ct);
        }

        await log.LogAsync("InventoryReorderSettings", s.Id!, "Reorder settings", EventAction.Updated, ct);
        return Results.Ok(ReorderSettingsResponse.From(s));
    }

    // ================================================================ levels

    /// <summary>Adds the item's level in the warehouse, or updates it when it has one (the form's rule).</summary>
    public async Task<(ReorderLevel? Row, bool Created, IResult? Error)> UpsertAsync(SaveReorderLevelRequest request, string? id, InventoryActor actor,
        CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return (null, false, Invalid(errors));

        var item = await items.GetByIdAsync(request.ItemId!.Trim(), ct);
        if (!actor.CanSee(item) || item!.IsDeleted) return (null, false, Problem(400, "Item not found."));
        var (warehouse, bin, placeError) = await WarehouseBinAsync(request.WarehouseId!, request.BinId!, item.ClientId, warehouses, bins, ct);
        if (placeError is not null) return (null, false, placeError);

        var sameKey = await levels.FindOneAsync(Builders<ReorderLevel>.Filter.Eq(x => x.ClientId, item.ClientId) & Builders<ReorderLevel>.Filter.Eq(x => x.ItemId, item.Id)
            & Builders<ReorderLevel>.Filter.Eq(x => x.WarehouseId, warehouse!.Id), ct);
        ReorderLevel row;
        if (id is not null)
        {
            var current = await levels.GetByIdAsync(id, ct);
            if (!actor.CanSee(current)) return (null, false, NotFound("Reorder level"));
            if (sameKey is not null && sameKey.Id != id) return (null, false, Problem(409, $"{item.ItemCode} already has a level in {warehouse.Code}."));
            row = current!;
        }
        else
        {
            row = sameKey ?? new ReorderLevel { ClientId = item.ClientId, TenantId = item.TenantId, CreatedBy = actor.UserName, CreatedAt = DateTime.UtcNow,
                Status = RecordStatuses.Active };
        }

        var s = await SettingsAsync(actor, ct);
        (row.ItemId, row.ItemCode, row.ItemName) = (item.Id, item.ItemCode, item.ItemName);
        (row.WarehouseId, row.WarehouseCode, row.BinId, row.BinCode) = (warehouse.Id, warehouse.Code, bin!.Id, bin.Code);
        row.CurrentStock = request.CurrentStock!.Value;
        row.MinimumLevel = request.MinimumLevel!.Value;
        row.ReorderPoint = request.ReorderLevel!.Value;
        row.MaximumLevel = request.MaximumLevel is > 0 ? request.MaximumLevel : null;
        row.ReorderQuantity = request.ReorderQuantity!.Value;
        row.LeadTimeDays = request.LeadTimeDays ?? (row.Id is null ? item.LeadTimeDays ?? s.DefaultLeadTimeDays : row.LeadTimeDays);
        row.ReorderMethod = ReorderMethods.Of(request.ReorderMethod) ?? (row.Id is null ? s.DefaultReorderMethod : row.ReorderMethod);
        if (row.ReorderMethod == ReorderMethods.UpToMaximum && row.MaximumLevel is null)
        {
            return (null, false, Invalid(new() { ["MaximumLevel"] = ["Up to Maximum needs a Maximum Level."] }));
        }

        row.Remarks = Text.Clean(request.Remarks) ?? row.Remarks;
        var created = row.Id is null;
        if (created)
        {
            try
            {
                await levels.CreateAsync(row, ct);
            }
            catch (MongoWriteException exception) when (IsDuplicateKey(exception))
            {
                return (null, false, Problem(409, $"{item.ItemCode} already has a level in {warehouse.Code}."));
            }
        }
        else
        {
            row.UpdatedBy = actor.UserName;
            row.UpdatedAt = DateTime.UtcNow;
            await levels.UpdateAsync(row.Id, row, ct);
        }

        await log.LogAsync("InventoryReorderLevel", row.Id, $"{row.ItemCode}@{row.WarehouseCode}", created ? EventAction.Created : EventAction.Updated, ct);
        return (row, created, null);
    }

    public async Task<IResult> DeleteAsync(string id, InventoryActor actor, CancellationToken ct)
    {
        var row = await levels.GetByIdAsync(id, ct);
        if (!actor.CanSee(row)) return NotFound("Reorder level");
        if (row!.OpenRequestId is not null) return Problem(409, $"{row.ItemCode} in {row.WarehouseCode} is on purchase request {row.OpenRequestNumber}; cancel it first.");
        await levels.DeleteAsync(id, ct);
        await log.LogAsync("InventoryReorderLevel", id, $"{row.ItemCode}@{row.WarehouseCode}", EventAction.Deleted, ct);
        return Results.NoContent();
    }

    public async Task<ImportReorderResult> ImportAsync(ImportReorderLevelsRequest request, InventoryActor actor, CancellationToken ct)
    {
        var rows = request.Rows?.ToList() ?? [];
        if (Text.Clean(request.Csv) is { } csv) rows.AddRange(ParseCsv(csv));

        var itemRows = await items.FindAsync(ItemMasterEndpoints.ItemsOf(actor), cancellationToken: ct);
        var warehouseRows = await warehouses.FindAsync(actor.Filter<Warehouse>(), cancellationToken: ct);
        int added = 0, updated = 0;
        var failed = new List<ImportRowError>();
        for (var n = 0; n < rows.Count; n++)
        {
            var r = rows[n];
            var item = Text.Clean(r.ItemId) ?? itemRows.FirstOrDefault(i => Text.Is(i.ItemCode, r.ItemCode))?.Id;
            var warehouse = Text.Clean(r.WarehouseId) ?? warehouseRows.FirstOrDefault(w => Text.Is(w.Code, r.WarehouseCode))?.Id;
            if (item is null || warehouse is null)
            {
                failed.Add(new ImportRowError(n + 1, r.ItemCode, r.WarehouseCode, [item is null ? $"Item {r.ItemCode} not found." : $"Warehouse {r.WarehouseCode} not found."]));
                continue;
            }

            var (_, created, error) = await UpsertAsync(new SaveReorderLevelRequest(item, warehouse, Text.Clean(r.BinId) ?? r.BinCode, r.CurrentStock, r.MinimumLevel,
                r.ReorderLevel, r.MaximumLevel, r.ReorderQuantity, r.LeadTimeDays, r.ReorderMethod), null, actor, ct);
            if (error is null)
            {
                if (created) added++;
                else updated++;
            }
            else
            {
                failed.Add(new ImportRowError(n + 1, r.ItemCode, r.WarehouseCode, Messages(error)));
            }
        }

        return new ImportReorderResult(added, updated, failed);
    }

    // ================================================================ views

    public async Task<List<ReorderLevelResponse>> ViewsAsync(InventoryActor actor, string? warehouseId, string? itemId, CancellationToken ct, string? id = null)
    {
        var filter = actor.Filter<ReorderLevel>();
        if (Text.Clean(warehouseId) is { } w && !Text.Is(w, "All")) filter &= Builders<ReorderLevel>.Filter.Eq(x => x.WarehouseId, w);
        if (Text.Clean(itemId) is { } i) filter &= Builders<ReorderLevel>.Filter.Eq(x => x.ItemId, i);
        if (id is not null) filter &= Builders<ReorderLevel>.Filter.Eq(x => x.Id, id);
        var rows = await levels.FindAsync(filter, Builders<ReorderLevel>.Sort.Ascending(x => x.ItemCode).Ascending(x => x.WarehouseCode), cancellationToken: ct);
        return await ViewsAsync(rows, actor, ct);
    }

    private async Task<List<ReorderLevelResponse>> ViewsAsync(IReadOnlyList<ReorderLevel> rows, InventoryActor actor, CancellationToken ct)
    {
        if (rows.Count == 0) return [];
        var s = await SettingsAsync(actor, ct);
        var itemIds = rows.Select(r => r.ItemId).Distinct().ToList();
        var itemRows = (await items.FindAsync(Builders<InventoryItem>.Filter.In(x => x.Id, itemIds), cancellationToken: ct)).ToDictionary(x => x.Id);
        var stock = (await balances.FindAsync(Builders<StockBalance>.Filter.In(x => x.ItemId, itemIds), cancellationToken: ct))
            .ToLookup(b => (b.ClientId, b.ItemId, b.WarehouseId));
        var since = DateTime.UtcNow.AddDays(-s.ConsumptionWindowDays);
        var used = (await transactions.FindAsync(Builders<StockTransaction>.Filter.In(x => x.ItemId, itemIds)
                & Builders<StockTransaction>.Filter.In(x => x.TransactionType, Usage) & Builders<StockTransaction>.Filter.Gte(x => x.TransactionDate, since)
                & Builders<StockTransaction>.Filter.Ne(x => x.Status, StockTransactionStatuses.Reversed), cancellationToken: ct))
            .GroupBy(t => (t.ClientId, t.ItemId, t.WarehouseId)).ToDictionary(g => g.Key, g => g.Sum(t => t.Quantity));

        return rows.Select(r =>
        {
            itemRows.TryGetValue(r.ItemId, out var item);
            var here = stock[(r.ClientId, r.ItemId, r.WarehouseId)].ToList();
            var fromLedger = here.Count > 0;
            var current = fromLedger ? here.Sum(b => b.QuantityOnHand) : r.CurrentStock;
            var daily = used.GetValueOrDefault((r.ClientId, r.ItemId, r.WarehouseId)) / s.ConsumptionWindowDays;
            var status = ReorderStatuses.Of(current, r);
            var suggested = status is ReorderStatuses.BelowMinimum or ReorderStatuses.AtReorderLevel ? Suggest(r, current, daily, s) : 0;
            var unitCost = fromLedger && here.Sum(b => b.QuantityOnHand) > 0
                ? here.Sum(b => b.QuantityOnHand * b.AverageCost) / here.Sum(b => b.QuantityOnHand)
                : item?.UnitCost ?? 0;
            return new ReorderLevelResponse(r.Id, r.ItemId, r.ItemCode, item?.ItemName ?? r.ItemName, item?.Description, item?.Category,
                ItemDisplayStatuses.IconOf(item?.Category), item?.Uom, r.WarehouseId, r.WarehouseCode, r.BinId, r.BinCode,
                r.BinCode is null ? r.WarehouseCode ?? "" : $"{r.WarehouseCode} / {r.BinCode}", current, fromLedger, r.MinimumLevel, r.ReorderPoint, r.MaximumLevel,
                r.ReorderQuantity, r.LeadTimeDays, r.ReorderMethod, status, suggested, Math.Round(daily, 3), daily > 0 ? Math.Round(current / daily, 1) : null,
                Math.Round(unitCost, 2), item?.PreferredSupplier, r.OpenRequestId, r.OpenRequestNumber, r.OpenRequestQty, r.Remarks, r.CreatedBy, r.CreatedAt,
                r.UpdatedBy, r.UpdatedAt);
        }).ToList();
    }

    /// <summary>
    /// By Quantity: the reorder quantity. Up to Maximum, Min / Max: back up to the maximum level. By Consumption, By Days of Cover: the usage over the
    /// lead time plus the cover days, net of what is above the minimum (the reorder quantity while there is no usage).
    /// Never less than what lifts stock back above the reorder level.
    /// </summary>
    public static double Suggest(ReorderLevel r, double current, double dailyUsage, ReorderSettings s)
    {
        var qty = r.ReorderMethod switch
        {
            ReorderMethods.UpToMaximum or ReorderMethods.MinMax when r.MaximumLevel is { } max => max - current,
            ReorderMethods.ByConsumption or ReorderMethods.ByDaysOfCover when dailyUsage > 0 => dailyUsage * (r.LeadTimeDays + s.CoverDays) - Math.Max(0, current - r.MinimumLevel),
            _ => r.ReorderQuantity,
        };
        return Math.Ceiling(Math.Max(qty, r.ReorderPoint - current + 1));
    }

    // ================================================================ purchase requests

    public async Task<IResult> CreateRequestAsync(CreatePurchaseRequest request, InventoryActor actor, CancellationToken ct)
    {
        var rows = (await ViewsAsync(actor, null, null, ct)).Where(r => r.OpenRequestId is null).ToList();
        var wanted = request.ReorderLevelIds is { Count: > 0 } ids ? rows.Where(r => ids.Contains(r.Id)).ToList() : rows.Where(r => r.SuggestedQty > 0).ToList();
        if (request.ReorderLevelIds is { Count: > 0 } asked && wanted.Count < asked.Count)
        {
            return Problem(409, "Some rows were not found or already have an open purchase request.",
                asked.Except(wanted.Select(w => w.Id)).ToList());
        }

        if (wanted.Count == 0) return Problem(409, "Nothing to order: no item is at or below its reorder level without an open purchase request.");

        var lines = new List<PurchaseRequestLine>();
        foreach (var r in wanted)
        {
            var qty = request.Quantities?.GetValueOrDefault(r.Id) is > 0 and var q ? q : r.SuggestedQty > 0 ? r.SuggestedQty : r.ReorderQuantity;
            lines.Add(new PurchaseRequestLine { ReorderLevelId = r.Id, ItemId = r.ItemId, ItemCode = r.ItemCode, ItemName = r.ItemName, WarehouseId = r.WarehouseId,
                WarehouseCode = r.WarehouseCode, CurrentStock = r.CurrentStock, Quantity = qty, Uom = r.Uom, UnitCost = r.UnitCost, Supplier = r.PreferredSupplier });
        }

        var pr = new InventoryPurchaseRequest
        {
            RequestNumber = await numbers.PurchaseRequestAsync(actor.ClientId, ct), RequiredBy = request.RequiredBy is { } by ? DateTime.SpecifyKind(by.Date, DateTimeKind.Utc)
                : DateTime.UtcNow.Date.AddDays(wanted.Max(w => w.LeadTimeDays)),
            Remarks = Text.Clean(request.Remarks), Lines = lines, TotalCost = Math.Round(lines.Sum(l => l.Quantity * l.UnitCost), 2), ClientId = actor.ClientId,
            TenantId = actor.TenantId, CreatedBy = actor.UserName, CreatedAt = DateTime.UtcNow, Status = RecordStatuses.Active,
        };
        await requests.CreateAsync(pr, ct);
        foreach (var line in lines)
        {
            await levels.SetOpenRequestAsync(line.ReorderLevelId, pr.Id, pr.RequestNumber, line.Quantity, ct);
        }

        await log.LogAsync("InventoryPurchaseRequest", pr.Id, pr.RequestNumber, EventAction.Created, ct);
        return Results.Created($"{ReorderLevelEndpoints.Root}/purchase-requests/{pr.Id}", PurchaseRequestResponse.From(pr));
    }

    /// <summary>
    /// Spare Parts &amp; Consumables › Create Purchase Request: one request per item. The quantity is the one given, else by the
    /// Settings: the reorder quantity, or with "gap" what brings stock and orders to twice the reorder level, if that is more.
    /// </summary>
    public async Task<IResult> CreateItemRequestsAsync(CreateItemPurchaseRequests request, InventoryActor actor, CancellationToken ct)
    {
        var ids = (request.ItemIds ?? []).Select(Text.Clean).OfType<string>().Distinct().ToList();
        if (ids.Count is 0 or > 200) return Invalid(new() { ["ItemIds"] = ["Give 1 to 200 items."] });
        var rows = await items.FindAsync(ItemMasterEndpoints.ItemsOf(actor) & Builders<InventoryItem>.Filter.In(x => x.Id, ids), cancellationToken: ct);
        if (rows.Count < ids.Count) return Problem(404, "Some items were not found.", ids.Except(rows.Select(r => r.Id)).ToList());

        var gap = (await preferences.GetAsync(actor.ClientId, ct)).SpareParts.PrQtyMode == SparePartPreferences.Gap;
        var onOrder = await insights.OnOrderAsync(actor, ct);
        var stock = await StockByItemAsync(balances, actor, null, ct);
        var errors = Text.Errors();
        var made = new List<InventoryPurchaseRequest>();
        foreach (var item in rows.OrderBy(i => ids.IndexOf(i.Id)))
        {
            var onHand = stock.GetValueOrDefault(item.Id)?.OnHand ?? 0;
            var quantity = item.ReorderQuantity;
            if (gap) quantity = Math.Max(quantity, item.ReorderLevel * 2 - onHand - onOrder.GetValueOrDefault(item.Id));
            if (request.Quantities?.TryGetValue(item.Id, out var given) == true) quantity = given;
            if (quantity is not > 0 || double.IsInfinity(quantity))
            {
                errors[$"Quantities.{item.Id}"] = [$"{item.ItemCode}: give a quantity above zero, or set a reorder quantity on the item."];
                continue;
            }

            made.Add(new InventoryPurchaseRequest
            {
                RequiredBy = DateTime.UtcNow.Date.AddDays(item.LeadTimeDays ?? SaveItemMasterRequest.DefaultLeadTimeDays), Remarks = Text.Clean(request.Remarks),
                Lines = [new PurchaseRequestLine { ItemId = item.Id, ItemCode = item.ItemCode, ItemName = item.ItemName, CurrentStock = onHand, Quantity = quantity,
                    Uom = item.Uom, UnitCost = item.UnitCost, Supplier = item.PreferredSupplier }],
                TotalCost = Math.Round(quantity * item.UnitCost, 2), ClientId = item.ClientId, TenantId = item.TenantId, CreatedBy = actor.UserName,
                CreatedAt = DateTime.UtcNow, Status = RecordStatuses.Active,
            });
        }

        if (errors.Count > 0) return Invalid(errors);
        foreach (var pr in made)
        {
            pr.RequestNumber = await numbers.PurchaseRequestAsync(pr.ClientId, ct);
            await requests.CreateAsync(pr, ct);
            await log.LogAsync("InventoryPurchaseRequest", pr.Id, pr.RequestNumber, EventAction.Created, ct);
        }

        return Results.Created($"{SparePartEndpoints.Route}/purchase-requests", made.SelectMany(ItemPurchaseRequestRow.From).ToList());
    }

    /// <summary>Ordered keeps the rows on order; Received or Cancelled frees them for new suggestions.</summary>
    public async Task<IResult> SetRequestStatusAsync(string id, PurchaseRequestStatusRequest request, InventoryActor actor, CancellationToken ct)
    {
        var pr = await requests.GetByIdAsync(id, ct);
        if (!actor.CanSee(pr)) return NotFound("Purchase request");
        var status = PurchaseRequestStatuses.Of(request.Status);
        if (status is null) return Invalid(new() { ["Status"] = [$"Status must be one of: {string.Join(", ", PurchaseRequestStatuses.All)}."] });
        if (!PurchaseRequestStatuses.IsOpen(pr!.RequestStatus)) return Problem(409, $"{pr.RequestNumber} is {pr.RequestStatus}.");
        if (status == PurchaseRequestStatuses.Approved && pr.RequestStatus != PurchaseRequestStatuses.Requested) return Problem(409, $"{pr.RequestNumber} is already {pr.RequestStatus}.");
        if (status == PurchaseRequestStatuses.Requested) return Problem(409, $"{pr.RequestNumber} is already {pr.RequestStatus}.");

        pr.RequestStatus = status;
        if (status == PurchaseRequestStatuses.Received) pr.ReceivedAt = DateTime.UtcNow;
        pr.Remarks = Text.Clean(request.Remarks) ?? pr.Remarks;
        pr.UpdatedBy = actor.UserName;
        pr.UpdatedAt = DateTime.UtcNow;
        await requests.UpdateAsync(pr.Id, pr, ct);
        if (!PurchaseRequestStatuses.IsOpen(status)) await ReleaseRowsAsync(pr, ct);
        await log.LogDetailedAsync("InventoryPurchaseRequest", pr.Id, pr.RequestNumber, EventAction.Updated, status, ct);
        return Results.Ok(PurchaseRequestResponse.From(pr));
    }

    /// <summary>Deletes a request still at Requested (raised by mistake), freeing its rows.</summary>
    public async Task<IResult> DeleteRequestAsync(string id, InventoryActor actor, CancellationToken ct)
    {
        var pr = await requests.GetByIdAsync(id, ct);
        if (!actor.CanSee(pr)) return NotFound("Purchase request");
        if (pr!.RequestStatus != PurchaseRequestStatuses.Requested) return Problem(409, $"{pr.RequestNumber} is {pr.RequestStatus}; it is kept. Cancel it instead.");
        await ReleaseRowsAsync(pr, ct);
        await requests.DeleteAsync(id, ct);
        await log.LogAsync("InventoryPurchaseRequest", id, pr.RequestNumber, EventAction.Deleted, ct);
        return Results.NoContent();
    }

    private async Task ReleaseRowsAsync(InventoryPurchaseRequest pr, CancellationToken ct)
    {
        foreach (var line in pr.Lines)
        {
            await levels.SetOpenRequestAsync(line.ReorderLevelId, null, null, 0, ct, onlyIfRequest: pr.Id);
        }
    }

    // ================================================================ helpers

    internal static IReadOnlyList<string> Messages(IResult error) => error switch
    {
        IValueHttpResult { Value: HttpValidationProblemDetails v } => v.Errors.SelectMany(e => e.Value).ToList(),
        IValueHttpResult { Value: Microsoft.AspNetCore.Mvc.ProblemDetails p } => [p.Detail ?? p.Title ?? "Refused."],
        IValueHttpResult { Value: { } v } when v.GetType().GetProperty("message")?.GetValue(v) is string message => [message],
        _ => ["Refused."],
    };

    /// <summary>CSV with a header row: Item Code, Warehouse, Bin, Current Stock, Minimum Level, Reorder Level, Maximum Level, Reorder Quantity, Lead Time, Reorder Method.</summary>
    public static List<ImportReorderRow> ParseCsv(string csv)
    {
        var lines = csv.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(SplitCsv).ToList();
        if (lines.Count < 2) return [];
        var header = lines[0].Select(h => new string(h.Where(char.IsLetter).ToArray()).ToLowerInvariant()).ToList();
        int Col(params string[] names) => header.FindIndex(h => names.Contains(h));
        var (item, wh, bin, cur, min, reo, max, qty, lead, method) = (Col("itemcode", "item"), Col("warehouse", "warehousecode"), Col("bin", "bincode"),
            Col("currentstock", "current"), Col("minimumlevel", "minimum", "min"), Col("reorderlevel", "reorder"), Col("maximumlevel", "maximum", "max"),
            Col("reorderquantity", "reorderqty"), Col("leadtime", "leadtimedays"), Col("reordermethod", "method"));

        string? Cell(List<string> row, int i) => i >= 0 && i < row.Count ? Text.Clean(row[i]) : null;
        double? Num(List<string> row, int i) => double.TryParse(Cell(row, i), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
        return lines.Skip(1).Select(r =>
        {
            // "WH-01 / A-01-01" in the Warehouse column carries the bin too.
            var place = Cell(r, wh)?.Split('/', 2, StringSplitOptions.TrimEntries);
            return new ImportReorderRow(null, Cell(r, item), null, place?[0], null, Cell(r, bin) ?? (place?.Length == 2 ? place[1] : null), Num(r, cur), Num(r, min),
                Num(r, reo), Num(r, max), Num(r, qty), (int?)Num(r, lead), Cell(r, method));
        }).ToList();
    }

    internal static List<string> SplitCsv(string line)
    {
        var cells = new List<string>();
        var cell = new System.Text.StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { cell.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else cell.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { cells.Add(cell.ToString()); cell.Clear(); }
            else cell.Append(c);
        }

        cells.Add(cell.ToString());
        return cells;
    }
}

internal static class ReorderLevelRepositoryExtensions
{
    /// <summary>Marks (or with a null id clears) a row's open purchase request.</summary>
    public static async Task SetOpenRequestAsync(this IReorderLevelRepository levels, string? rowId, string? requestId, string? number, double qty, CancellationToken ct,
        string? onlyIfRequest = null)
    {
        var row = rowId is null ? null : await levels.GetByIdAsync(rowId, ct);
        if (row is null || (onlyIfRequest is not null && row.OpenRequestId != onlyIfRequest)) return;
        (row.OpenRequestId, row.OpenRequestNumber, row.OpenRequestQty) = (requestId, number, qty);
        await levels.UpdateAsync(row.Id, row, ct);
    }
}
