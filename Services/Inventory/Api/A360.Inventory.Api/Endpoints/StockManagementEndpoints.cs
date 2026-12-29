using System.Globalization;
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
/// Inventory › Stock Management: Stock Receipt, Stock Issue, Stock Transfer, Stock Adjustment and Reservation. Each
/// screen is a document (draft → submit / approve → posted) whose lines are written to the stock ledger when posted.
/// </summary>
public static class StockManagementEndpoints
{
    public const string Root = "/api/inventory/stock-management";

    /// <summary>Route segment, document kind, and the screen's name.</summary>
    public static readonly (string Path, string Kind, string Screen)[] Screens =
    [
        ("stock-receipts", StockDocumentKinds.Receipt, "Stock Receipt"),
        ("stock-issues", StockDocumentKinds.Issue, "Stock Issue"),
        ("stock-transfers", StockDocumentKinds.Transfer, "Stock Transfer"),
        ("stock-adjustments", StockDocumentKinds.Adjustment, "Stock Adjustment"),
        ("reservations", StockDocumentKinds.Reservation, "Reservation"),
    ];

    public static IEndpointRouteBuilder MapStockManagementEndpoints(this IEndpointRouteBuilder routes)
    {
        var root = routes.MapGroup(Root).WithTags("Inventory · Stock Management");
        root.MapGet("/summary", OverviewAsync).WithName("StockManagementOverview");
        root.MapGet("/items", ItemsAsync).WithName("StockManagementItemPicker");
        root.MapGet("/availability", AvailabilityAsync).WithName("StockManagementAvailability");
        root.MapGet("/reservations/calendar", CalendarAsync).WithName("StockManagementReservationCalendar");

        foreach (var (path, kind, screen) in Screens)
        {
            var group = routes.MapGroup($"{Root}/{path}").WithTags($"Inventory · Stock Management · {screen}");
            var name = screen.Replace(" ", string.Empty);

            group.MapGet("", (string? search, string? status, string? type, string? warehouseId, string? itemId, DateTime? from, DateTime? to, int? page, int? pageSize, bool? details,
                    StockDocuments service, IStockDocumentRepository documents, InventoryActor actor, CancellationToken ct) =>
                ListAsync(kind, search, status, type, warehouseId, itemId, from, to, page, pageSize, documents, actor, ct, details == true ? service : null)).WithName($"List{name}");
            group.MapGet("/summary", (IStockDocumentRepository documents, InventoryActor actor, CancellationToken ct) => SummaryAsync(kind, documents, actor, ct))
                .WithName($"{name}Summary");
            group.MapGet("/form-options", (string? warehouseId, string? storeId, IWarehouseRepository warehouses, IInventoryStoreRepository stores,
                    IStorageBinRepository bins, IInventoryItemRepository items, IStockDocumentRepository documents, InventoryNumbers numbers, InventoryActor actor,
                    WorkSources sources, CancellationToken ct) =>
                FormOptionsAsync(kind, warehouseId, storeId, warehouses, stores, bins, items, documents, numbers, actor, ct, sources)).WithName($"{name}FormOptions");
            group.MapGet("/{id}", (string id, StockDocuments service, IEventLogger log, InventoryActor actor, CancellationToken ct) =>
                GetAsync(kind, id, service, log, actor, ct)).WithName($"Get{name}");
            group.MapPost("", (SaveStockDocumentRequest request, StockDocuments service, IEventLogger log, InventoryActor actor, CancellationToken ct) =>
                CreateAsync(kind, path, request, service, log, actor, ct)).WithName($"Create{name}");
            group.MapPut("/{id}", (string id, SaveStockDocumentRequest request, StockDocuments service, IEventLogger log, InventoryActor actor, CancellationToken ct) =>
                RespondAsync(service, service.UpdateAsync(kind, id, request, actor, ct), log, EventAction.Updated, ct)).WithName($"Update{name}");
            group.MapDelete("/{id}", async (string id, StockDocuments service, IEventLogger log, InventoryActor actor, CancellationToken ct) =>
            {
                var result = await service.DeleteAsync(kind, id, actor, ct);
                if (result.Problem is not null) return result.Problem;
                await log.LogAsync(EntityOf(kind), id, result.Document!.DocumentNumber, EventAction.Deleted, ct);
                return Results.NoContent();
            }).WithName($"Delete{name}");

            // Workflow buttons.
            if (!StockDocumentKinds.Of(kind).NeedsApproval)
            {
                group.MapPost("/{id}/post", (string id, StockDocuments service, IEventLogger log, InventoryActor actor, CancellationToken ct) =>
                    RespondAsync(service, service.PostAsync(kind, id, actor, ct), log, "Posted", ct)).WithName($"Post{name}");
            }

            group.MapPost("/{id}/submit", (string id, StockDocuments service, IEventLogger log, InventoryActor actor, CancellationToken ct) =>
                RespondAsync(service, service.SubmitAsync(kind, id, actor, ct), log, "Submitted", ct)).WithName($"Submit{name}");
            group.MapPost("/{id}/approve", (string id, StockDocumentActionRequest? request, StockDocuments service, IEventLogger log, InventoryActor actor,
                CancellationToken ct) => RespondAsync(service, service.ApproveAsync(kind, id, request?.Comment, actor, ct), log, EventAction.Approved, ct))
                .WithName($"Approve{name}");
            group.MapPost("/{id}/reject", (string id, StockDocumentActionRequest? request, StockDocuments service, IEventLogger log, InventoryActor actor,
                CancellationToken ct) => RespondAsync(service, service.RejectAsync(kind, id, request?.Comment, actor, ct), log, EventAction.Rejected, ct))
                .WithName($"Reject{name}");
            group.MapPost("/{id}/withdraw", (string id, StockDocuments service, IEventLogger log, InventoryActor actor, CancellationToken ct) =>
                RespondAsync(service, service.WithdrawAsync(kind, id, actor, ct), log, "Withdrawn", ct)).WithName($"Withdraw{name}");
            group.MapPost("/{id}/cancel", (string id, StockDocumentActionRequest? request, StockDocuments service, IEventLogger log, InventoryActor actor,
                CancellationToken ct) => RespondAsync(service, service.CancelAsync(kind, id, request?.Comment, actor, ct), log, "Cancelled", ct))
                .WithName($"Cancel{name}");
            if (kind == StockDocumentKinds.Reservation)
            {
                group.MapPost("/{id}/issue", (string id, StockDocumentActionRequest? request, StockDocuments service, IEventLogger log, InventoryActor actor,
                    CancellationToken ct) => RespondAsync(service, service.IssueReservedAsync(id, request?.Comment, actor, ct), log, "Issued", ct))
                    .WithName("IssueReservation");
                group.MapPost("/{id}/release", (string id, StockDocumentActionRequest? request, StockDocuments service, IEventLogger log, InventoryActor actor,
                    CancellationToken ct) => RespondAsync(service, service.ReleaseAsync(id, request?.Comment, actor, ct), log, "Released", ct))
                    .WithName("ReleaseReservationDocument");
            }
            else
            {
                group.MapPost("/{id}/reverse", (string id, StockDocumentActionRequest? request, StockDocuments service, IEventLogger log, InventoryActor actor,
                    CancellationToken ct) => RespondAsync(service, service.ReverseAsync(kind, id, request?.Comment, actor, ct), log, "Reversed", ct))
                    .WithName($"Reverse{name}");
            }

            group.MapPost("/{id}/attachments", (string id, AttachmentRequest request, StockDocuments service, IEventLogger log, InventoryActor actor,
                CancellationToken ct) => RespondAsync(service, service.AttachAsync(kind, id, request, actor, ct), log, EventAction.Updated, ct))
                .WithName($"Attach{name}File");
            group.MapDelete("/{id}/attachments/{attachmentId}", (string id, string attachmentId, StockDocuments service, IEventLogger log, InventoryActor actor,
                CancellationToken ct) => RespondAsync(service, service.DetachAsync(kind, id, attachmentId, actor, ct), log, EventAction.Updated, ct))
                .WithName($"Detach{name}File");
        }

        return routes;
    }

