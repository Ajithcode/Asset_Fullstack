using System.Globalization;
using System.Text;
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
/// Inventory › Expiry Management: expiring lots (item + batch / lot + warehouse + bin) with their expiry state, tiles,
/// alerts, export, and what was done with them (dispose, return, extend, quarantine). A recorded lot's quantity comes
/// from the stock ledger once the ledger holds that batch in that bin.
/// </summary>
public static class ExpiryManagementEndpoints
{
    public const string Root = "/api/inventory/expiry-management";
    private const string SourceModule = "Expiry Management";
    private static readonly string[] Actions = ["Dispose", "Return", "Extend", "Quarantine", "Reopen"];

    public static IEndpointRouteBuilder MapExpiryManagementEndpoints(this IEndpointRouteBuilder routes)
    {
        var root = routes.MapGroup(Root).WithTags("Inventory · Expiry Management");
        root.MapGet("/", ListAsync).WithName("ListExpiryItems");
        root.MapGet("/summary", SummaryAsync).WithName("ExpirySummary");
        root.MapGet("/form-options", FormOptionsAsync).WithName("ExpiryFormOptions");
        root.MapGet("/alerts", AlertsAsync).WithName("ExpiryAlerts");
        root.MapGet("/export", ExportAsync).WithName("ExportExpiryItems");
        root.MapGet("/settings", GetSettingsAsync).WithName("GetExpirySettings");
        root.MapPut("/settings", SaveSettingsAsync).WithName("SaveExpirySettings");
        root.MapPost("/sync", SyncAsync).WithName("SyncExpiryItems");
        root.MapGet("/{id}", GetAsync).WithName("GetExpiryItem");
        root.MapPost("/", CreateAsync).WithName("RecordExpiry");
        root.MapPut("/{id}", UpdateAsync).WithName("UpdateExpiryItem");
        root.MapDelete("/{id}", DeleteAsync).WithName("DeleteExpiryItem");
        root.MapPost("/{id}/actions", ActAsync).WithName("ExpiryItemAction");
        return routes;
    }

    /// <summary>Everything the screen's reads share.</summary>
    public sealed record Stores(IExpiryRecordRepository Records, IExpirySettingsRepository Settings, IInventoryItemRepository Items, IItemBatchRepository Batches,
        IItemSerialRepository Serials, IStockBalanceRepository Balances);

    // ================================================================ reads

    /// <param name="state">Expired, Critical, Expiring Soon, Upcoming or Valid.</param>
    /// <param name="search">Item code / name, batch / lot or serial number.</param>
    public static async Task<IResult> ListAsync(string? search, string? warehouseId, string? state, string? disposition, string? category, string? itemId, int? page,
        int? pageSize, IExpiryRecordRepository records, IExpirySettingsRepository settings, IInventoryItemRepository items, IItemBatchRepository batches,
        IItemSerialRepository serials, IStockBalanceRepository balances, InventoryActor actor, CancellationToken ct)
    {
        var rows = await FilteredAsync(new Stores(records, settings, items, batches, serials, balances), actor, search, warehouseId, state, disposition, category, itemId,
            ct);
        // Settings: Hide closed items. Asking for a disposition shows it all the same.
        if (Text.Clean(disposition) is null && (await SettingsAsync(settings, actor, ct)).HideClosed) rows = rows.Where(r => IsOpen(r.Disposition)).ToList();
        return Results.Ok(Paging.Slice(rows, page, pageSize));
    }

    public static async Task<IResult> GetAsync(string id, IExpiryRecordRepository records, IExpirySettingsRepository settings, IInventoryItemRepository items,
        IItemBatchRepository batches, IItemSerialRepository serials, IStockBalanceRepository balances, InventoryActor actor, CancellationToken ct)
    {
        var record = await records.GetByIdAsync(id, ct);
        if (!actor.CanSee(record)) return NotFound("Expiry item");
        return Results.Ok((await ViewsAsync([record!], new Stores(records, settings, items, batches, serials, balances), actor, ct)).Single());
    }

    public static async Task<IResult> SummaryAsync(string? warehouseId, IExpiryRecordRepository records, IExpirySettingsRepository settings,
        IInventoryItemRepository items, IItemBatchRepository batches, IItemSerialRepository serials, IStockBalanceRepository balances, InventoryActor actor,
        CancellationToken ct)
    {
        var stores = new Stores(records, settings, items, batches, serials, balances);
        var rows = await FilteredAsync(stores, actor, null, warehouseId, null, null, null, null, ct);
        var open = rows.Where(r => IsOpen(r.Disposition)).ToList();
        var s = await SettingsAsync(settings, actor, ct);
        return Results.Ok(new ExpirySummary(
            rows.Count,
            open.Count(r => r.ExpiryState == ExpiryStates.Expired),
            open.Count(r => r.DaysToExpiry >= 0 && r.DaysToExpiry <= s.WarningDays),
            open.Count(r => r.ExpiryState == ExpiryStates.Critical),
            open.Count(r => r.ExpiryState == ExpiryStates.Upcoming),
            open.Count(r => r.ExpiryState == ExpiryStates.Valid),
            rows.Count(r => r.Disposition == ExpiryDispositions.Quarantined),
            rows.Count(r => r.Disposition is ExpiryDispositions.Disposed or ExpiryDispositions.Returned),
            Math.Round(open.Where(r => r.ExpiryState == ExpiryStates.Expired).Sum(r => r.Value), 2),
            Math.Round(open.Where(r => r.DaysToExpiry >= 0 && r.DaysToExpiry <= s.WarningDays).Sum(r => r.Value), 2),
            s.WarningDays));
    }

