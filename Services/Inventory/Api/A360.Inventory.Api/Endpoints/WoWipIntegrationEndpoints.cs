using MongoDB.Driver;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Ledger;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;
using static A360.Inventory.Api.Endpoints.EndpointSupport;

namespace A360.Inventory.Api.Endpoints;

/// <summary>
/// Inventory › Integration with WO &amp; WIP: Integration Transactions, WO / WIP Material Requests (approve → live
/// Issue or Reservation), Consumption History, and direct posting from Maintenance and WIP.
/// See <see cref="WoWipIntegration"/>.
/// </summary>
public static class WoWipIntegrationEndpoints
{
    public const string Root = "/api/inventory/integration-wo-wip";

    public static IEndpointRouteBuilder MapWoWipIntegrationEndpoints(this IEndpointRouteBuilder routes)
    {
        var root = routes.MapGroup(Root).WithTags("Inventory · Integration with WO & WIP");
        root.MapGet("/summary", (WoWipIntegration svc, InventoryActor actor, CancellationToken ct) => SummaryAsync(svc, actor, ct)).WithName("WoWipSummary");
        root.MapGet("/form-options", FormOptionsAsync).WithName("WoWipFormOptions");

        root.MapGet("/transactions", TransactionsAsync).WithName("ListWoWipTransactions");
        root.MapGet("/transactions/{id}", GetTransactionAsync).WithName("GetWoWipTransaction");
        root.MapPost("/transactions", (PostIntegrationTransaction form, WoWipIntegration svc, InventoryActor actor, CancellationToken ct) =>
            svc.PostAsync(form, actor, ct)).WithName("PostWoWipTransaction");
        root.MapPost("/transactions/{id}/complete", (string id, WoWipIntegration svc, InventoryActor actor, CancellationToken ct) => svc.CompleteAsync(id, actor, ct))
            .WithName("CompleteWoWipTransaction");
        root.MapPost("/transactions/{id}/return", (string id, WoWipIntegration svc, InventoryActor actor, CancellationToken ct) => svc.ReturnAsync(id, actor, ct))
            .WithName("ReturnWoWipTransaction");
        root.MapDelete("/transactions/{id}", (string id, WoWipIntegration svc, InventoryActor actor, CancellationToken ct) => svc.DiscardAsync(id, actor, ct))
            .WithName("DiscardWoWipTransaction");
        root.MapGet("/consumption", ConsumptionAsync).WithName("WoWipConsumptionHistory");

        // WO Material Requests and WIP Material Requests: the same routes, filtered by source.
        foreach (var (path, fixedSource) in new[] { ("/material-requests", (string?)null), ("/wo-material-requests", IntegrationSources.WorkOrder),
                     ("/wip-material-requests", IntegrationSources.Wip) })
        {
            var tag = fixedSource ?? "All";
            root.MapGet(path, (string? status, string? search, int? page, int? pageSize, string? source, WoWipIntegration svc, InventoryActor actor, CancellationToken ct) =>
                ListRequestsAsync(fixedSource ?? source, status, search, page, pageSize, svc, actor, ct)).WithName($"ListMaterialRequests{tag}");
            root.MapPost(path, (SaveMaterialRequest form, WoWipIntegration svc, InventoryActor actor, CancellationToken ct) =>
                svc.CreateAsync(fixedSource is null ? form : form with { Source = fixedSource }, actor, ct)).WithName($"CreateMaterialRequest{tag}");
        }

        root.MapGet("/material-requests/{id}", GetRequestAsync).WithName("GetMaterialRequest");
        root.MapPut("/material-requests/{id}", (string id, SaveMaterialRequest form, WoWipIntegration svc, InventoryActor actor, CancellationToken ct) =>
            svc.UpdateAsync(id, form, actor, ct)).WithName("UpdateMaterialRequest");
        root.MapDelete("/material-requests/{id}", (string id, WoWipIntegration svc, InventoryActor actor, CancellationToken ct) =>
            svc.DeleteAsync(id, actor, ct)).WithName("DeleteMaterialRequest");
        root.MapPost("/material-requests/{id}/approve", (string id, DecideMaterialRequest? body, WoWipIntegration svc, InventoryActor actor, CancellationToken ct) =>
            svc.ApproveAsync(id, body ?? new DecideMaterialRequest(null), actor, ct)).WithName("ApproveMaterialRequest");
        root.MapPost("/material-requests/{id}/reject", (string id, DecideMaterialRequest? body, WoWipIntegration svc, InventoryActor actor, CancellationToken ct) =>
            svc.RejectAsync(id, body ?? new DecideMaterialRequest(null), actor, ct)).WithName("RejectMaterialRequest");
        root.MapPost("/material-requests/{id}/issue", (string id, IssueMaterialRequest body, WoWipIntegration svc, InventoryActor actor, CancellationToken ct) =>
            svc.IssueReservedAsync(id, body, actor, ct)).WithName("IssueMaterialRequest");
        return routes;
    }