    private static string EntityOf(string kind) => $"InventoryStock{kind}";

    // ================================================================ documents

    /// <param name="details">Given: each row is the whole document (its lines, attachments and workflow) instead of a summary.</param>
    public static async Task<IResult> ListAsync(
        string kind, string? search, string? status, string? type, string? warehouseId, string? itemId, DateTime? from, DateTime? to, int? page, int? pageSize,
        IStockDocumentRepository documents, InventoryActor actor, CancellationToken ct, StockDocuments? details = null)
    {
        var filter = actor.Filter<StockDocument>() & Builders<StockDocument>.Filter.Eq(x => x.Kind, kind);
        if (from is { } f) filter &= Builders<StockDocument>.Filter.Gte(x => x.DocumentDate, f.Date);
        if (to is { } t) filter &= Builders<StockDocument>.Filter.Lt(x => x.DocumentDate, t.Date.AddDays(1));
        if (Text.Clean(itemId) is { } item) filter &= Builders<StockDocument>.Filter.ElemMatch(x => x.Lines, l => l.ItemId == item);

        var search_ = Text.Search(search);
        var rows = (await documents.FindAsync(filter, Builders<StockDocument>.Sort.Descending(x => x.DocumentDate).Descending(x => x.DocumentNumber), cancellationToken: ct))
            .Where(d => Text.Clean(status) is not { } s || Text.Is(s, "All") || Text.Is(DisplayStatus(d), s) || (kind != StockDocumentKinds.Receipt && Text.Is(d.DocumentStatus, s)))
            .Where(d => Text.Clean(type) is not { } wanted || Text.Is(d.DocumentType, wanted))
            .Where(d => Text.Clean(warehouseId) is not { } w || d.Warehouse?.WarehouseId == w || d.ToWarehouse?.WarehouseId == w)
            .Where(d => search_ is null || Text.Matches(search_, d.DocumentNumber, d.ReferenceNo, d.Supplier, d.IssueTo, d.RequestedBy, d.Project, d.Remarks)
                        || d.Lines.Any(l => Text.Matches(search_, l.ItemCode, l.ItemName)))
            .ToList();
        if (details is null) return Results.Ok(Paging.Slice(rows.Select(Row).ToList(), page, pageSize));
        var slice = Paging.Slice(rows, page, pageSize);
        return Results.Ok(new PagedResult<StockDocumentResponse>(await ResponsesAsync(slice.Items, details, ct), slice.Total, slice.Page, slice.PageSize));
    }