    /// <param name="itemId">Item picked on the form: its batches.</param>
    /// <param name="warehouseId">Warehouse picked on the form: its bins.</param>
    public static async Task<IResult> FormOptionsAsync(string? itemId, string? warehouseId, IInventoryItemRepository items, IItemBatchRepository batches,
        IWarehouseRepository warehouses, IStorageBinRepository bins, InventoryActor actor, CancellationToken ct)
    {
        var itemRows = await items.FindAsync(ItemMasterEndpoints.ItemsOf(actor), Builders<InventoryItem>.Sort.Ascending(x => x.ItemCode), cancellationToken: ct);
        var batchRows = Text.Clean(itemId) is { } item
            ? await batches.FindAsync(actor.Filter<ItemBatch>() & Builders<ItemBatch>.Filter.Eq(x => x.ItemId, item), Builders<ItemBatch>.Sort.Ascending(x => x.BatchNo),
                cancellationToken: ct)
            : [];
        var binRows = Text.Clean(warehouseId) is { } warehouse
            ? await bins.FindAsync(actor.Filter<StorageBin>() & Builders<StorageBin>.Filter.Eq(x => x.WarehouseId, warehouse)
                & Builders<StorageBin>.Filter.Ne(x => x.Status, RecordStatuses.Inactive), Builders<StorageBin>.Sort.Ascending(x => x.Code), cancellationToken: ct)
            : [];

        return Results.Ok(new ExpiryFormOptions(
            $"LOT-{DateTime.UtcNow.Year}-000",
            itemRows.Select(i => new Option(i.Id, $"{i.ItemCode} – {i.ItemName}")).ToList(),
            batchRows.Select(b => new Option(b.Id, b.ExpiryDate is { } e ? $"{b.BatchNo} (expires {e:dd MMM yyyy})" : b.BatchNo)).ToList(),
            await WarehouseOptionsAsync(warehouses, actor, ct),
            binRows.Select(b => new Option(b.Id, b.Code)).ToList(),
            itemRows.Select(i => i.Category).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList(),
            ExpiryStates.All,
            ExpiryDispositions.All,
            Actions,
            AlertChannels.All));
    }

    /// <summary>Open lots that have crossed one of the alert days (Set Alerts), nearest expiry first.</summary>
    public static async Task<IResult> AlertsAsync(string? warehouseId, IExpiryRecordRepository records, IExpirySettingsRepository settings,
        IInventoryItemRepository items, IItemBatchRepository batches, IItemSerialRepository serials, IStockBalanceRepository balances, InventoryActor actor,
        CancellationToken ct)
    {
        var s = await SettingsAsync(settings, actor, ct);
        if (!s.AlertsEnabled) return Results.Ok(Array.Empty<ExpiryAlert>());

        var days = s.AlertDays.OrderByDescending(d => d).ToList();
        var rows = await FilteredAsync(new Stores(records, settings, items, batches, serials, balances), actor, null, warehouseId, null, null, null, null, ct);
        var alerts = rows
            .Where(r => IsOpen(r.Disposition) && r.AvailableQty > 1e-9)
            .Select(r => (Row: r, Day: days.Count == 0 ? (int?)null : days.Where(d => r.DaysToExpiry <= d).Cast<int?>().LastOrDefault()))
            .Where(x => x.Day is not null)
            .OrderBy(x => x.Row.DaysToExpiry)
            .Select(x => new ExpiryAlert(x.Row.Id, x.Row.ItemCode, x.Row.ItemName, x.Row.BatchNo, x.Row.Location, x.Row.ExpiryDate, x.Row.DaysToExpiry,
                x.Row.ExpiryState, x.Day!.Value, x.Row.AvailableQty,
                x.Row.DaysToExpiry < 0
                    ? $"{x.Row.ItemCode} batch {x.Row.BatchNo} at {x.Row.Location} expired {-x.Row.DaysToExpiry} day(s) ago ({x.Row.AvailableQty} {x.Row.Uom} left)."
                    : $"{x.Row.ItemCode} batch {x.Row.BatchNo} at {x.Row.Location} expires in {x.Row.DaysToExpiry} day(s) ({x.Row.AvailableQty} {x.Row.Uom})."))
            .ToList();
        return Results.Ok(alerts);
    }

