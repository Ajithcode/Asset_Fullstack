using MongoDB.Driver;
using A360.Domain.Entities;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;
using A360.Repository.Activity;
using static A360.Inventory.Api.Endpoints.EndpointSupport;

namespace A360.Inventory.Api.Ledger;

/// <summary>
/// Integration with WO &amp; WIP: material requests from maintenance work orders and WIP jobs, approved into Issues or
/// Reservations on the stock ledger; direct posting of issues, consumption and returns against a WO / job; and the
/// views over the ledger entries and reservations that carry a WO / WIP reference.
/// </summary>
public sealed class WoWipIntegration(
    IMaterialRequestRepository requests,
    IInventoryItemRepository items,
    IStockBalanceRepository balances,
    IStockTransactionRepository transactions,
    IStockReservationRepository reservations,
    StockLedger ledger,
    InventoryNumbers numbers,
    IEventLogger log)
{
    private static readonly string[] LedgerTypes = [StockTransactionTypes.Issue, StockTransactionTypes.Consumption, StockTransactionTypes.Return];

    // ================================================================ material requests

    public async Task<List<MaterialRequestResponse>> RequestsAsync(InventoryActor actor, string? source, string? status, string? search, CancellationToken ct)
    {
        var filter = actor.Filter<MaterialRequest>();
        if (IntegrationSources.Parse(source) is { } s) filter &= Builders<MaterialRequest>.Filter.Eq(x => x.Source, s);
        if (Text.Clean(status) is { } st && !Text.Is(st, "All")) filter &= Builders<MaterialRequest>.Filter.Eq(x => x.RequestStatus,
            MaterialRequestStatuses.All.FirstOrDefault(v => Text.Is(v, st)) ?? st);
        var pattern = Text.Search(search);
        return (await requests.FindAsync(filter, Builders<MaterialRequest>.Sort.Descending(x => x.RequestDate).Descending(x => x.RequestNumber), cancellationToken: ct))
            .Where(r => Text.Matches(pattern, r.RequestNumber, r.ReferenceNumber, r.AssetJob, r.Stage, r.WorkCell, r.ItemCode, r.ItemName, r.RequestedBy))
            .Select(MaterialRequestResponse.From)
            .ToList();
    }

    public async Task<MaterialRequest?> FindAsync(string id, InventoryActor actor, CancellationToken ct)
    {
        var request = await requests.GetByIdAsync(id, ct);
        return actor.CanSee(request) ? request : null;
    }

    /// <summary>Creates a Pending request; one with an ExternalReference already used for the source returns that one (200).</summary>
    public async Task<IResult> CreateAsync(SaveMaterialRequest form, InventoryActor actor, CancellationToken ct)
    {
        var errors = form.Validate();
        if (errors.Count > 0) return Invalid(errors);
        var source = IntegrationSources.Parse(form.Source)!;
        var external = Text.Clean(form.ExternalReference);
        if (external is not null && await requests.FindOneAsync(actor.Filter<MaterialRequest>() & Builders<MaterialRequest>.Filter.Eq(x => x.Source, source)
                & Builders<MaterialRequest>.Filter.Eq(x => x.ExternalReference, external), ct) is { } existing)
        {
            return Results.Ok(MaterialRequestResponse.From(existing));
        }

        var item = await ItemAsync(form.ItemId, form.ItemCode, actor, ct);
        if (item is null) return Problem(400, "Item not found.");
        var request = new MaterialRequest
        {
            RequestNumber = await numbers.MaterialRequestAsync(source, item.ClientId, ct), Source = source, RequestDate = DateTime.UtcNow, ExternalReference = external,
            ClientId = item.ClientId, TenantId = item.TenantId, CreatedBy = actor.UserName, CreatedAt = DateTime.UtcNow, Status = RecordStatuses.Active,
        };
        await ApplyAsync(request, form, item, actor, ct);
        try
        {
            await requests.CreateAsync(request, ct);
        }
        catch (MongoWriteException exception) when (IsDuplicateKey(exception) && external is not null)
        {
            var first = await requests.FindOneAsync(actor.Filter<MaterialRequest>() & Builders<MaterialRequest>.Filter.Eq(x => x.Source, source)
                & Builders<MaterialRequest>.Filter.Eq(x => x.ExternalReference, external), ct);
            return Results.Ok(MaterialRequestResponse.From(first!));
        }

        await log.LogAsync("InventoryMaterialRequest", request.Id, request.RequestNumber, EventAction.Created, ct);
        return Results.Created($"/api/inventory/integration-wo-wip/material-requests/{request.Id}", MaterialRequestResponse.From(request));
    }

    public async Task<IResult> UpdateAsync(string id, SaveMaterialRequest form, InventoryActor actor, CancellationToken ct)
    {
        var errors = form.Validate();
        if (errors.Count > 0) return Invalid(errors);
        var request = await FindAsync(id, actor, ct);
        if (request is null) return NotFound("Material request");
        if (request.RequestStatus != MaterialRequestStatuses.Pending) return Problem(409, $"{request.RequestNumber} is {request.RequestStatus}; only a pending request can be edited.");
        if (IntegrationSources.Parse(form.Source) != request.Source) return Problem(409, $"{request.RequestNumber} is a {request.Source} request; its source cannot change.");

        var item = await ItemAsync(form.ItemId, form.ItemCode, actor, ct);
        if (item is null || item.ClientId != request.ClientId) return Problem(400, "Item not found.");
        await ApplyAsync(request, form, item, actor, ct);
        request.UpdatedBy = actor.UserName;
        request.UpdatedAt = DateTime.UtcNow;
        await requests.UpdateAsync(request.Id, request, ct);
        await log.LogAsync("InventoryMaterialRequest", request.Id, request.RequestNumber, EventAction.Updated, ct);
        return Results.Ok(MaterialRequestResponse.From(request));
    }

    /// <summary>Deletes a pending or rejected request; an approved one posted stock and is kept.</summary>
    public async Task<IResult> DeleteAsync(string id, InventoryActor actor, CancellationToken ct)
    {
        var request = await FindAsync(id, actor, ct);
        if (request is null) return NotFound("Material request");
        if (request.RequestStatus == MaterialRequestStatuses.Approved)
        {
            return Problem(409, $"{request.RequestNumber} was approved and posted {request.TransactionNumber ?? request.ReservationNumber}; it is kept.");
        }

        await requests.DeleteAsync(request.Id, ct);
        await log.LogAsync("InventoryMaterialRequest", request.Id, request.RequestNumber, EventAction.Deleted, ct);
        return Results.NoContent();
    }

    /// <summary>Approve: posts the Issue or Reservation against the WO / job. If the ledger refuses (e.g. short stock), the request stays Pending.</summary>
    public async Task<IResult> ApproveAsync(string id, DecideMaterialRequest decision, InventoryActor actor, CancellationToken ct)
    {
        var request = await FindAsync(id, actor, ct);
        if (request is null) return NotFound("Material request");
        if (request.RequestStatus != MaterialRequestStatuses.Pending) return Problem(409, $"{request.RequestNumber} is already {request.RequestStatus}.");

        var (place, shortage) = await PickAsync(request.ItemId, request.Quantity, request.WarehouseId, request.BinId, request.BatchNo, request.ClientId, ct);
        if (place is null) return Problem(409, shortage!);
        var (referenceType, sourceModule) = IntegrationSources.Ledger(request.Source);
        var postedBy = request.WorkCell ?? request.RequestedBy;

        if (request.PostAs == MaterialPostTypes.Reservation)
        {
            var held = await ledger.ReserveAsync(new CreateReservationRequest(request.ItemId, null, place.WarehouseId, null, Bin(place), null, Batch(place), request.Quantity,
                referenceType, request.ReferenceId, request.ReferenceNumber, sourceModule, request.RequestNumber, request.RequiredBy, postedBy,
                Text.Clean(decision.Comment) ?? request.Remarks, request.ClientId), actor, ct);
            if (!held.Ok) return Problem(held.StatusCode, held.Error ?? "The reservation was refused.", held.Detail);
            (request.ReservationId, request.ReservationNumber) = (held.Value!.Id, held.Value.ReservationNumber);
        }
        else
        {
            var posted = await ledger.PostAsync(new PostStockTransactionRequest(StockTransactionTypes.Issue, request.ItemId, null, request.Quantity, null, place.WarehouseId, null,
                Bin(place), null, null, null, null, null, Batch(place), referenceType, request.ReferenceId, request.ReferenceNumber, sourceModule, request.RequestNumber, null,
                null, $"Material request {request.RequestNumber}", Text.Clean(decision.Comment) ?? request.Remarks, null, request.ClientId, postedBy), actor, ct);
            if (!posted.Ok) return Problem(posted.StatusCode, posted.Error ?? "The issue was refused.", posted.Detail);
            (request.TransactionId, request.TransactionNumber, request.UnitCost) = (posted.Value!.Id, posted.Value.TransactionNumber, posted.Value.UnitCost);
        }

        (request.WarehouseId, request.BinId, request.BatchNo) = (place.WarehouseId, Bin(place), Batch(place));
        return await DecideAsync(request, MaterialRequestStatuses.Approved, decision.Comment, actor, ct);
    }

    public async Task<IResult> RejectAsync(string id, DecideMaterialRequest decision, InventoryActor actor, CancellationToken ct)
    {
        var request = await FindAsync(id, actor, ct);
        if (request is null) return NotFound("Material request");
        if (request.RequestStatus != MaterialRequestStatuses.Pending) return Problem(409, $"{request.RequestNumber} is already {request.RequestStatus}.");
        if (Text.Clean(decision.Comment) is null) return Invalid(new() { ["Comment"] = ["Give the reason for rejecting the request."] });
        return await DecideAsync(request, MaterialRequestStatuses.Rejected, decision.Comment, actor, ct);
    }

    /// <summary>Issues (part of) the reservation an approved Reservation request holds.</summary>
    public async Task<IResult> IssueReservedAsync(string id, IssueMaterialRequest form, InventoryActor actor, CancellationToken ct)
    {
        var request = await FindAsync(id, actor, ct);
        if (request is null) return NotFound("Material request");
        if (request.ReservationId is null) return Problem(409, $"{request.RequestNumber} holds no reservation.");
        var reservation = await reservations.GetByIdAsync(request.ReservationId, ct);
        if (reservation is null || !ReservationStatuses.IsOpen(reservation.Status)) return Problem(409, $"{request.ReservationNumber} is no longer open.");

        var (_, sourceModule) = IntegrationSources.Ledger(request.Source);
        var issued = await ledger.IssueReservationAsync(reservation.Id, new IssueReservationRequest(form.Quantity, StockTransactionTypes.Issue, sourceModule,
            $"{request.RequestNumber}:issue:{reservation.QuantityIssued}", Text.Clean(form.Remarks)), actor, ct);
        if (!issued.Ok) return Problem(issued.StatusCode, issued.Error ?? "The issue was refused.", issued.Detail);
        if (Text.Clean(form.PostedBy) is { } by)
        {
            issued.Value!.PostedBy = by;
            await transactions.UpdateAsync(issued.Value.Id, issued.Value, ct);
        }

        (request.TransactionId, request.TransactionNumber) = (issued.Value!.Id, issued.Value.TransactionNumber);
        request.UpdatedBy = actor.UserName;
        request.UpdatedAt = DateTime.UtcNow;
        await requests.UpdateAsync(request.Id, request, ct);
        return Results.Ok(MaterialRequestResponse.From(request));
    }

    private async Task<IResult> DecideAsync(MaterialRequest request, string status, string? comment, InventoryActor actor, CancellationToken ct)
    {
        request.RequestStatus = status;
        (request.DecidedBy, request.DecidedAt, request.DecisionComment) = (actor.UserName, DateTime.UtcNow, Text.Clean(comment));
        request.UpdatedBy = actor.UserName;
        request.UpdatedAt = DateTime.UtcNow;
        await requests.UpdateAsync(request.Id, request, ct);
        await log.LogDetailedAsync("InventoryMaterialRequest", request.Id, request.RequestNumber, status == MaterialRequestStatuses.Approved ? EventAction.Approved
            : EventAction.Rejected, request.TransactionNumber ?? request.ReservationNumber ?? request.DecisionComment, ct);
        return Results.Ok(MaterialRequestResponse.From(request));
    }

    private async Task ApplyAsync(MaterialRequest r, SaveMaterialRequest f, InventoryItem item, InventoryActor actor, CancellationToken ct)
    {
        r.ReferenceNumber = Text.Clean(f.ReferenceNo)!.ToUpperInvariant();
        r.ReferenceId = Text.Clean(f.ReferenceId);
        r.AssetJob = Text.Clean(f.AssetJob);
        r.Stage = Text.Clean(f.Stage);
        r.WorkCell = Text.Clean(f.WorkCell);
        (r.ItemId, r.ItemCode, r.ItemName, r.Uom) = (item.Id, item.ItemCode, item.ItemName, item.Uom);
        r.Quantity = f.Quantity!.Value;
        r.PostAs = MaterialPostTypes.All.FirstOrDefault(v => Text.Is(v, f.PostAs)) ?? MaterialPostTypes.Issue;
        (r.WarehouseId, r.BinId, r.BatchNo) = (Text.Clean(f.WarehouseId), Text.Clean(f.BinId), Text.Clean(f.BatchNo));
        r.RequiredBy = f.RequiredBy is { } by ? DateTime.SpecifyKind(by.Date, DateTimeKind.Utc) : null;
        r.RequestedBy = Text.Clean(f.RequestedBy) ?? r.RequestedBy ?? actor.UserName;
        r.Remarks = Text.Clean(f.Remarks);
        var stock = await balances.FindAsync(Builders<StockBalance>.Filter.Eq(x => x.ItemId, item.Id), cancellationToken: ct);
        var onHand = stock.Sum(b => b.QuantityOnHand);
        r.UnitCost = onHand > 0 ? stock.Sum(b => b.QuantityOnHand * b.AverageCost) / onHand : item.UnitCost;
    }

    // ================================================================ direct posting

    /// <summary>Issue, Consumption or Return (unused) against a WO / WIP job, straight to the ledger.</summary>
    public async Task<IResult> PostAsync(PostIntegrationTransaction form, InventoryActor actor, CancellationToken ct)
    {
        var errors = Text.Errors();
        var source = IntegrationSources.Parse(form.Source);
        if (source is null) errors["Source"] = ["Source must be WO or WIP."];
        errors.Require("ReferenceNo", form.ReferenceNo, 60);
        var type = new string((form.TransactionType ?? "").Where(char.IsLetter).ToArray()).ToLowerInvariant() switch
        {
            "issue" => StockTransactionTypes.Issue,
            "consumption" or "consume" => StockTransactionTypes.Consumption,
            "return" or "returnunused" or "unused" => StockTransactionTypes.Return,
            _ => null,
        };
        if (type is null) errors["TransactionType"] = ["Transaction Type must be Issue, Consumption or Return (Unused)."];
        if (form.Quantity is not > 0) errors["Quantity"] = ["Quantity must be more than zero."];
        if (Text.Clean(form.ItemId) is null && Text.Clean(form.ItemCode) is null) errors["ItemId"] = ["Item is required."];
        if (errors.Count > 0) return Invalid(errors);

        var item = await ItemAsync(form.ItemId, form.ItemCode, actor, ct);
        if (item is null) return Problem(400, "Item not found.");
        var reference = Text.Clean(form.ReferenceNo)!.ToUpperInvariant();
        string? warehouse = Text.Clean(form.WarehouseId), bin = Text.Clean(form.BinId), batch = Text.Clean(form.BatchNo);

        if (type == StockTransactionTypes.Return)
        {
            if (warehouse is null)
            {
                // Back where the last issue to this WO / job came from.
                var last = (await transactions.FindAsync(Builders<StockTransaction>.Filter.Eq(x => x.ItemId, item.Id)
                        & Builders<StockTransaction>.Filter.Eq(x => x.ReferenceNumber, reference)
                        & Builders<StockTransaction>.Filter.In(x => x.TransactionType, [StockTransactionTypes.Issue, StockTransactionTypes.Consumption]),
                        Builders<StockTransaction>.Sort.Descending(x => x.TransactionDate), limit: 1, cancellationToken: ct)).FirstOrDefault();
                if (last is null) return Invalid(new() { ["WarehouseId"] = [$"Nothing was issued to {reference}; give the warehouse to return to."] });
                (warehouse, bin, batch) = (last.WarehouseId, last.BinId, batch ?? last.BatchNo);
            }
        }
        else if (bin is null || warehouse is null)
        {
            var (place, shortage) = await PickAsync(item.Id, form.Quantity!.Value, warehouse, bin, batch, item.ClientId, ct);
            if (place is null) return Problem(409, shortage!);
            (warehouse, bin, batch) = (place.WarehouseId, Bin(place), Batch(place));
        }

        var (referenceType, sourceModule) = IntegrationSources.Ledger(source!);
        var posted = await ledger.PostAsync(new PostStockTransactionRequest(type, item.Id, null, form.Quantity!.Value, null, warehouse, null, bin, null, null, null, null,
            null, batch, referenceType, Text.Clean(form.ReferenceId), reference, sourceModule, Text.Clean(form.ExternalReference), null, null,
            type == StockTransactionTypes.Return ? "Unused material returned" : null, Text.Clean(form.Remarks), form.TransactionDate, item.ClientId,
            Text.Clean(form.PostedBy)), actor, ct);
        if (!posted.Ok) return Problem(posted.StatusCode, posted.Error ?? "The posting was refused.", posted.Detail);

        var row = Row(posted.Value!, source!, null);
        return posted.Duplicate ? Results.Ok(row) : Results.Created($"/api/inventory/transactions/{posted.Value!.Id}", row);
    }

    // ================================================================ views

    public async Task<List<IntegrationTransactionRow>> TransactionsAsync(InventoryActor actor, string? type, string? source, string? status, DateTime? from,
        DateTime? to, string? search, CancellationToken ct)
    {
        var (start, end) = Range(from, to);
        var wantedSource = IntegrationSources.Parse(source);
        var rows = new List<IntegrationTransactionRow>();
        var linked = (await requests.FindAsync(actor.Filter<MaterialRequest>() & Builders<MaterialRequest>.Filter.Eq(x => x.RequestStatus, MaterialRequestStatuses.Approved),
            cancellationToken: ct));
        var byTransaction = linked.Where(r => r.TransactionId is not null).ToDictionary(r => r.TransactionId!, r => r.RequestNumber);
        var byReservation = linked.Where(r => r.ReservationId is not null).ToDictionary(r => r.ReservationId!, r => r.RequestNumber);

        var txFilter = actor.Filter<StockTransaction>() & Builders<StockTransaction>.Filter.In(x => x.TransactionType, LedgerTypes);
        if (start is not null) txFilter &= Builders<StockTransaction>.Filter.Gte(x => x.TransactionDate, start.Value);
        if (end is not null) txFilter &= Builders<StockTransaction>.Filter.Lt(x => x.TransactionDate, end.Value);
        foreach (var t in await transactions.FindAsync(txFilter, cancellationToken: ct))
        {
            if (IntegrationSources.Of(t.ReferenceType, t.SourceModule, t.ReferenceNumber) is not { } s || (wantedSource is not null && s != wantedSource)) continue;
            rows.Add(Row(t, s, byTransaction.GetValueOrDefault(t.Id)));
        }

        var rsvFilter = actor.Filter<StockReservation>();
        if (start is not null) rsvFilter &= Builders<StockReservation>.Filter.Gte(x => x.CreatedAt, start.Value);
        if (end is not null) rsvFilter &= Builders<StockReservation>.Filter.Lt(x => x.CreatedAt, end.Value);
        var held = (await reservations.FindAsync(rsvFilter, cancellationToken: ct))
            .Select(r => (R: r, S: IntegrationSources.Of(r.ReferenceType, r.SourceModule, r.ReferenceNumber)))
            .Where(x => x.S is not null && (wantedSource is null || x.S == wantedSource)).ToList();
        var costs = (await items.FindAsync(Builders<InventoryItem>.Filter.In(x => x.Id, held.Select(x => x.R.ItemId).Distinct()), cancellationToken: ct))
            .ToDictionary(i => i.Id, i => i.UnitCost);
        foreach (var (r, s) in held)
        {
            var cost = costs.GetValueOrDefault(r.ItemId);
            var state = r.Status switch { ReservationStatuses.Issued => "Issued", ReservationStatuses.Released => "Released", _ => "Reserved" };
            rows.Add(new IntegrationTransactionRow(r.Id, "Reservation", r.CreatedAt ?? DateTime.UtcNow, s!, r.ReferenceNumber ?? "", IntegrationTransactionTypes.Reservation,
                r.ReservationNumber, r.ItemId, r.ItemCode, r.ItemName, r.Quantity, r.Uom, Math.Round(cost, 2), Math.Round(cost * r.Quantity, 2), state,
                r.BinCode is null ? r.WarehouseCode : $"{r.WarehouseCode} / {r.BinCode}", r.RequestedBy, byReservation.GetValueOrDefault(r.Id), r.Remarks));
        }

        var pattern = Text.Search(search);
        return rows
            .Where(r => Text.Clean(type) is not { } ty || Text.Is(ty, "All") || Text.Is(r.TransactionType, ty) || (Text.Is(ty, "Return") && r.TransactionType == IntegrationTransactionTypes.Return))
            .Where(r => Text.Clean(status) is not { } st || Text.Is(st, "All") || Text.Is(r.Status, st))
            .Where(r => Text.Matches(pattern, r.ReferenceNo, r.ItemCode, r.ItemName, r.Number, r.RequestNumber, r.Remarks, r.PostedBy))
            .OrderByDescending(r => r.Date)
            .ToList();
    }

    public async Task<ConsumptionHistory> ConsumptionAsync(InventoryActor actor, string? source, DateTime? from, DateTime? to, string? search, int? page, int? pageSize,
        CancellationToken ct)
    {
        var rows = (await TransactionsAsync(actor, IntegrationTransactionTypes.Consumption, source, null, from, to, search, ct))
            .Select(r => new ConsumptionRow(r.Id, r.Date, r.Source, r.ReferenceNo, r.ItemCode, r.ItemName, r.PostedBy, r.Quantity, r.Uom, r.Total, r.Status))
            .ToList();
        var counted = rows.Where(r => r.Status != "Reversed").ToList();
        var slice = Paging.Slice(rows, page, pageSize);
        return new ConsumptionHistory(Math.Round(counted.Sum(r => r.Total), 2), Math.Round(counted.Where(r => r.Source == IntegrationSources.WorkOrder).Sum(r => r.Total), 2),
            Math.Round(counted.Where(r => r.Source == IntegrationSources.Wip).Sum(r => r.Total), 2), "INR", slice.Items, slice.Total, slice.Page, slice.PageSize);
    }

    public async Task<IntegrationSummary> SummaryAsync(InventoryActor actor, CancellationToken ct)
    {
        var pending = await requests.FindAsync(actor.Filter<MaterialRequest>() & Builders<MaterialRequest>.Filter.Eq(x => x.RequestStatus, MaterialRequestStatuses.Pending),
            cancellationToken: ct);
        var all = await TransactionsAsync(actor, null, null, null, null, null, null, ct);
        var recent = await TransactionsAsync(actor, null, null, null, DateTime.UtcNow.Date.AddDays(-29), DateTime.UtcNow.Date, null, ct);
        double Sum(string type) => Math.Round(recent.Where(r => r.TransactionType == type && r.Status != "Reversed").Sum(r => r.Total), 2);
        return new IntegrationSummary(pending.Count(r => r.Source == IntegrationSources.WorkOrder), pending.Count(r => r.Source == IntegrationSources.Wip),
            all.Count(r => r.TransactionType == IntegrationTransactionTypes.Reservation && r.Status == "Reserved"), recent.Count,
            Sum(IntegrationTransactionTypes.Issue), Sum(IntegrationTransactionTypes.Consumption), Sum(IntegrationTransactionTypes.Return));
    }

    // ================================================================ helpers

    private static IntegrationTransactionRow Row(StockTransaction t, string source, string? requestNumber) =>
        new(t.Id, "Transaction", t.TransactionDate, source, t.ReferenceNumber ?? "",
            t.TransactionType == StockTransactionTypes.Return ? IntegrationTransactionTypes.Return : t.TransactionType, t.TransactionNumber, t.ItemId, t.ItemCode,
            t.ItemName, t.Quantity, t.Uom, Math.Round(t.UnitCost, 2), Math.Round(t.TotalCost, 2),
            t.Status == StockTransactionStatuses.Reversed ? "Reversed" : t.TransactionType == StockTransactionTypes.Return ? "Returned" : "Completed",
            t.BinCode is null ? t.WarehouseCode : $"{t.WarehouseCode} / {t.BinCode}", t.PostedBy ?? t.CreatedBy, requestNumber, t.Remarks);

    /// <summary>[from day, day after to) in UTC.</summary>
    private static (DateTime?, DateTime?) Range(DateTime? from, DateTime? to) =>
        (from is { } f ? DateTime.SpecifyKind(f.Date, DateTimeKind.Utc) : null, to is { } t ? DateTime.SpecifyKind(t.Date.AddDays(1), DateTimeKind.Utc) : null);

    private async Task<InventoryItem?> ItemAsync(string? id, string? code, InventoryActor actor, CancellationToken ct)
    {
        var item = Text.Clean(id) is { } key ? await items.GetByIdAsync(key, ct)
            : await items.FindOneAsync(Endpoints.ItemMasterEndpoints.ItemsOf(actor) & Builders<InventoryItem>.Filter.Eq(x => x.ItemCode, Text.Clean(code)!.ToUpperInvariant()), ct);
        return actor.CanSee(item) && !item!.IsDeleted ? item : null;
    }

    private static string? Bin(StockBalance b) => b.BinId == "" ? null : b.BinId;

    private static string? Batch(StockBalance b) => b.BatchNo == "" ? null : b.BatchNo;

    /// <summary>The stock to take <paramref name="quantity"/> from: within the given warehouse / bin / batch, the place with the most available.</summary>
    private async Task<(StockBalance? Place, string? Shortage)> PickAsync(string itemId, double quantity, string? warehouseId, string? binId, string? batchNo,
        string? clientId, CancellationToken ct)
    {
        var filter = Builders<StockBalance>.Filter.Eq(x => x.ItemId, itemId) & Builders<StockBalance>.Filter.Eq(x => x.ClientId, clientId);
        if (Text.Clean(warehouseId) is { } w) filter &= Builders<StockBalance>.Filter.Eq(x => x.WarehouseId, w);
        if (Text.Clean(binId) is { } b) filter &= Builders<StockBalance>.Filter.Eq(x => x.BinId, b);
        if (Text.Clean(batchNo) is { } n) filter &= Builders<StockBalance>.Filter.Eq(x => x.BatchNo, n);
        var places = (await balances.FindAsync(filter, cancellationToken: ct)).Where(p => p.QuantityAvailable > 1e-9).OrderByDescending(p => p.QuantityAvailable).ToList();
        if (places.FirstOrDefault() is { } best && best.QuantityAvailable >= quantity - 1e-9) return (best, null);
        var total = places.Sum(p => p.QuantityAvailable);
        return (null, places.Count == 0
            ? "No stock of the item is available there."
            : $"Only {places[0].QuantityAvailable} is available in one place ({total} in all); split the request or move stock first.");
    }
}