    public static async Task<IResult> SummaryAsync(string kind, IStockDocumentRepository documents, InventoryActor actor, CancellationToken ct)
    {
        var rows = await documents.FindAsync(actor.Filter<StockDocument>() & Builders<StockDocument>.Filter.Eq(x => x.Kind, kind), cancellationToken: ct);
        var monthStart = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        return Results.Ok(new StockDocumentListSummary(
            rows.Count,
            StockDocumentStatuses.All.ToDictionary(s => s, s => rows.Count(d => DisplayStatus(d) == s)),
            Math.Round(rows.Where(d => d.DocumentStatus is StockDocumentStatuses.Posted or StockDocumentStatuses.Issued).Sum(d => Totals(d).TotalValue), 2),
            rows.Count(d => d.DocumentDate >= monthStart)));
    }

    public static async Task<IResult> OverviewAsync(IStockDocumentRepository documents, InventoryActor actor, CancellationToken ct)
    {
        var rows = await documents.FindAsync(actor.Filter<StockDocument>(), cancellationToken: ct);
        return Results.Ok(Screens.Select(s => new
        {
            screen = s.Screen,
            route = $"{Root}/{s.Path}",
            total = rows.Count(d => d.Kind == s.Kind),
            draft = rows.Count(d => d.Kind == s.Kind && d.DocumentStatus == StockDocumentStatuses.Draft),
            pendingApproval = rows.Count(d => d.Kind == s.Kind && d.DocumentStatus == StockDocumentStatuses.PendingApproval),
        }));
    }

    public static async Task<IResult> FormOptionsAsync(
        string kind, string? warehouseId, string? storeId, IWarehouseRepository warehouses, IInventoryStoreRepository stores, IStorageBinRepository bins,
        IInventoryItemRepository items, IStockDocumentRepository documents, InventoryNumbers numbers, InventoryActor actor, CancellationToken ct, WorkSources? sources = null)
    {
        var storeRows = Text.Clean(warehouseId) is { } w
            ? await stores.FindAsync(actor.Filter<InventoryStore>() & Builders<InventoryStore>.Filter.Eq(x => x.WarehouseId, w)
                & Builders<InventoryStore>.Filter.Ne(x => x.Status, RecordStatuses.Inactive), Builders<InventoryStore>.Sort.Ascending(x => x.Code), cancellationToken: ct)
            : [];
        var binFilter = actor.Filter<StorageBin>() & Builders<StorageBin>.Filter.Ne(x => x.Status, RecordStatuses.Inactive);
        binFilter &= Text.Clean(storeId) is { } s ? Builders<StorageBin>.Filter.Eq(x => x.StoreId, s)
            : Builders<StorageBin>.Filter.Eq(x => x.WarehouseId, Text.Clean(warehouseId));
        // Bins are listed once a warehouse or store is chosen
        var binRows = Text.Clean(storeId) is null && Text.Clean(warehouseId) is null ? []
            : await bins.FindAsync(binFilter, Builders<StorageBin>.Sort.Ascending(x => x.Code), cancellationToken: ct);

        var suppliers = kind == StockDocumentKinds.Receipt
            ? (await items.FindAsync(actor.Filter<InventoryItem>(), cancellationToken: ct)).Select(i => i.PreferredSupplier)
                .Concat((await documents.FindAsync(actor.Filter<StockDocument>() & Builders<StockDocument>.Filter.Eq(x => x.Kind, kind), cancellationToken: ct))
                    .Select(d => d.Supplier))
                .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList()
            : [];

        return Results.Ok(new StockDocumentFormOptions(
            kind,
            await numbers.PeekDocumentAsync(kind, actor.ClientId, ct),
            kind switch
            {
                StockDocumentKinds.Receipt => StockDocumentKinds.ReceiptTypes,
                StockDocumentKinds.Issue => StockDocumentKinds.IssueTypes,
                StockDocumentKinds.Transfer => StockDocumentKinds.TransferTypes,
                StockDocumentKinds.Adjustment => StockDocumentKinds.AdjustmentTypes,
                _ => StockDocumentKinds.ReservationTypes,
            },
            kind == StockDocumentKinds.Adjustment ? StockDocumentKinds.AdjustmentReasons : [],
            kind == StockDocumentKinds.Issue ? StockDocumentKinds.IssueToTypes : [],
            StockDocumentKinds.Departments,
            suppliers,
            await WarehouseOptionsAsync(warehouses, actor, ct),
            storeRows.Select(x => new Option(x.Id, $"{x.Code} – {x.Name}")).ToList(),
            binRows.Select(b => new Option(b.Id, b.Name is null ? b.Code : $"{b.Code} – {b.Name}")).ToList(),
            StockDocumentStatuses.All,
            StepNames(kind),
            "INR",
            sources is null || kind is not (StockDocumentKinds.Issue or StockDocumentKinds.Reservation) ? [] : await sources.ProjectsAsync(actor, ct),
            sources is null || kind is not (StockDocumentKinds.Issue or StockDocumentKinds.Reservation) ? [] : await sources.WorkOrdersAsync(actor, ct),
            sources is null || kind != StockDocumentKinds.Issue ? [] : await sources.PeopleAsync(actor, ct)));
    }

