using MongoDB.Driver;
using A360.Domain.Entities;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Ledger;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;
using A360.Repository.Activity;
using static A360.Inventory.Api.Endpoints.EndpointSupport;

namespace A360.Inventory.Api.Endpoints;

/// <summary>Stock reserved for work orders / job orders: reserve, issue against, release.</summary>
public static class ReservationEndpoints
{
    public const string Route = "/api/inventory/reservations";

    public static RouteGroupBuilder MapReservationEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup(Route).WithTags("Inventory · Reservations");

        group.MapGet("", ListAsync).WithName("ListInventoryReservations");
        group.MapGet("/summary", SummaryAsync).WithName("InventoryReservationSummary");
        group.MapGet("/form-options", FormOptionsAsync).WithName("InventoryReservationFormOptions");
        group.MapGet("/{id}", GetAsync).WithName("GetInventoryReservation");
        group.MapPost("", CreateAsync).WithName("CreateInventoryReservation");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateInventoryReservation");
        group.MapPost("/{id}/issue", IssueAsync).WithName("IssueInventoryReservation");
        group.MapPost("/{id}/release", ReleaseAsync).WithName("ReleaseInventoryReservation");

        return group;
    }

    public static async Task<IResult> ListAsync(
        string? status, string? itemId, string? warehouseId, string? referenceType, string? referenceId, bool? openOnly, bool? overdue, string? search,
        int? page, int? pageSize, IStockReservationRepository reservations, InventoryActor actor, CancellationToken ct)
    {
        var f = Builders<StockReservation>.Filter;
        var filter = actor.Filter<StockReservation>();
        if (Text.Clean(status) is { } s) filter &= f.Eq(x => x.Status, s);
        if (openOnly == true || overdue == true) filter &= f.In(x => x.Status, [ReservationStatuses.Active, ReservationStatuses.PartiallyIssued]);
        if (overdue == true) filter &= f.Lt(x => x.RequiredBy, DateTime.UtcNow);
        if (Text.Clean(itemId) is { } i) filter &= f.Eq(x => x.ItemId, i);
        if (Text.Clean(warehouseId) is { } w) filter &= f.Eq(x => x.WarehouseId, w);
        if (Text.Clean(referenceType) is { } rt) filter &= f.Eq(x => x.ReferenceType, rt);
        if (Text.Clean(referenceId) is { } rid) filter &= f.Eq(x => x.ReferenceId, rid) | f.Eq(x => x.ReferenceNumber, rid);

        var search_ = Text.Search(search);
        var rows = (await reservations.FindAsync(filter, Builders<StockReservation>.Sort.Descending(x => x.CreatedAt), cancellationToken: ct))
            .Where(r => Text.Matches(search_, r.ReservationNumber, r.ItemCode, r.ItemName, r.ReferenceNumber, r.RequestedBy))
            .Select(r => ReservationResponse.From(r))
            .ToList();
        return Results.Ok(Paging.Slice(rows, page, pageSize));
    }

    public static async Task<IResult> SummaryAsync(IStockReservationRepository reservations, IStockBalanceRepository balances, InventoryActor actor,
        CancellationToken ct)
    {
        var rows = await reservations.FindAsync(actor.Filter<StockReservation>(), cancellationToken: ct);
        var open = rows.Where(r => ReservationStatuses.IsOpen(r.Status)).ToList();
        var costs = (await balances.FindAsync(actor.Filter<StockBalance>(), cancellationToken: ct))
            .GroupBy(b => (b.ItemId, b.WarehouseId, b.BinId, b.BatchNo))
            .ToDictionary(g => g.Key, g => g.First().AverageCost);
        var since = DateTime.UtcNow.AddDays(-30);

        return Results.Ok(new ReservationSummary(
            open.Count,
            open.Count(r => r.RequiredBy < DateTime.UtcNow),
            open.Count(r => r.Status == ReservationStatuses.PartiallyIssued),
            rows.Count(r => r.Status == ReservationStatuses.Issued && r.ClosedAt >= since),
            Math.Round(open.Sum(r => r.QuantityOpen * costs.GetValueOrDefault((r.ItemId, r.WarehouseId, r.BinId ?? string.Empty, r.BatchNo ?? string.Empty))), 2)));
    }

    public static async Task<IResult> FormOptionsAsync(IWarehouseRepository warehouses, InventoryActor actor, CancellationToken ct) =>
        Results.Ok(new ReservationFormOptions(
            [ReservationStatuses.Active, ReservationStatuses.PartiallyIssued, ReservationStatuses.Issued, ReservationStatuses.Released],
            InventoryLists.ReferenceTypes, await WarehouseOptionsAsync(warehouses, actor, ct)));

    public static async Task<IResult> GetAsync(string id, IStockReservationRepository reservations, InventoryActor actor, CancellationToken ct)
    {
        var reservation = await reservations.GetByIdAsync(id, ct);
        return actor.CanSee(reservation) ? Results.Ok(ReservationResponse.From(reservation!)) : NotFound("Reservation");
    }

    public static async Task<IResult> CreateAsync(CreateReservationRequest request, StockLedger ledger, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var result = await ledger.ReserveAsync(request, actor, ct);
        if (result.Ok && !result.Duplicate)
        {
            var r = result.Value!;
            await log.LogDetailedAsync("InventoryReservation", r.Id, r.ReservationNumber, EventAction.Created,
                $"{r.Quantity} {r.Uom} of {r.ItemCode} at {r.WarehouseCode} for {r.ReferenceType} {r.ReferenceNumber ?? r.ReferenceId}", ct);
        }

        return Map(result, ReservationResponse.From, $"{Route}/{result.Value?.Id}");
    }

    public static async Task<IResult> UpdateAsync(string id, UpdateReservationRequest request, IStockReservationRepository reservations, InventoryActor actor,
        IEventLogger log, CancellationToken ct)
    {
        var reservation = await reservations.GetByIdAsync(id, ct);
        if (!actor.CanSee(reservation)) return NotFound("Reservation");
        if (!ReservationStatuses.IsOpen(reservation!.Status)) return Problem(409, $"Reservation {reservation.ReservationNumber} is {reservation.Status}.");

        reservation.RequiredBy = request.RequiredBy?.ToUniversalTime();
        reservation.RequestedBy = Text.Clean(request.RequestedBy) ?? reservation.RequestedBy;
        reservation.Remarks = Text.Clean(request.Remarks);
        reservation.UpdatedBy = actor.UserName;
        reservation.UpdatedAt = DateTime.UtcNow;
        await reservations.UpdateAsync(id, reservation, ct);
        await log.LogAsync("InventoryReservation", id, reservation.ReservationNumber, EventAction.Updated, ct);
        return Results.Ok(ReservationResponse.From(reservation));
    }

    public static async Task<IResult> IssueAsync(string id, IssueReservationRequest? request, StockLedger ledger, InventoryActor actor, IEventLogger log,
        CancellationToken ct)
    {
        var result = await ledger.IssueReservationAsync(id, request ?? new IssueReservationRequest(null, null, null, null, null), actor, ct);
        if (result.Ok && !result.Duplicate)
        {
            var entry = result.Value!;
            await log.LogDetailedAsync("InventoryTransaction", entry.Id, entry.TransactionNumber, EventAction.Created,
                $"{entry.TransactionType} {entry.Quantity} {entry.Uom} of {entry.ItemCode} against reservation {id}", ct);
        }

        return Map(result, StockTransactionResponse.From, $"{TransactionEndpoints.Route}/{result.Value?.Id}");
    }

    public static async Task<IResult> ReleaseAsync(string id, ReleaseReservationRequest? request, StockLedger ledger, InventoryActor actor, IEventLogger log,
        CancellationToken ct)
    {
        request ??= new ReleaseReservationRequest(null, null);
        var result = await ledger.ReleaseAsync(id, request, actor, ct);
        if (result.Ok)
        {
            await log.LogWithReasonAsync("InventoryReservation", id, result.Value!.ReservationNumber, "Released", request.Reason, cancellationToken: ct);
        }

        return Map(result, ReservationResponse.From, $"{Route}/{id}");
    }
}