    public static async Task<IResult> SummaryAsync(WoWipIntegration svc, InventoryActor actor, CancellationToken ct) => Results.Ok(await svc.SummaryAsync(actor, ct));

    public static async Task<IResult> FormOptionsAsync(IInventoryItemRepository items, IWarehouseRepository warehouses, InventoryActor actor, CancellationToken ct)
    {
        var itemRows = await items.FindAsync(ItemMasterEndpoints.ItemsOf(actor), Builders<InventoryItem>.Sort.Ascending(x => x.ItemCode), cancellationToken: ct);
        var today = DateTime.UtcNow.Date;
        return Results.Ok(new IntegrationFormOptions(IntegrationSources.All, IntegrationTransactionTypes.All, IntegrationTransactionTypes.Statuses,
            MaterialRequestStatuses.All, MaterialPostTypes.All, itemRows.Select(i => new Option(i.Id, $"{i.ItemCode} – {i.ItemName}")).ToList(),
            await WarehouseOptionsAsync(warehouses, actor, ct), today.AddDays(-26), today));
    }

    /// <param name="type">Issue, Reservation, Consumption or Return (Unused).</param>
    /// <param name="source">WO or WIP.</param>
    /// <param name="status">Pending, Completed, Reserved, Issued, Released, Returned or Reversed.</param>
    /// <param name="from">First day (inclusive).</param>
    /// <param name="to">Last day (inclusive).</param>
    public static async Task<IResult> TransactionsAsync(string? type, string? source, string? status, DateTime? from, DateTime? to, string? search, int? page,
        int? pageSize, WoWipIntegration svc, InventoryActor actor, CancellationToken ct)
    {
        var rows = await svc.TransactionsAsync(actor, type, source, status, from, to, search, ct);
        var slice = Paging.Slice(rows, page, pageSize);
        return Results.Ok(new IntegrationTransactionPage(slice.Items, slice.Total, slice.Page, slice.PageSize, slice.TotalPages,
            Math.Round(rows.Where(r => r.Status is not ("Reversed" or "Released")).Sum(r => r.Total), 2), from?.Date ?? rows.LastOrDefault()?.Date.Date,
            to?.Date ?? rows.FirstOrDefault()?.Date.Date));
    }

    /// <summary>One row of Integration Transactions, by its transaction or reservation id.</summary>
    public static async Task<IResult> GetTransactionAsync(string id, WoWipIntegration svc, InventoryActor actor, CancellationToken ct) =>
        (await svc.TransactionsAsync(actor, null, null, null, null, null, null, ct)).FirstOrDefault(r => r.Id == id) is { } row
            ? Results.Ok(row)
            : NotFound("WO / WIP transaction");

    public static async Task<IResult> ConsumptionAsync(string? source, DateTime? from, DateTime? to, string? search, int? page, int? pageSize, WoWipIntegration svc,
        InventoryActor actor, CancellationToken ct) =>
        Results.Ok(await svc.ConsumptionAsync(actor, source, from, to, search, page, pageSize, ct));

    public static async Task<IResult> ListRequestsAsync(string? source, string? status, string? search, int? page, int? pageSize, WoWipIntegration svc,
        InventoryActor actor, CancellationToken ct) =>
        Results.Ok(Paging.Slice(await svc.RequestsAsync(actor, source, status, search, ct), page, pageSize));

    public static async Task<IResult> GetRequestAsync(string id, WoWipIntegration svc, InventoryActor actor, CancellationToken ct) =>
        await svc.FindAsync(id, actor, ct) is { } request ? Results.Ok(MaterialRequestResponse.From(request)) : NotFound("Material request");
}