    public static async Task<IResult> GetAsync(string kind, string id, StockDocuments service, IEventLogger log, InventoryActor actor, CancellationToken ct)
    {
        var document = await service.FindAsync(kind, id, actor, ct);
        if (document is null) return NotFound($"Stock {kind.ToLowerInvariant()}");
        await log.LogAsync(EntityOf(kind), document.Id, document.DocumentNumber, EventAction.Viewed, ct);
        return Results.Ok(await ResponseAsync(document, service, ct));
    }

    public static async Task<IResult> CreateAsync(string kind, string path, SaveStockDocumentRequest request, StockDocuments service, IEventLogger log,
        InventoryActor actor, CancellationToken ct)
    {
        var result = await service.CreateAsync(kind, request, actor, ct);
        if (result.Problem is not null) return result.Problem;
        await log.LogAsync(EntityOf(kind), result.Document!.Id, result.Document.DocumentNumber, EventAction.Created, ct);
        return Results.Created($"{Root}/{path}/{result.Document.Id}", await ResponseAsync(result.Document, service, ct));
    }

    internal static async Task<IResult> RespondAsync(StockDocuments service, Task<DocumentResult> action, IEventLogger log, string logAction, CancellationToken ct)
    {
        var result = await action;
        if (result.Problem is not null) return result.Problem;
        var document = result.Document!;
        await log.LogAsync(EntityOf(document.Kind), document.Id, document.DocumentNumber, logAction, ct);
        return Results.Ok(await ResponseAsync(document, service, ct));
    }

    // ================================================================ pickers and availability

    /// <summary>Add Items: items with their stock where the form takes stock from (warehouse, store or bin).</summary>
    public static async Task<IResult> ItemsAsync(
        string? search, string? warehouseId, string? storeId, string? binId, string? category, bool? inStockOnly, int? page, int? pageSize,
        IInventoryItemRepository items, IStockBalanceRepository balances, IStorageBinRepository bins, ItemInsights insights, InventoryActor actor, CancellationToken ct)
    {
        var search_ = Text.Search(search);
        var onOrder = await insights.OnOrderAsync(actor, ct);
        var rows = (await items.FindAsync(ItemMasterEndpoints.ItemsOf(actor), Builders<InventoryItem>.Sort.Ascending(x => x.ItemCode), cancellationToken: ct))
            .Where(i => Text.Matches(search_, i.ItemCode, i.ItemName, i.PartNumber, i.Barcode))
            .Where(i => Text.Clean(category) is not { } c || Text.Is(i.Category, c))
            .ToList();

        var scope = await ScopeAsync(storeId, binId, bins, ct);
        var stock = Text.Clean(warehouseId) is { } w
            ? await balances.FindAsync(actor.Filter<StockBalance>() & Builders<StockBalance>.Filter.Eq(x => x.WarehouseId, w), cancellationToken: ct)
            : await balances.FindAsync(actor.Filter<StockBalance>(), cancellationToken: ct);
        var picked = rows.Select(i =>
            {
                var here = stock.Where(b => b.ItemId == i.Id && (scope is null || scope.Contains(b.BinId))).ToList();
                var onHand = here.Sum(b => b.QuantityOnHand);
                var cost = onHand > 0 ? here.Sum(b => b.QuantityOnHand * b.AverageCost) / onHand : i.UnitCost;
                return new StockPickerItem(i.Id, i.ItemCode, i.ItemName, i.Description, i.Category, i.Uom, Math.Round(cost, 2), onHand, here.Sum(b => b.QuantityReserved),
                    here.Sum(b => b.QuantityAvailable), i.BatchTracked, ItemDisplayStatuses.IconOf(i.Category), onOrder.GetValueOrDefault(i.Id));
            })
            .Where(p => inStockOnly != true || p.Available > 0)
            .ToList();
        return Results.Ok(Paging.Slice(picked, page, pageSize));
    }

    /// <summary>The Stock Availability panel: available now, the quantity asked for, and what would be left.</summary>
    public static async Task<IResult> AvailabilityAsync(
        string? itemId, string? warehouseId, string? storeId, string? binId, double? quantity, IInventoryItemRepository items, IStockBalanceRepository balances,
        IStorageBinRepository bins, ItemInsights insights, InventoryActor actor, CancellationToken ct)
    {
        var item = Text.Clean(itemId) is { } id ? await items.GetByIdAsync(id, ct) : null;
        if (!actor.CanSee(item)) return NotFound("Item");

        var scope = await ScopeAsync(storeId, binId, bins, ct);
        var filter = Builders<StockBalance>.Filter.Eq(x => x.ItemId, item!.Id);
        if (Text.Clean(warehouseId) is { } w) filter &= Builders<StockBalance>.Filter.Eq(x => x.WarehouseId, w);
        var here = (await balances.FindAsync(filter, cancellationToken: ct)).Where(b => scope is null || scope.Contains(b.BinId)).ToList();

        var available = here.Sum(b => b.QuantityAvailable);
        var asked = quantity ?? 0;
        return Results.Ok(new StockAvailabilityResponse(item.Id, item.ItemCode, item.ItemName, item.Uom, here.Sum(b => b.QuantityOnHand), here.Sum(b => b.QuantityReserved),
            available, asked, available - asked, available <= 0 ? "Out of Stock" : asked > available ? "Insufficient" : "Sufficient",
            (await insights.OnOrderAsync(actor, ct)).GetValueOrDefault(item.Id)));
    }

