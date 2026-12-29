using MongoDB.Driver;
using A360.Domain.Entities;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Ledger;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;
using A360.Repository.Activity;

namespace A360.Inventory.Api.Endpoints;

/// <summary>
/// What follows a posted receipt or issue: verification and the GRN (Inbound) tab of Stock Receipt with the open orders
/// its form picks from, and the Return (GRN) tab of Stock Issue.
/// </summary>
public static class StockFollowUpEndpoints
{
    public static IEndpointRouteBuilder MapStockFollowUpEndpoints(this IEndpointRouteBuilder routes)
    {
        var receipts = routes.MapGroup($"{StockManagementEndpoints.Root}/stock-receipts").WithTags("Inventory · Stock Management · Stock Receipt");
        receipts.MapGet("/grn", GrnAsync).WithName("ListGrns");
        receipts.MapGet("/purchase-orders", PurchaseOrdersAsync).WithName("ListOpenPurchaseOrders");
        // Ends in "approve" so that, like the other decisions, it needs the approve permission.
        receipts.MapPost("/{id}/verification/approve", (string id, StockDocumentActionRequest? request, StockDocuments service, IEventLogger log, InventoryActor actor,
            CancellationToken ct) => StockManagementEndpoints.RespondAsync(service, service.VerifyAsync(id, request?.Comment, actor, ct), log, "Verified", ct))
            .WithName("VerifyStockReceipt");
        receipts.MapPost("/{id}/grn/advance", (string id, StockDocumentActionRequest? request, StockDocuments service, IEventLogger log, InventoryActor actor,
            CancellationToken ct) => StockManagementEndpoints.RespondAsync(service, service.AdvanceGrnAsync(id, request?.Comment, actor, ct), log, EventAction.Updated, ct))
            .WithName("AdvanceGrn");

        var issues = routes.MapGroup($"{StockManagementEndpoints.Root}/stock-issues").WithTags("Inventory · Stock Management · Stock Issue");
        issues.MapGet("/returns", ReturnsAsync).WithName("ListStockReturns");
        issues.MapPost("/{id}/returns", (string id, CreateStockReturnRequest request, StockReturns service, InventoryActor actor, CancellationToken ct) =>
            service.CreateAsync(id, request, actor, ct)).WithName("CreateStockReturn");
        return routes;
    }

    /// <summary>GRN (Inbound): one row per posted receipt.</summary>
    /// <param name="status">Pending QC, Inspected or Completed.</param>
    public static async Task<IResult> GrnAsync(string? search, string? status, DateTime? from, DateTime? to, int? page, int? pageSize, IStockDocumentRepository documents,
        InventoryActor actor, CancellationToken ct)
    {
        var filter = actor.Filter<StockDocument>() & Builders<StockDocument>.Filter.Eq(x => x.Kind, StockDocumentKinds.Receipt)
            & Builders<StockDocument>.Filter.Eq(x => x.DocumentStatus, StockDocumentStatuses.Posted);
        if (from is { } f) filter &= Builders<StockDocument>.Filter.Gte(x => x.DocumentDate, f.Date);
        if (to is { } t) filter &= Builders<StockDocument>.Filter.Lt(x => x.DocumentDate, t.Date.AddDays(1));
        var all = (await documents.FindAsync(filter, Builders<StockDocument>.Sort.Descending(x => x.DocumentDate).Descending(x => x.DocumentNumber), cancellationToken: ct))
            .Select(d => new GrnRow(d.Id, d.Lines.SelectMany(l => l.Postings).FirstOrDefault()?.TransactionNumber ?? d.DocumentNumber, d.DocumentDate, d.DocumentNumber,
                d.ReferenceNo, d.Supplier, StockPlaceResponse.From(d.Warehouse)?.Label, d.Lines.Count, StockManagementEndpoints.Totals(d).TotalValue,
                d.GrnStatus ?? GrnStatuses.PendingQc))
            .ToList();

        var pattern = Text.Search(search);
        var rows = all.Where(r => Text.Clean(status) is not { } s || Text.Is(s, "All") || Text.Is(r.Status, s))
            .Where(r => Text.Matches(pattern, r.GrnNumber, r.ReceiptNumber, r.ReferenceNo, r.Supplier)).ToList();
        var slice = Paging.Slice(rows, page, pageSize);
        return Results.Ok(new GrnList(GrnStatuses.All.ToDictionary(s => s, s => all.Count(r => r.Status == s)), slice.Items, slice.Total, slice.Page, slice.PageSize));
    }

    /// <summary>The PO Reference picker: open purchase requests, one entry per supplier on them, with what was received so far.</summary>
    public static async Task<IResult> PurchaseOrdersAsync(string? supplier, IPurchaseRequestRepository requests, IStockDocumentRepository documents, InventoryActor actor,
        CancellationToken ct)
    {
        var open = await requests.FindAsync(actor.Filter<InventoryPurchaseRequest>()
            & Builders<InventoryPurchaseRequest>.Filter.In(x => x.RequestStatus, PurchaseRequestStatuses.Open),
            Builders<InventoryPurchaseRequest>.Sort.Descending(x => x.CreatedAt), cancellationToken: ct);
        var received = (await documents.FindAsync(actor.Filter<StockDocument>() & Builders<StockDocument>.Filter.Eq(x => x.Kind, StockDocumentKinds.Receipt)
                & Builders<StockDocument>.Filter.Eq(x => x.DocumentStatus, StockDocumentStatuses.Posted)
                & Builders<StockDocument>.Filter.In(x => x.ReferenceNo, open.Select(r => r.RequestNumber)), cancellationToken: ct))
            .SelectMany(d => d.Lines.Select(l => (d.ReferenceNo, l.ItemId, l.Quantity)))
            .GroupBy(x => (x.ReferenceNo, x.ItemId)).ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));

        return Results.Ok(open
            .SelectMany(r => r.Lines.GroupBy(l => Text.Clean(l.Supplier)?.ToLowerInvariant()).Select(g => new OpenPurchaseOrder(r.RequestNumber, Text.Clean(g.First().Supplier),
                r.CreatedAt, g.Select(l => new OpenPurchaseOrderLine(l.ItemId, l.ItemCode, l.ItemName, l.Uom, l.Quantity,
                    received.GetValueOrDefault((r.RequestNumber, l.ItemId)), l.UnitCost)).ToList())))
            .Where(o => Text.Clean(supplier) is not { } s || Text.Is(o.Supplier, s))
            .ToList());
    }

    public static async Task<IResult> ReturnsAsync(string? issueId, string? search, DateTime? from, DateTime? to, int? page, int? pageSize, StockReturns service,
        InventoryActor actor, CancellationToken ct) =>
        Results.Ok(Paging.Slice((await service.ListAsync(actor, issueId, search, from, to, ct)).Select(StockReturnResponse.From).ToList(), page, pageSize));
}