    /// <summary>Export: the list, with the same filters, as CSV.</summary>
    public static async Task<IResult> ExportAsync(string? search, string? warehouseId, string? state, string? disposition, string? category, string? itemId,
        IExpiryRecordRepository records, IExpirySettingsRepository settings, IInventoryItemRepository items, IItemBatchRepository batches,
        IItemSerialRepository serials, IStockBalanceRepository balances, InventoryActor actor, CancellationToken ct)
    {
        var rows = await FilteredAsync(new Stores(records, settings, items, batches, serials, balances), actor, search, warehouseId, state, disposition, category, itemId,
            ct);
        var csv = new StringBuilder("Item Code,Item Name,Specification,Category,Batch / Lot No.,Expiry Date,Days to Expiry,Expiry State,Available Qty,UOM,Unit Cost,Value,Warehouse,Bin,Disposition,Supplier\r\n");
        foreach (var r in rows)
        {
            csv.AppendJoin(',', new[]
            {
                r.ItemCode, r.ItemName, r.Specification, r.Category, r.BatchNo, r.ExpiryDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                r.DaysToExpiry.ToString(CultureInfo.InvariantCulture), r.ExpiryState, r.AvailableQty.ToString(CultureInfo.InvariantCulture), r.Uom,
                r.UnitCost.ToString(CultureInfo.InvariantCulture), r.Value.ToString(CultureInfo.InvariantCulture), r.WarehouseCode, r.BinCode, r.Disposition, r.Supplier,
            }.Select(Csv)).Append("\r\n");
        }

        return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray(), "text/csv",
            $"expiry-items-{DateTime.UtcNow:yyyy-MM-dd}.csv");
    }

    public static async Task<IResult> GetSettingsAsync(IExpirySettingsRepository settings, InventoryActor actor, CancellationToken ct) =>
        Results.Ok(ExpirySettingsResponse.From(await SettingsAsync(settings, actor, ct)));

    public static async Task<IResult> SaveSettingsAsync(ExpirySettingsRequest request, IExpirySettingsRepository settings, InventoryActor actor, IEventLogger log,
        CancellationToken ct)
    {
        var s = await SettingsAsync(settings, actor, ct);
        var (critical, warning, notice) = (request.CriticalDays ?? s.CriticalDays, request.WarningDays ?? s.WarningDays, request.NoticeDays ?? s.NoticeDays);
        var errors = Text.Errors();
        if (critical < 0 || warning < 0 || notice < 0) errors["Days"] = ["Day windows cannot be negative."];
        else if (!(critical <= warning && warning <= notice)) errors["Days"] = ["Critical days ≤ Warning days ≤ Notice days."];
        if (notice > 3650) errors[nameof(request.NoticeDays)] = ["Notice days: at most 3650."];
        if (request.AlertDays is { } alertDays && alertDays.Any(d => d is < -365 or > 3650)) errors[nameof(request.AlertDays)] = ["Alert days: between -365 and 3650."];
        var channels = request.Channels?.Select(c => AlertChannels.All.FirstOrDefault(a => Text.Is(a, c))).ToList();
        if (channels?.Any(c => c is null) == true) errors[nameof(request.Channels)] = [$"Channels: {string.Join(", ", AlertChannels.All)}."];
        if (request.RowsPerPage is < 1 or > Paging.MaxPageSize) errors[nameof(request.RowsPerPage)] = [$"Rows per page: 1 to {Paging.MaxPageSize}."];
        if (errors.Count > 0) return Invalid(errors);

        (s.CriticalDays, s.WarningDays, s.NoticeDays) = (critical, warning, notice);
        s.AlertsEnabled = request.AlertsEnabled ?? s.AlertsEnabled;
        if (request.AlertDays is not null) s.AlertDays = request.AlertDays.Distinct().OrderByDescending(d => d).ToList();
        if (channels is not null) s.Channels = channels.OfType<string>().Distinct().ToList();
        if (request.NotifyRoles is not null) s.NotifyRoles = Clean(request.NotifyRoles);
        if (request.NotifyUsers is not null) s.NotifyUsers = Clean(request.NotifyUsers);
        s.DailyDigest = request.DailyDigest ?? s.DailyDigest;
        s.AutoQuarantineExpired = request.AutoQuarantineExpired ?? s.AutoQuarantineExpired;
        s.Fefo = request.Fefo ?? s.Fefo;
        s.RowsPerPage = request.RowsPerPage ?? s.RowsPerPage;
        s.HideClosed = request.HideClosed ?? s.HideClosed;
        s.UpdatedBy = actor.UserName;
        s.UpdatedAt = DateTime.UtcNow;

        if (s.Id is null)
        {
            s.ClientId = actor.ClientId;
            s.TenantId = actor.TenantId;
            s.CreatedBy = actor.UserName;
            s.CreatedAt = DateTime.UtcNow;
            await settings.CreateAsync(s, ct);
        }
        else
        {
            await settings.UpdateAsync(s.Id, s, ct);
        }

        await log.LogAsync("InventoryExpirySettings", s.Id!, "Expiry alerts", EventAction.Updated, ct);
        return Results.Ok(ExpirySettingsResponse.From(s));
    }

    // ================================================================ writes

    public static async Task<IResult> CreateAsync(SaveExpiryRequest request, IExpiryRecordRepository records, IExpirySettingsRepository settings,
        IInventoryItemRepository items, IItemBatchRepository batches, IItemSerialRepository serials, IStockBalanceRepository balances, IWarehouseRepository warehouses,
        IStorageBinRepository bins, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);

        var item = await items.GetByIdAsync(request.ItemId!.Trim(), ct);
        if (!actor.CanSee(item) || item!.IsDeleted) return Problem(400, "Item not found.");
        var (warehouse, bin, placeError) = await WarehouseBinAsync(request.WarehouseId!, request.BinId!, item.ClientId, warehouses, bins, ct);
        if (placeError is not null) return placeError;

        var record = new ExpiryRecord
        {
            ItemId = item.Id, ItemCode = item.ItemCode, ItemName = item.ItemName, ClientId = item.ClientId, TenantId = item.TenantId, CreatedBy = actor.UserName,
            CreatedAt = DateTime.UtcNow, Status = RecordStatuses.Active,
        };
        Apply(record, request, warehouse!, bin!);
        record.BatchId = await LinkBatchAsync(item, record, batches, actor, ct);
        record.History.Add(new ExpiryEvent { Action = "Recorded", Quantity = record.AvailableQty, ExpiryDate = record.ExpiryDate, By = actor.UserName, At = DateTime.UtcNow });

        try
        {
            await records.CreateAsync(record, ct);
        }
        catch (MongoWriteException exception) when (IsDuplicateKey(exception))
        {
            return Problem(409, $"Batch {record.BatchNo} of {item.ItemCode} is already recorded at {warehouse!.Code} / {bin!.Code}.");
        }

        await log.LogAsync("InventoryExpiry", record.Id, $"{record.ItemCode}/{record.BatchNo}", EventAction.Created, ct);
        var view = (await ViewsAsync([record], new Stores(records, settings, items, batches, serials, balances), actor, ct)).Single();
        return Results.Created($"{Root}/{record.Id}", view);
    }

    /// <summary>Edits a recorded lot. Once a disposition posted stock entries, the item, batch and place are fixed.</summary>
    public static async Task<IResult> UpdateAsync(string id, SaveExpiryRequest request, IExpiryRecordRepository records, IExpirySettingsRepository settings,
        IInventoryItemRepository items, IItemBatchRepository batches, IItemSerialRepository serials, IStockBalanceRepository balances, IWarehouseRepository warehouses,
        IStorageBinRepository bins, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);

        var record = await records.GetByIdAsync(id, ct);
        if (!actor.CanSee(record)) return NotFound("Expiry item");
        var item = await items.GetByIdAsync(request.ItemId!.Trim(), ct);
        if (!actor.CanSee(item) || item!.ClientId != record!.ClientId) return Problem(400, "Item not found.");
        var (warehouse, bin, placeError) = await WarehouseBinAsync(request.WarehouseId!, request.BinId!, item.ClientId, warehouses, bins, ct);
        if (placeError is not null) return placeError;

        var before = (record.ItemId, record.BatchNo, record.WarehouseId, record.BinId, record.ExpiryDate, record.AvailableQty);
        if (record.TransactionIds.Count > 0 && (before.ItemId, before.BatchNo, before.WarehouseId, before.BinId)
            != (item.Id, Text.Clean(request.BatchNo)!.ToUpperInvariant(), warehouse!.Id, bin!.Id))
        {
            return Problem(409, $"Batch {record.BatchNo} has stock entries from its disposition; its item, batch and place cannot change.");
        }

        (record.ItemId, record.ItemCode, record.ItemName) = (item.Id, item.ItemCode, item.ItemName);
        Apply(record, request, warehouse!, bin!);
        record.BatchId = await LinkBatchAsync(item, record, batches, actor, ct);
        if (before != (record.ItemId, record.BatchNo, record.WarehouseId, record.BinId, record.ExpiryDate, record.AvailableQty))
        {
            record.History.Add(new ExpiryEvent { Action = "Updated", Quantity = record.AvailableQty, ExpiryDate = record.ExpiryDate, By = actor.UserName,
                At = DateTime.UtcNow });
        }

        record.UpdatedBy = actor.UserName;
        record.UpdatedAt = DateTime.UtcNow;
        try
        {
            await records.UpdateAsync(record.Id, record, ct);
        }
        catch (MongoWriteException exception) when (IsDuplicateKey(exception))
        {
            return Problem(409, $"Batch {record.BatchNo} of {item.ItemCode} is already recorded at {warehouse!.Code} / {bin!.Code}.");
        }

        await log.LogAsync("InventoryExpiry", record.Id, $"{record.ItemCode}/{record.BatchNo}", EventAction.Updated, ct);
        return Results.Ok((await ViewsAsync([record], new Stores(records, settings, items, batches, serials, balances), actor, ct)).Single());
    }

    /// <summary>Removes a lot recorded by mistake. One whose disposition posted stock entries is kept for the audit trail.</summary>
    public static async Task<IResult> DeleteAsync(string id, IExpiryRecordRepository records, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var record = await records.GetByIdAsync(id, ct);
        if (!actor.CanSee(record)) return NotFound("Expiry item");
        if (record!.TransactionIds.Count > 0)
        {
            return Problem(409, $"Batch {record.BatchNo} was {record.Disposition.ToLowerInvariant()} with stock entries and is kept for the audit trail.");
        }

        await records.DeleteAsync(id, ct);
        await log.LogAsync("InventoryExpiry", id, $"{record.ItemCode}/{record.BatchNo}", EventAction.Deleted, ct);
        return Results.NoContent();
    }

    /// <summary>
    /// Dispose / Return post a Scrap / Adjustment Out on the ledger when the ledger holds the lot (otherwise they lower
    /// the recorded quantity). Extend moves the expiry date (and the batch's). Quarantine / Reopen set the batch status.
    /// </summary>
    public static async Task<IResult> ActAsync(string id, ExpiryActionRequest request, IExpiryRecordRepository records, IExpirySettingsRepository settings,
        IInventoryItemRepository items, IItemBatchRepository batches, IItemSerialRepository serials, IStockBalanceRepository balances, StockLedger ledger,
        InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var record = await records.GetByIdAsync(id, ct);
        if (!actor.CanSee(record)) return NotFound("Expiry item");
        var action = Actions.FirstOrDefault(a => Text.Is(a, request.Action) || (a == "Return" && Text.Is(request.Action, ExpiryDispositions.Returned)));
        if (action is null) return Invalid(new() { ["Action"] = [$"Action must be one of: {string.Join(", ", Actions)}."] });

        var stores = new Stores(records, settings, items, batches, serials, balances);
        var view = (await ViewsAsync([record!], stores, actor, ct)).Single();
        var batch = record!.BatchId is null ? null : await batches.GetByIdAsync(record.BatchId, ct);
        var remarks = Text.Clean(request.Remarks);
        var entry = new ExpiryEvent { Action = action, Remarks = remarks, By = actor.UserName, At = DateTime.UtcNow };

        switch (action)
        {
            case "Dispose" or "Return":
            {
                if (record.Disposition is ExpiryDispositions.Disposed or ExpiryDispositions.Returned && view.AvailableQty <= 1e-9)
                {
                    return Problem(409, $"Batch {record.BatchNo} at {view.Location} has nothing left.");
                }

                var quantity = request.Quantity ?? view.AvailableQty;
                if (quantity <= 0) return Invalid(new() { ["Quantity"] = ["Quantity must be more than zero."] });
                if (quantity > view.AvailableQty + 1e-9) return Problem(409, $"Only {view.AvailableQty} {view.Uom} of batch {record.BatchNo} is available at {view.Location}.");

                if (view.FromLedger)
                {
                    var type = action == "Dispose" ? StockTransactionTypes.Scrap : StockTransactionTypes.AdjustmentOut;
                    var posted = await ledger.PostAsync(new PostStockTransactionRequest(type, record.ItemId, null, quantity, null, record.WarehouseId, null, record.BinId,
                        null, null, null, null, null, record.BatchNo, "Expiry", record.Id, record.BatchNo, SourceModule, $"{record.Id}:{record.History.Count}", null,
                        action == "Return" ? batch?.Supplier : null, action == "Dispose" ? "Expired stock disposed" : "Expired stock returned to supplier", remarks, null,
                        record.ClientId), actor, ct);
                    if (!posted.Ok) return Problem(posted.StatusCode, posted.Error ?? "The stock entry was refused.", posted.Detail);
                    record.TransactionIds.Add(posted.Value!.Id);
                    entry.TransactionNumber = posted.Value.TransactionNumber;
                }
                else
                {
                    record.AvailableQty = Math.Max(0, record.AvailableQty - quantity);
                }

                entry.Quantity = quantity;
                record.Disposition = action == "Dispose" ? ExpiryDispositions.Disposed : ExpiryDispositions.Returned;
                break;
            }

            case "Extend":
            {
                if (request.NewExpiryDate is not { } date) return Invalid(new() { ["NewExpiryDate"] = ["New Expiry Date is required to extend."] });
                var day = Day(date);
                if (day <= record.ExpiryDate) return Invalid(new() { ["NewExpiryDate"] = [$"New Expiry Date must be after {record.ExpiryDate:dd MMM yyyy}."] });
                if (remarks is null) return Invalid(new() { ["Remarks"] = ["Give the reason (e.g. re-test result) for extending the expiry."] });
                record.ExpiryDate = day;
                entry.ExpiryDate = day;
                record.Disposition = ExpiryDispositions.Extended;
                if (batch is not null)
                {
                    batch.ExpiryDate = day;
                    if (batch.Status == BatchStatuses.Quarantine) batch.Status = BatchStatuses.Active;
                    await batches.UpdateAsync(batch.Id, batch, ct);
                }

                break;
            }

            case "Quarantine":
                record.Disposition = ExpiryDispositions.Quarantined;
                if (batch is not null)
                {
                    batch.Status = BatchStatuses.Quarantine;
                    await batches.UpdateAsync(batch.Id, batch, ct);
                }

                break;

            default: // Reopen
                if (record.Disposition is ExpiryDispositions.Disposed or ExpiryDispositions.Returned && view.AvailableQty <= 1e-9)
                {
                    // Restore to Active: what the disposal or return took comes back.
                    var taken = record.History.LastOrDefault(e => e.Action is "Dispose" or "Return");
                    if (taken?.TransactionNumber is not null)
                    {
                        var reversed = await ledger.ReverseAsync(record.TransactionIds[^1], $"Batch {record.BatchNo} restored to active stock", actor, ct);
                        if (!reversed.Ok) return Problem(reversed.StatusCode, reversed.Error ?? "The stock entry could not be reversed.", reversed.Detail);
                        entry.TransactionNumber = reversed.Value!.TransactionNumber;
                    }
                    else
                    {
                        record.AvailableQty += taken?.Quantity ?? 0;
                    }

                    entry.Quantity = taken?.Quantity;
                }

                record.Disposition = ExpiryDispositions.Open;
                if (batch is { Status: BatchStatuses.Quarantine })
                {
                    batch.Status = BatchStatuses.Active;
                    await batches.UpdateAsync(batch.Id, batch, ct);
                }

                break;
        }

        record.History.Add(entry);
        record.UpdatedBy = actor.UserName;
        record.UpdatedAt = DateTime.UtcNow;
        await records.UpdateAsync(record.Id, record, ct);
        await log.LogDetailedAsync("InventoryExpiry", record.Id, $"{record.ItemCode}/{record.BatchNo}", EventAction.Updated, $"{action}{(remarks is null ? "" : $": {remarks}")}",
            ct);
        return Results.Ok((await ViewsAsync([record], stores, actor, ct)).Single());
    }

    /// <summary>
    /// Brings in every lot the ledger holds whose batch has an expiry date: adds a record for each new batch + bin, and
    /// moves the expiry date of existing open records to the batch's.
    /// </summary>
    public static async Task<IResult> SyncAsync(IExpiryRecordRepository records, IInventoryItemRepository items, IItemBatchRepository batches,
        IStockBalanceRepository balances, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var batchRows = await batches.FindAsync(actor.Filter<ItemBatch>() & Builders<ItemBatch>.Filter.Ne(x => x.ExpiryDate, null), cancellationToken: ct);
        var byKey = batchRows.ToLookup(b => (b.ItemId, b.BatchNo));
        var stock = await balances.FindAsync(actor.Filter<StockBalance>() & Builders<StockBalance>.Filter.Ne(x => x.BatchNo, string.Empty)
            & Builders<StockBalance>.Filter.Gt(x => x.QuantityOnHand, 0), cancellationToken: ct);
        var existing = (await records.FindAsync(actor.Filter<ExpiryRecord>(), cancellationToken: ct))
            .ToDictionary(r => (r.ClientId, r.ItemId, r.BatchNo, r.WarehouseId, r.BinId));
        var itemRows = (await items.FindAsync(Builders<InventoryItem>.Filter.In(x => x.Id, stock.Select(s => s.ItemId).Distinct()), cancellationToken: ct))
            .ToDictionary(i => i.Id);
        int added = 0, updated = 0, skipped = 0;

        foreach (var balance in stock)
        {
            var batch = byKey[(balance.ItemId, balance.BatchNo)].FirstOrDefault(b => b.ClientId == balance.ClientId);
            if (batch is null || string.IsNullOrEmpty(balance.BinId) || !itemRows.TryGetValue(balance.ItemId, out var item))
            {
                skipped++;
                continue;
            }

            if (existing.TryGetValue((balance.ClientId, balance.ItemId, balance.BatchNo, balance.WarehouseId, balance.BinId), out var record))
            {
                if (record.Disposition == ExpiryDispositions.Open && record.ExpiryDate != batch.ExpiryDate!.Value)
                {
                    record.ExpiryDate = batch.ExpiryDate.Value;
                    record.History.Add(new ExpiryEvent { Action = "Synced", ExpiryDate = record.ExpiryDate, By = actor.UserName, At = DateTime.UtcNow });
                    record.UpdatedBy = actor.UserName;
                    record.UpdatedAt = DateTime.UtcNow;
                    await records.UpdateAsync(record.Id, record, ct);
                    updated++;
                }

                continue;
            }

            record = new ExpiryRecord
            {
                ItemId = item.Id, ItemCode = item.ItemCode, ItemName = item.ItemName, BatchId = batch.Id, BatchNo = batch.BatchNo, ExpiryDate = batch.ExpiryDate!.Value,
                AvailableQty = balance.QuantityAvailable, WarehouseId = balance.WarehouseId, WarehouseCode = balance.WarehouseCode, BinId = balance.BinId,
                BinCode = balance.BinCode, ClientId = balance.ClientId, TenantId = item.TenantId, Status = RecordStatuses.Active, CreatedBy = actor.UserName,
                CreatedAt = DateTime.UtcNow,
            };
            record.History.Add(new ExpiryEvent { Action = "Synced", Quantity = record.AvailableQty, ExpiryDate = record.ExpiryDate, By = actor.UserName, At = DateTime.UtcNow });
            await records.CreateAsync(record, ct);
            existing[(record.ClientId, record.ItemId, record.BatchNo, record.WarehouseId, record.BinId)] = record;
            added++;
        }

        if (added + updated > 0) await log.LogDetailedAsync("InventoryExpiry", "sync", "Expiry sync", EventAction.Updated, $"{added} added, {updated} updated", ct);
        return Results.Ok(new ExpirySyncResult(added, updated, skipped));
    }

    // ================================================================ helpers

    private static DateTime Day(DateTime value) => DateTime.SpecifyKind(value.Date, DateTimeKind.Utc);

    private static bool IsOpen(string disposition) => disposition is ExpiryDispositions.Open or ExpiryDispositions.Extended or ExpiryDispositions.Quarantined;

    private static List<string> Clean(IEnumerable<string> values) =>
        values.Select(Text.Clean).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>A CSV cell; text that a spreadsheet would run as a formula (=, +, -, @) is prefixed with an apostrophe.</summary>
    private static string Csv(string? value)
    {
        if (value is null) return string.Empty;
        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) return value;
        var formula = value.Length > 0 && value[0] is '=' or '+' or '-' or '@';
        return formula || value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? $"\"{(formula ? "'" : "")}{value.Replace("\"", "\"\"")}\"" : value;
    }

    private static void Apply(ExpiryRecord record, SaveExpiryRequest request, Warehouse warehouse, StorageBin bin)
    {
        record.BatchNo = Text.Clean(request.BatchNo)!.ToUpperInvariant();
        record.ExpiryDate = Day(request.ExpiryDate!.Value);
        record.AvailableQty = request.AvailableQty!.Value;
        (record.WarehouseId, record.WarehouseCode, record.BinId, record.BinCode) = (warehouse.Id, warehouse.Code, bin.Id, bin.Code);
        record.Remarks = Text.Clean(request.Remarks);
    }

    /// <summary>For a batch-tracked item, the record's batch: created if new, else given the recorded expiry date.</summary>
    private static async Task<string?> LinkBatchAsync(InventoryItem item, ExpiryRecord record, IItemBatchRepository batches, InventoryActor actor, CancellationToken ct)
    {
        if (!item.BatchTracked) return null;
        var batch = await batches.FindOneAsync(Builders<ItemBatch>.Filter.Eq(x => x.ClientId, item.ClientId) & Builders<ItemBatch>.Filter.Eq(x => x.ItemId, item.Id)
            & Builders<ItemBatch>.Filter.Eq(x => x.BatchNo, record.BatchNo), ct);
        if (batch is null)
        {
            batch = new ItemBatch
            {
                ItemId = item.Id, ItemCode = item.ItemCode, ItemName = item.ItemName, BatchNo = record.BatchNo, ExpiryDate = record.ExpiryDate,
                ReceivedQty = record.AvailableQty, AvailableQty = record.AvailableQty, Supplier = item.PreferredSupplier, Status = BatchStatuses.Active,
                Remarks = "Created from Expiry Management", ClientId = item.ClientId, TenantId = item.TenantId, CreatedBy = actor.UserName, CreatedAt = DateTime.UtcNow,
            };
            try
            {
                await batches.CreateAsync(batch, ct);
            }
            catch (MongoWriteException exception) when (IsDuplicateKey(exception))
            {
                batch = await batches.FindOneAsync(Builders<ItemBatch>.Filter.Eq(x => x.ClientId, item.ClientId) & Builders<ItemBatch>.Filter.Eq(x => x.ItemId, item.Id)
                    & Builders<ItemBatch>.Filter.Eq(x => x.BatchNo, record.BatchNo), ct);
            }
        }
        else if (batch.ExpiryDate != record.ExpiryDate)
        {
            batch.ExpiryDate = record.ExpiryDate;
            batch.UpdatedBy = actor.UserName;
            batch.UpdatedAt = DateTime.UtcNow;
            await batches.UpdateAsync(batch.Id, batch, ct);
        }

        return batch?.Id;
    }

    private static async Task<ExpirySettings> SettingsAsync(IExpirySettingsRepository settings, InventoryActor actor, CancellationToken ct) =>
        await settings.FindOneAsync(Builders<ExpirySettings>.Filter.Eq(x => x.ClientId, actor.ClientId), ct) ?? new ExpirySettings();

    private static async Task<List<ExpiryItemResponse>> FilteredAsync(Stores stores, InventoryActor actor, string? search, string? warehouseId, string? state,
        string? disposition, string? category, string? itemId, CancellationToken ct)
    {
        var filter = actor.Filter<ExpiryRecord>();
        if (Text.Clean(warehouseId) is { } w && !Text.Is(w, "All")) filter &= Builders<ExpiryRecord>.Filter.Eq(x => x.WarehouseId, w);
        if (Text.Clean(itemId) is { } i) filter &= Builders<ExpiryRecord>.Filter.Eq(x => x.ItemId, i);
        var records = await stores.Records.FindAsync(filter, Builders<ExpiryRecord>.Sort.Ascending(x => x.ExpiryDate).Ascending(x => x.ItemCode), cancellationToken: ct);

        // Searching a serial number finds its batch.
        var pattern = Text.Search(search);
        var serialBatches = new HashSet<string>();
        if (pattern is not null && records.Count > 0)
        {
            var serials = await stores.Serials.FindAsync(actor.Filter<ItemSerial>() & Builders<ItemSerial>.Filter.Regex(x => x.SerialNumber,
                new MongoDB.Bson.BsonRegularExpression(System.Text.RegularExpressions.Regex.Escape(search!.Trim()), "i")), limit: 500, cancellationToken: ct);
            serialBatches.UnionWith(serials.Select(s => s.BatchId));
        }

        return (await ViewsAsync(records, stores, actor, ct))
            .Where(r => pattern is null || Text.Matches(pattern, r.ItemCode, r.ItemName, r.Specification, r.BatchNo) || (r.BatchId is not null && serialBatches.Contains(r.BatchId)))
            .Where(r => Text.Clean(state) is not { } s || Text.Is(s, "All") || Text.Is(r.ExpiryState, s))
            .Where(r => Text.Clean(disposition) is not { } d || Text.Is(d, "All") || Text.Is(r.Disposition, d))
            .Where(r => Text.Clean(category) is not { } c || Text.Is(c, "All") || Text.Is(r.Category, c))
            .ToList();
    }

    private static async Task<List<ExpiryItemResponse>> ViewsAsync(IReadOnlyList<ExpiryRecord> records, Stores stores, InventoryActor actor, CancellationToken ct)
    {
        if (records.Count == 0) return [];
        var settings = await SettingsAsync(stores.Settings, actor, ct);
        var itemIds = records.Select(r => r.ItemId).Distinct().ToList();
        var items = (await stores.Items.FindAsync(Builders<InventoryItem>.Filter.In(x => x.Id, itemIds), cancellationToken: ct)).ToDictionary(x => x.Id);
        var stock = (await stores.Balances.FindAsync(Builders<StockBalance>.Filter.In(x => x.ItemId, itemIds) & Builders<StockBalance>.Filter.Ne(x => x.BatchNo, string.Empty),
            cancellationToken: ct)).ToDictionary(b => (b.ClientId, b.ItemId, b.BatchNo, b.WarehouseId, b.BinId));
        var batches = (await stores.Batches.FindAsync(Builders<ItemBatch>.Filter.In(x => x.Id, records.Select(r => r.BatchId).OfType<string>()), cancellationToken: ct))
            .ToDictionary(b => b.Id);
        var today = DateTime.UtcNow.Date;

        return records.Select(r =>
        {
            items.TryGetValue(r.ItemId, out var item);
            var inLedger = item?.BatchTracked == true && stock.TryGetValue((r.ClientId, r.ItemId, r.BatchNo, r.WarehouseId, r.BinId), out var balance) ? balance : null;
            var available = inLedger?.QuantityAvailable ?? r.AvailableQty;
            var unitCost = inLedger is { AverageCost: > 0 } ? inLedger.AverageCost : item?.UnitCost ?? 0;
            var days = (int)(r.ExpiryDate.Date - today).TotalDays;
            var state = ExpiryStates.Of(days, settings);
            var disposition = r.Disposition == ExpiryDispositions.Open && state == ExpiryStates.Expired && settings.AutoQuarantineExpired
                ? ExpiryDispositions.Quarantined
                : r.Disposition;
            var batch = r.BatchId is null ? null : batches.GetValueOrDefault(r.BatchId);
            return new ExpiryItemResponse(r.Id, r.ItemId, r.ItemCode, item?.ItemName ?? r.ItemName, item?.Description, item?.Category,
                ItemDisplayStatuses.IconOf(item?.Category), item?.Uom, r.BatchId, r.BatchNo, r.ExpiryDate, days, state, available, unitCost,
                Math.Round(available * unitCost, 2), inLedger is not null, r.WarehouseId, r.WarehouseCode, r.BinId, r.BinCode, $"{r.WarehouseCode} / {r.BinCode}",
                disposition, batch?.Supplier, r.Remarks, r.History, r.CreatedBy, r.CreatedAt, r.UpdatedBy, r.UpdatedAt);
        }).ToList();
    }
}