    /// <summary>
    /// The reservation Availability Calendar for an item: per day of <paramref name="month"/> (yyyy-MM, default this
    /// month), what reservations want that day and what is left. Reserved: some is reserved and some is left; Not
    /// Available: nothing is left; Available: nothing reserved that day.
    /// </summary>
    public static async Task<IResult> CalendarAsync(
        string? itemId, string? warehouseId, string? storeId, string? month, IInventoryItemRepository items, IStockBalanceRepository balances, IStorageBinRepository bins,
        IStockReservationRepository reservations, IStockDocumentRepository documents, InventoryActor actor, CancellationToken ct)
    {
        var item = Text.Clean(itemId) is { } id ? await items.GetByIdAsync(id, ct) : null;
        if (!actor.CanSee(item)) return NotFound("Item");

        var first = Text.Clean(month) is { } m && DateTime.TryParseExact(m, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
        var scope = await ScopeAsync(storeId, null, bins, ct);
        var balanceFilter = Builders<StockBalance>.Filter.Eq(x => x.ItemId, item!.Id);
        var reservationFilter = Builders<StockReservation>.Filter.Eq(x => x.ItemId, item.Id)
            & Builders<StockReservation>.Filter.In(x => x.Status, [ReservationStatuses.Active, ReservationStatuses.PartiallyIssued])
            & Builders<StockReservation>.Filter.Ne(x => x.SourceModule, StockDocuments.SourceModule);
        if (Text.Clean(warehouseId) is { } w)
        {
            balanceFilter &= Builders<StockBalance>.Filter.Eq(x => x.WarehouseId, w);
            reservationFilter &= Builders<StockReservation>.Filter.Eq(x => x.WarehouseId, w);
        }

        var onHand = (await balances.FindAsync(balanceFilter, cancellationToken: ct)).Where(b => scope is null || scope.Contains(b.BinId)).Sum(b => b.QuantityOnHand);
        // Held by work orders and other modules, for as long as they are open.
        var otherHeld = (await reservations.FindAsync(reservationFilter, cancellationToken: ct)).Where(r => scope is null || scope.Contains(r.BinId ?? string.Empty))
            .Sum(r => r.QuantityOpen);
        var wanted = (await documents.FindAsync(actor.Filter<StockDocument>() & Builders<StockDocument>.Filter.Eq(x => x.Kind, StockDocumentKinds.Reservation)
                & Builders<StockDocument>.Filter.In(x => x.DocumentStatus, [StockDocumentStatuses.PendingApproval, StockDocumentStatuses.Reserved]), cancellationToken: ct))
            .Where(d => Text.Clean(warehouseId) is not { } wh || d.Warehouse?.WarehouseId == wh)
            .SelectMany(d => d.Lines.Where(l => l.ItemId == item.Id).Select(l => (From: (l.RequiredFrom ?? d.RequiredFrom)?.Date, To: (l.RequiredTo ?? d.RequiredTo)?.Date, l.Quantity)))
            .ToList();

        var today = DateTime.UtcNow.Date;
        var days = Enumerable.Range(0, DateTime.DaysInMonth(first.Year, first.Month)).Select(n => first.AddDays(n)).Select(day =>
        {
            var reserved = wanted.Where(x => x.From <= day && day <= (x.To ?? x.From)).Sum(x => x.Quantity);
            var available = onHand - otherHeld - reserved;
            var status = day < today ? "Past" : available <= 0 ? "Not Available" : reserved > 0 ? "Reserved" : "Available";
            return new CalendarDay(DateOnly.FromDateTime(day), day.ToString("ddd", CultureInfo.InvariantCulture), reserved, Math.Max(0, available), status);
        }).ToList();

        return Results.Ok(new AvailabilityCalendar(item.Id, item.ItemCode, first.ToString("yyyy-MM"), onHand, days));
    }

    private static async Task<HashSet<string>?> ScopeAsync(string? storeId, string? binId, IStorageBinRepository bins, CancellationToken ct)
    {
        if (Text.Clean(binId) is { } bin) return [bin];
        if (Text.Clean(storeId) is not { } store) return null;
        return (await bins.FindAsync(Builders<StorageBin>.Filter.Eq(x => x.StoreId, store), cancellationToken: ct)).Select(b => b.Id).ToHashSet();
    }

    // ================================================================ responses

    public static StockDocumentSummary Totals(StockDocument d)
    {
        var lines = d.Lines;
        var value = lines.Sum(l => Math.Abs(l.Quantity) * l.UnitCost);
        var increase = d.Kind == StockDocumentKinds.Adjustment ? lines.Where(l => l.Quantity > 0).Sum(l => l.Quantity * l.UnitCost) : 0;
        var decrease = d.Kind == StockDocumentKinds.Adjustment ? lines.Where(l => l.Quantity < 0).Sum(l => l.Quantity * l.UnitCost) : 0;
        var period = d.RequiredFrom is { } from
            ? d.RequiredTo is { } to && to != from
                ? from.Month == to.Month && from.Year == to.Year ? $"{from:dd} – {to:dd MMM yyyy}" : $"{from:dd MMM} – {to:dd MMM yyyy}"
                : $"{from:dd MMM yyyy}"
            : null;
        return new StockDocumentSummary(lines.Count, lines.Sum(l => Math.Abs(l.Quantity)), d.Kind == StockDocumentKinds.Receipt ? lines.Sum(l => l.OrderedQty ?? 0) : null,
            Math.Round(value, 2), Math.Round(increase, 2), Math.Round(decrease, 2), Math.Round(increase + decrease, 2), period);
    }

    /// <summary>The status as the screens word it; the stock itself moved when the document was Posted.</summary>
    public static string DisplayStatus(StockDocument d) => d.DocumentStatus != StockDocumentStatuses.Posted ? d.DocumentStatus
        : d.Kind == StockDocumentKinds.Issue ? StockDocumentStatuses.Issued
        : d.Kind == StockDocumentKinds.Receipt && d.SignedOffAt is not null ? StockDocumentStatuses.Approved
        : d.DocumentStatus;

    private static int? Stage(StockDocument d) => d.Kind != StockDocumentKinds.Receipt ? null
        : d.DocumentStatus is not (StockDocumentStatuses.Posted or StockDocumentStatuses.Reversed) ? 0
        : d.SignedOffAt is not null ? 3 : d.VerifiedAt is not null ? 2 : 1;

    private static StockDocumentListRow Row(StockDocument d)
    {
        var totals = Totals(d);
        return new StockDocumentListRow(d.Id, d.DocumentNumber, d.DocumentDate, d.DocumentType, d.ReferenceNo, d.Supplier, StockPlaceResponse.From(d.Warehouse)?.Label,
            StockPlaceResponse.From(d.ToWarehouse)?.Label, d.IssueTo is null ? null : $"{d.IssueToType}: {d.IssueTo}", d.RequestedBy, totals.TotalItems,
            totals.TotalQuantity, d.Kind == StockDocumentKinds.Adjustment ? totals.NetValueChange : totals.TotalValue, d.DocumentStatus, d.CreatedBy, d.CreatedAt, DisplayStatus(d),
            Stage(d));
    }

    public static async Task<StockDocumentResponse> ResponseAsync(StockDocument d, StockDocuments service, CancellationToken ct) =>
        (await ResponsesAsync([d], service, ct))[0];

    /// <summary>Whole documents with the stock behind their lines, which is read once for all of them.</summary>
    public static async Task<IReadOnlyList<StockDocumentResponse>> ResponsesAsync(IReadOnlyList<StockDocument> documents, StockDocuments service, CancellationToken ct)
    {
        var places = documents.SelectMany(d => new[] { d.Warehouse, d.ToWarehouse }).OfType<StockPlace>().ToList();
        var stock = await service.BalancesAsync(documents.SelectMany(d => d.Lines).Select(l => l.ItemId), places.Select(p => p.WarehouseId), ct);
        var scopes = new Dictionary<(string, string?, string?), HashSet<string>?>();
        foreach (var p in places)
        {
            if (!scopes.ContainsKey((p.WarehouseId, p.StoreId, p.BinId))) scopes[(p.WarehouseId, p.StoreId, p.BinId)] = await service.ScopeAsync(p, null, ct);
        }

        HashSet<string>? Scope(StockPlace p) => scopes[(p.WarehouseId, p.StoreId, p.BinId)];
        var byItem = stock.ToLookup(b => b.ItemId);
        return documents.Select(d => Response(d, byItem, Scope(d.Warehouse!), d.ToWarehouse is null ? null : Scope(d.ToWarehouse))).ToList();
    }

    private static StockDocumentResponse Response(StockDocument d, ILookup<string, StockBalance> stock, HashSet<string>? scope, HashSet<string>? toScope)
    {
        var place = d.Warehouse!;
        var live = StockDocumentStatuses.IsEditable(d.DocumentStatus) || d.DocumentStatus == StockDocumentStatuses.PendingApproval;

        var lines = d.Lines.Select(l =>
        {
            var here = StockDocuments.InScope(stock[l.ItemId], l.ItemId, place.WarehouseId, l.BinId is null ? scope : [l.BinId], l.BatchNo).ToList();
            var available = here.Sum(b => b.QuantityAvailable);
            double? availableTo = d.ToWarehouse is null ? null
                : StockDocuments.InScope(stock[l.ItemId], l.ItemId, d.ToWarehouse.WarehouseId, l.ToBinId is null ? toScope : [l.ToBinId], l.BatchNo).Sum(b => b.QuantityOnHand);
            double? system = d.Kind == StockDocumentKinds.Adjustment ? live ? here.Sum(b => b.QuantityOnHand) : l.SystemQty : null;
            var adjustment = d.Kind == StockDocumentKinds.Adjustment && l.CountedQty is { } counted && live ? counted - (system ?? 0) : l.Quantity;
            var outbound = d.Kind is StockDocumentKinds.Issue or StockDocumentKinds.Transfer or StockDocumentKinds.Reservation
                           || (d.Kind == StockDocumentKinds.Adjustment && adjustment < 0);
            var state = !live ? d.DocumentStatus
                : !outbound ? "N/A"
                : Math.Abs(adjustment) <= available + 1e-9 ? "Sufficient" : "Insufficient";
            return new StockDocumentLineResponse(l.LineNo, l.ItemId, l.ItemCode, l.ItemName, l.Specification, l.Uom, l.OrderedQty, adjustment, system, l.CountedQty,
                system is null ? null : system + adjustment, available, availableTo, l.UnitCost,
                Math.Round((d.Kind == StockDocumentKinds.Adjustment ? adjustment : Math.Abs(adjustment)) * l.UnitCost, 2), l.BinId, l.ToBinId, l.BatchNo,
                l.RequiredFrom, l.RequiredTo, l.Remarks, state,
                l.Postings.Select(p => new LinePosting(p.TransactionId, p.TransactionNumber, p.ReservationId, p.ReservationNumber, p.WarehouseId, p.BinId, p.BinCode,
                    p.Quantity, p.Reversed)).ToList());
        }).ToList();

        var summary = Totals(d);
        if (d.Kind == StockDocumentKinds.Adjustment && live)
        {
            // Physical counts: values follow the live system quantity.
            var increase = lines.Where(l => l.Quantity > 0).Sum(l => l.Total);
            var decrease = lines.Where(l => l.Quantity < 0).Sum(l => l.Total);
            summary = summary with { IncreaseValue = Math.Round(increase, 2), DecreaseValue = Math.Round(decrease, 2), NetValueChange = Math.Round(increase + decrease, 2) };
        }

        return new StockDocumentResponse(d.Id, d.Kind, d.DocumentNumber, d.DocumentDate, d.DocumentType, d.ReasonCategory, d.ReferenceNo, d.Supplier,
            StockPlaceResponse.From(d.Warehouse), StockPlaceResponse.From(d.ToWarehouse), d.IssueToType, d.IssueTo, d.RequestedBy, d.Department, d.Project,
            d.RequiredFrom, d.RequiredTo, d.Remarks, d.DocumentStatus, lines, summary, d.Attachments, Workflow(d), d.History, Actions(d), d.PostedAt, d.PostedBy,
            d.CreatedBy, d.CreatedAt, d.UpdatedBy, d.UpdatedAt, DisplayStatus(d), Stage(d),
            d.Kind == StockDocumentKinds.Receipt && d.DocumentStatus == StockDocumentStatuses.Posted ? d.GrnStatus ?? GrnStatuses.PendingQc : null);
    }

    public static string[] StepNames(string kind) => kind switch
    {
        StockDocumentKinds.Receipt => ["Received (Stores)", "Verified (Supervisor)", "Approved (Inventory)"],
        StockDocumentKinds.Issue => ["Created (Requester)", "Approved (Supervisor)", "Issued (Inventory)"],
        StockDocumentKinds.Transfer => ["Created", "Pending", "Approved"],
        StockDocumentKinds.Adjustment => ["Created (Initiator)", "Pending (Manager)", "Approved (Inventory)"],
        _ => ["Requested (Requester)", "Approved (Operations Manager)", "Material Issuance (Stores)"],
    };

    /// <summary>The Approval Workflow strip: which steps are Done, which is Current, and who did them when.</summary>
    public static IReadOnlyList<WorkflowStep> Workflow(StockDocument d)
    {
        StockDocumentEvent? Last(string action) => d.History.LastOrDefault(e => e.Action == action);
        var created = d.History.FirstOrDefault();
        var submitted = Last("Submitted");
        var decided = d.DocumentStatus == StockDocumentStatuses.Rejected ? Last("Rejected") : Last("Approved");
        var names = StepNames(d.Kind);
        var status = d.DocumentStatus;

        WorkflowStep Step(int index, string state, StockDocumentEvent? e, string? note = null) => new(names[index], state, e?.By, e?.At, note ?? e?.Comment);

        if (d.Kind == StockDocumentKinds.Receipt)
        {
            var verified = d.VerifiedAt is null ? null : Last("Verified");
            return status switch
            {
                StockDocumentStatuses.Posted when d.SignedOffAt is not null => [Step(0, "Done", Last("Posted")), Step(1, "Done", verified), Step(2, "Done", decided)],
                StockDocumentStatuses.Posted when verified is not null => [Step(0, "Done", Last("Posted")), Step(1, "Done", verified), Step(2, "Current", null, "Awaiting approval")],
                StockDocumentStatuses.Posted => [Step(0, "Done", Last("Posted")), Step(1, "Current", null, "Awaiting verification"), Step(2, "Pending", null)],
                StockDocumentStatuses.Reversed => [Step(0, "Done", Last("Posted")), Step(1, verified is null ? "Pending" : "Done", verified), Step(2, "Reversed", Last("Reversed"))],
                StockDocumentStatuses.PendingApproval => [Step(0, "Current", submitted, "Awaiting approval to post"), Step(1, "Pending", null), Step(2, "Pending", null)],
                StockDocumentStatuses.Cancelled => [Step(0, "Cancelled", Last("Cancelled")), Step(1, "Pending", null), Step(2, "Pending", null)],
                StockDocumentStatuses.Rejected => [Step(0, "Rejected", decided), Step(1, "Pending", null), Step(2, "Pending", null)],
                _ => [Step(0, "Current", null, "Not posted"), Step(1, "Pending", null), Step(2, "Pending", null)],
            };
        }

        if (d.Kind == StockDocumentKinds.Issue)
        {
            var posted = Last("Posted");
            return status switch
            {
                // An issue may be posted without asking for approval first; whoever posts it then stands for both steps.
                StockDocumentStatuses.Posted => [Step(0, "Done", created), Step(1, "Done", decided ?? posted), Step(2, "Done", posted)],
                StockDocumentStatuses.Reversed => [Step(0, "Done", created), Step(1, "Done", decided ?? posted), Step(2, "Reversed", Last("Reversed"))],
                StockDocumentStatuses.PendingApproval => [Step(0, "Done", created), Step(1, "Current", submitted, "Awaiting approval"), Step(2, "Pending", null)],
                StockDocumentStatuses.Cancelled => [Step(0, "Done", created), Step(1, "Cancelled", Last("Cancelled")), Step(2, "Pending", null)],
                StockDocumentStatuses.Rejected => [Step(0, "Done", created), Step(1, "Rejected", decided), Step(2, "Pending", null)],
                _ => [Step(0, "Done", created), Step(1, "Current", null, "Not issued"), Step(2, "Pending", null)],
            };
        }

        if (d.Kind == StockDocumentKinds.Reservation)
        {
            return status switch
            {
                StockDocumentStatuses.Draft => [Step(0, "Current", null, "Not submitted"), Step(1, "Pending", null), Step(2, "Pending", null)],
                StockDocumentStatuses.PendingApproval => [Step(0, "Done", submitted), Step(1, "Current", null, "Awaiting approval"), Step(2, "Pending", null)],
                StockDocumentStatuses.Rejected => [Step(0, "Done", submitted), Step(1, "Rejected", decided), Step(2, "Pending", null)],
                StockDocumentStatuses.Reserved => [Step(0, "Done", submitted), Step(1, "Done", decided), Step(2, "Current", null, "Awaiting issue")],
                StockDocumentStatuses.Issued => [Step(0, "Done", submitted), Step(1, "Done", decided), Step(2, "Done", Last("Issued"))],
                _ => [Step(0, "Done", submitted ?? created), Step(1, decided is null ? "Pending" : "Done", decided), Step(2, status, Last(status) ?? Last("Cancelled"))],
            };
        }

        return status switch
        {
            StockDocumentStatuses.Draft => [Step(0, "Done", created), Step(1, "Current", null, "Awaiting submission"), Step(2, "Pending", null)],
            StockDocumentStatuses.PendingApproval => [Step(0, "Done", created), Step(1, "Current", submitted, "Awaiting approval"), Step(2, "Pending", null)],
            StockDocumentStatuses.Rejected => [Step(0, "Done", created), Step(1, "Rejected", decided), Step(2, "Pending", null)],
            StockDocumentStatuses.Cancelled => [Step(0, "Done", created), Step(1, "Cancelled", Last("Cancelled")), Step(2, "Pending", null)],
            _ => [Step(0, "Done", created), Step(1, "Done", submitted), Step(2, "Done", decided)],
        };
    }

    /// <summary>The buttons the document's state allows.</summary>
    public static IReadOnlyList<string> Actions(StockDocument d)
    {
        var needsApproval = StockDocumentKinds.Of(d.Kind).NeedsApproval;
        var actions = d.DocumentStatus switch
        {
            StockDocumentStatuses.Draft or StockDocumentStatuses.Rejected => needsApproval
                ? new List<string> { "edit", "delete", "submit", "cancel" }
                : ["edit", "delete", "post", "submit", "cancel"],
            StockDocumentStatuses.PendingApproval => ["approve", "reject", "cancel"],
            StockDocumentStatuses.Posted when d.Kind == StockDocumentKinds.Receipt && d.VerifiedAt is null => ["verify", "reverse"],
            StockDocumentStatuses.Posted when d.Kind == StockDocumentKinds.Receipt && d.SignedOffAt is null => ["approve", "reverse"],
            StockDocumentStatuses.Posted when d.Kind == StockDocumentKinds.Issue => ["return", "reverse"],
            StockDocumentStatuses.Posted => ["reverse"],
            StockDocumentStatuses.Reserved => ["issue", "release", "cancel"],
            StockDocumentStatuses.Cancelled => ["delete"],
            _ => [],
        };
        actions.Add("attach");
        return actions;
    }
}
