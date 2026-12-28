using MongoDB.Driver;
using A360.Domain.Entities;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;
using A360.Repository.Activity;
using static A360.Inventory.Api.Endpoints.EndpointSupport;

namespace A360.Inventory.Api.Ledger;

/// <summary>
/// Stock Issue › Return (GRN): material brought back from a posted issue. Good and unused material goes back to the bins
/// and batches it came from, at the cost it went out at; damaged or expired material is recorded without changing stock.
/// </summary>
public sealed class StockReturns(
    IStockReturnRepository returns,
    IStockTransactionRepository transactions,
    StockDocuments documents,
    StockLedger ledger,
    InventoryNumbers numbers,
    IEventLogger log)
{
    public async Task<List<StockReturn>> ListAsync(InventoryActor actor, string? issueId, string? search, DateTime? from, DateTime? to, CancellationToken ct)
    {
        var filter = actor.Filter<StockReturn>();
        if (Text.Clean(issueId) is { } issue) filter &= Builders<StockReturn>.Filter.Eq(x => x.IssueId, issue);
        if (from is { } f) filter &= Builders<StockReturn>.Filter.Gte(x => x.ReturnDate, DateTime.SpecifyKind(f.Date, DateTimeKind.Utc));
        if (to is { } t) filter &= Builders<StockReturn>.Filter.Lt(x => x.ReturnDate, DateTime.SpecifyKind(t.Date.AddDays(1), DateTimeKind.Utc));
        var pattern = Text.Search(search);
        return (await returns.FindAsync(filter, Builders<StockReturn>.Sort.Descending(x => x.CreatedAt), cancellationToken: ct))
            .Where(r => Text.Matches(pattern, r.ReturnNumber, r.IssueNumber, r.ItemCode, r.ItemName, r.Reason)).ToList();
    }

    public async Task<IResult> CreateAsync(string issueId, CreateStockReturnRequest request, InventoryActor actor, CancellationToken ct)
    {
        var errors = Text.Errors();
        var condition = ReturnConditions.Of(request.Condition);
        if (condition is null) errors["Condition"] = [$"Condition must be one of: {string.Join(", ", ReturnConditions.All)}."];
        errors.Require("Reason", request.Reason, 500);
        if (request.Quantity is not > 0 || double.IsInfinity(request.Quantity.Value)) errors["Quantity"] = ["Quantity must be more than zero."];
        if (request.LineNo is null && Text.Clean(request.ItemId) is null && Text.Clean(request.ItemCode) is null) errors["ItemId"] = ["Select an item."];
        if (errors.Count > 0) return Invalid(errors);

        var issue = await documents.FindAsync(StockDocumentKinds.Issue, issueId, actor, ct);
        if (issue is null) return NotFound("Stock issue");
        if (issue.DocumentStatus != StockDocumentStatuses.Posted) return Problem(409, $"{issue.DocumentNumber} is {issue.DocumentStatus}; only issued material can be returned.");

        var before = (await returns.FindAsync(Builders<StockReturn>.Filter.Eq(x => x.IssueId, issue.Id), cancellationToken: ct)).ToLookup(r => r.LineNo);
        double Left(StockDocumentLine l) => l.Quantity - before[l.LineNo].Sum(r => r.Quantity);
        var candidates = issue.Lines.Where(l => request.LineNo is { } no ? l.LineNo == no
            : Text.Clean(request.ItemId) is { } itemId ? l.ItemId == itemId : Text.Is(l.ItemCode, request.ItemCode)).ToList();
        if (candidates.Count == 0) return Invalid(new() { ["ItemId"] = [$"The item is not on {issue.DocumentNumber}."] });
        var quantity = request.Quantity!.Value;
        var line = candidates.FirstOrDefault(l => Left(l) + 1e-9 >= quantity);
        if (line is null)
        {
            var most = candidates.Max(Left);
            return Invalid(new() { ["Quantity"] = [most <= 1e-9 ? "All issued quantity has already been returned." : $"Return Qty can be at most {most}."] });
        }

        var record = new StockReturn
        {
            ReturnNumber = await numbers.StockReturnAsync(issue.ClientId, ct), ReturnDate = DateTime.SpecifyKind((request.Date ?? DateTime.UtcNow).Date, DateTimeKind.Utc),
            IssueId = issue.Id, IssueNumber = issue.DocumentNumber, LineNo = line.LineNo, Sequence = before[line.LineNo].Select(r => r.Sequence).DefaultIfEmpty(0).Max() + 1,
            ItemId = line.ItemId, ItemCode = line.ItemCode, ItemName = line.ItemName, Uom = line.Uom, Quantity = quantity, Condition = condition!,
            Reason = request.Reason!.Trim(), Restocked = ReturnConditions.GoesBackToStock(condition!), ClientId = issue.ClientId, TenantId = issue.TenantId,
            CreatedBy = actor.UserName, CreatedAt = DateTime.UtcNow, Status = RecordStatuses.Active,
        };

        // Saving first claims the quantity: a second return worked out from the same figures gets the same sequence and is refused.
        try
        {
            await returns.CreateAsync(record, ct);
        }
        catch (MongoWriteException exception) when (IsDuplicateKey(exception))
        {
            return Problem(409, $"Another return was just saved for {issue.DocumentNumber}. Reload and try again.");
        }

        if (record.Restocked)
        {
            var posted = new List<StockTransaction>();
            LedgerResult<StockTransaction>? refused = null;
            var skip = before[line.LineNo].Sum(r => r.Quantity);
            var left = quantity;
            foreach (var piece in line.Postings.Where(p => p.TransactionId is not null && !p.Reversed))
            {
                var used = Math.Min(skip, piece.Quantity);
                skip -= used;
                var take = Math.Min(piece.Quantity - used, left);
                if (take <= 1e-9) continue;
                var source = (await transactions.GetByIdAsync(piece.TransactionId!, ct))!;
                var result = await ledger.PostAsync(new PostStockTransactionRequest(StockTransactionTypes.Return, line.ItemId, null, take, source.UnitCost, source.WarehouseId,
                    null, source.BinId, null, null, null, null, null, source.BatchNo, "Stock Issue Return", issue.Id, issue.DocumentNumber, StockDocuments.SourceModule,
                    $"{record.Id}:{posted.Count}", null, null, $"{record.ReturnNumber}: {record.Condition}", record.Reason, null, issue.ClientId), actor, ct);
                if (!result.Ok)
                {
                    refused = result;
                    break;
                }

                posted.Add(result.Value!);
                left -= take;
            }

            if (refused is not null || left > 1e-9)
            {
                foreach (var entry in posted) await ledger.ReverseAsync(entry.Id, $"{record.ReturnNumber}: return rolled back", actor, ct);
                await returns.DeleteAsync(record.Id, ct);
                return Problem(refused?.StatusCode ?? 409, refused?.Error ?? $"{issue.DocumentNumber} has no ledger entries left to return against.", refused?.Detail);
            }

            record.TransactionNumbers = posted.Select(t => t.TransactionNumber).ToList();
            await returns.UpdateAsync(record.Id, record, ct);
        }

        await log.LogDetailedAsync("InventoryStockReturn", record.Id, record.ReturnNumber, EventAction.Created, $"{issue.DocumentNumber} · {record.ItemCode} · {quantity}", ct);
        return Results.Created($"/api/inventory/stock-management/stock-issues/returns?issueId={issue.Id}", StockReturnResponse.From(record));
    }
}
