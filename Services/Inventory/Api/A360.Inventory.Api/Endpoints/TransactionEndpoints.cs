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
/// The stock ledger: receipts, issues, returns, transfers, adjustments, consumption and scrap. Entries cannot be edited
/// or deleted (there is no PUT / DELETE); a wrong entry is reversed.
/// </summary>
public static class TransactionEndpoints
{
    public const string Route = "/api/inventory/transactions";

    public static RouteGroupBuilder MapTransactionEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup(Route).WithTags("Inventory · Stock Transactions");

        group.MapGet("", ListAsync).WithName("ListInventoryTransactions");
        group.MapGet("/summary", SummaryAsync).WithName("InventoryTransactionSummary");
        group.MapGet("/form-options", FormOptionsAsync).WithName("InventoryTransactionFormOptions");
        group.MapGet("/{id}", GetAsync).WithName("GetInventoryTransaction");
        group.MapPost("", PostAsync).WithName("PostInventoryTransaction");
        group.MapPost("/{id}/reverse", ReverseAsync).WithName("ReverseInventoryTransaction");

        return group;
    }

    public static async Task<IResult> ListAsync(
        string? transactionType, string? itemId, string? warehouseId, string? referenceType, string? referenceId, string? sourceModule, string? status,
        DateTime? from, DateTime? to, string? search, int? page, int? pageSize,
        IStockTransactionRepository transactions, InventoryActor actor, CancellationToken ct)
    {
        var f = Builders<StockTransaction>.Filter;
        var filter = actor.Filter<StockTransaction>();
        if (Text.Clean(transactionType) is { } t)
        {
            var type = StockTransactionTypes.Of(t);
            if (type is null) return Problem(400, $"Unknown transaction type '{t}'.");
            filter &= f.Eq(x => x.TransactionType, type);
        }

        if (Text.Clean(itemId) is { } i) filter &= f.Eq(x => x.ItemId, i);
        if (Text.Clean(warehouseId) is { } w) filter &= f.Eq(x => x.WarehouseId, w) | f.Eq(x => x.ToWarehouseId, w);
        if (Text.Clean(referenceType) is { } rt) filter &= f.Eq(x => x.ReferenceType, rt);
        if (Text.Clean(referenceId) is { } rid) filter &= f.Eq(x => x.ReferenceId, rid) | f.Eq(x => x.ReferenceNumber, rid);
        if (Text.Clean(sourceModule) is { } sm) filter &= f.Eq(x => x.SourceModule, sm);
        if (Text.Clean(status) is { } s) filter &= f.Eq(x => x.Status, s);
        if (from is { } start) filter &= f.Gte(x => x.TransactionDate, start.ToUniversalTime());
        if (to is { } end) filter &= f.Lte(x => x.TransactionDate, end.ToUniversalTime());
        if (Text.Search(search) is { } q)
        {
            var pattern = new MongoDB.Bson.BsonRegularExpression(q.ToString(), "i");
            filter &= f.Regex(x => x.TransactionNumber, pattern) | f.Regex(x => x.ItemCode, pattern) | f.Regex(x => x.ItemName, pattern)
                      | f.Regex(x => x.ReferenceNumber, pattern) | f.Regex(x => x.Supplier, pattern) | f.Regex(x => x.ExternalReference, pattern);
        }

        var (p, size, skip) = Paging.Of(page, pageSize);
        var total = await transactions.CountAsync(filter, ct);
        var rows = await transactions.FindAsync(filter, Builders<StockTransaction>.Sort.Descending(x => x.TransactionDate).Descending(x => x.CreatedAt), skip, size, ct);
        return Results.Ok(new PagedResult<StockTransactionResponse>(rows.Select(x => StockTransactionResponse.From(x)).ToList(), total, p, size));
    }

    public static async Task<IResult> SummaryAsync(DateTime? from, DateTime? to, IStockTransactionRepository transactions, InventoryActor actor, CancellationToken ct)
    {
        var end = to?.ToUniversalTime() ?? DateTime.UtcNow;
        var start = from?.ToUniversalTime() ?? end.AddDays(-30);
        var f = Builders<StockTransaction>.Filter;
        var rows = await transactions.FindAsync(actor.Filter<StockTransaction>() & f.Gte(x => x.TransactionDate, start) & f.Lte(x => x.TransactionDate, end),
            cancellationToken: ct);

        // Value moved by entries that still stand (reversed entries and their reversals cancel out).
        var standing = rows.Where(x => x.Status != StockTransactionStatuses.Reversed && x.TransactionType != StockTransactionTypes.Reversal).ToList();
        var byType = StockTransactionTypes.All
            .Select(type => rows.Where(x => x.TransactionType == type).ToList())
            .Where(g => g.Count > 0)
            .Select(g => new TransactionTypeCount(g[0].TransactionType, g.Count, g.Sum(x => x.Quantity), Math.Round(g.Sum(x => x.TotalCost), 2)))
            .ToList();

        return Results.Ok(new TransactionSummary(start, end, rows.Count,
            Math.Round(standing.Where(x => x.TransactionType == StockTransactionTypes.Receipt).Sum(x => x.TotalCost), 2),
            Math.Round(standing.Where(x => x.TransactionType is StockTransactionTypes.Issue or StockTransactionTypes.Consumption).Sum(x => x.TotalCost), 2),
            rows.Count(x => x.Status == StockTransactionStatuses.Reversed),
            byType));
    }

    public static async Task<IResult> FormOptionsAsync(IWarehouseRepository warehouses, InventoryActor actor, CancellationToken ct) =>
        Results.Ok(new TransactionFormOptions(StockTransactionTypes.Postable, InventoryLists.ReferenceTypes, InventoryLists.AdjustmentReasons,
            await WarehouseOptionsAsync(warehouses, actor, ct), [StockTransactionStatuses.Posted, StockTransactionStatuses.Reversed]));

    public static async Task<IResult> GetAsync(string id, IStockTransactionRepository transactions, InventoryActor actor, CancellationToken ct)
    {
        var entry = await transactions.GetByIdAsync(id, ct);
        return actor.CanSee(entry) ? Results.Ok(StockTransactionResponse.From(entry!)) : NotFound("Transaction");
    }

    public static async Task<IResult> PostAsync(PostStockTransactionRequest request, StockLedger ledger, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var result = await ledger.PostAsync(request, actor, ct);
        if (result.Ok && !result.Duplicate)
        {
            var entry = result.Value!;
            await log.LogDetailedAsync("InventoryTransaction", entry.Id, entry.TransactionNumber, EventAction.Created,
                $"{entry.TransactionType} {entry.Quantity} {entry.Uom} of {entry.ItemCode} at {entry.WarehouseCode}", ct);
        }

        return Map(result, StockTransactionResponse.From, $"{Route}/{result.Value?.Id}");
    }

    public static async Task<IResult> ReverseAsync(string id, ReverseTransactionRequest request, StockLedger ledger, InventoryActor actor, IEventLogger log,
        CancellationToken ct)
    {
        var result = await ledger.ReverseAsync(id, request.Reason, actor, ct);
        if (result.Ok)
        {
            var entry = result.Value!;
            await log.LogWithReasonAsync("InventoryTransaction", id, entry.Remarks ?? entry.TransactionNumber, "Reversed", request.Reason,
                details: entry.TransactionNumber, cancellationToken: ct);
        }

        return Map(result, StockTransactionResponse.From, $"{Route}/{result.Value?.Id}");
    }
}
