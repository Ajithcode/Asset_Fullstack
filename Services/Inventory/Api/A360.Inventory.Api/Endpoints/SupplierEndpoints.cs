using System.Text.RegularExpressions;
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
/// Inventory › Supplier: supplier details, contract, contacts, the items they supply, and spend / orders / on-time
/// delivery from the stock ledger and purchase requests. Suppliers are the Master Data Management supplier records,
/// so both screens show one list. Items, batches and receipts refer to a supplier by name (or code).
/// </summary>
public static class SupplierEndpoints
{
    public const string Root = "/api/inventory/suppliers";

    public static IEndpointRouteBuilder MapSupplierEndpoints(this IEndpointRouteBuilder routes)
    {
        var root = routes.MapGroup(Root).WithTags("Inventory · Supplier");
        root.MapGet("/", ListAsync).WithName("ListInventorySuppliers");
        root.MapGet("/summary", SummaryAsync).WithName("InventorySupplierSummary");
        root.MapGet("/form-options", FormOptionsAsync).WithName("InventorySupplierFormOptions");
        root.MapGet("/{id}", GetAsync).WithName("GetInventorySupplier");
        root.MapGet("/{id}/items", ItemsAsync).WithName("InventorySupplierItems");
        root.MapGet("/{id}/orders", OrdersAsync).WithName("InventorySupplierOrders");
        root.MapGet("/{id}/performance", PerformanceAsync).WithName("InventorySupplierPerformance");
        root.MapPost("/", CreateAsync).WithName("CreateInventorySupplier");
        root.MapPut("/{id}", UpdateAsync).WithName("UpdateInventorySupplier");
        root.MapPut("/{id}/status", SetStatusAsync).WithName("SetInventorySupplierStatus");
        root.MapDelete("/{id}", DeleteAsync).WithName("DeleteInventorySupplier");
        return routes;
    }

    // ================================================================ reads

    /// <param name="search">Supplier name, code, contact person, email or phone.</param>
    /// <param name="contractState">No Contract, Not Started, Active, Expiring Soon or Expired.</param>
    public static async Task<IResult> ListAsync(string? search, string? category, string? status, string? contractState, int? page, int? pageSize,
        ISupplierRecordRepository suppliers, IInventoryItemRepository items, IStockTransactionRepository transactions, IPurchaseRequestRepository requests,
        InventoryPreferences preferences, InventoryActor actor, CancellationToken ct)
    {
        var window = (await preferences.GetAsync(actor.ClientId, ct)).Supplier.ExpiryWindowDays;
        var pattern = Text.Search(search);
        var rows = (await suppliers.FindAsync(Visible(actor), Builders<SupplierRecord>.Sort.Ascending(x => x.Code), cancellationToken: ct))
            .Where(s => Text.Matches(pattern, s.SupplierName, s.Code, s.PrimaryContact, s.Email, s.Phone))
            .Where(s => Text.Clean(category) is not { } c || Text.Is(c, "All") || Text.Is(s.Category, c))
            .Where(s => Text.Clean(status) is not { } st || Text.Is(st, "All") || Text.Is(StatusOf(s), st))
            .Where(s => Text.Clean(contractState) is not { } cs || Text.Is(cs, "All") || Text.Is(SupplierLists.ContractState(s, DateTime.UtcNow.Date, window), cs))
            .ToList();
        var counts = await PreferredCountsAsync(items, actor, ct);
        var slice = Paging.Slice(rows, page, pageSize);
        var trade = await TradeAsync(transactions, requests, actor, ct);
        return Results.Ok(new PagedResult<SupplierResponse>(slice.Items.Select(s => View(s, counts, window, Spend(s, trade).Item1)).ToList(), slice.Total, slice.Page,
            slice.PageSize));
    }

    public static async Task<IResult> SummaryAsync(ISupplierRecordRepository suppliers, IStockTransactionRepository transactions, IPurchaseRequestRepository requests,
        InventoryPreferences preferences, InventoryActor actor, CancellationToken ct)
    {
        var window = (await preferences.GetAsync(actor.ClientId, ct)).Supplier.ExpiryWindowDays;
        var trade = await TradeAsync(transactions, requests, actor, ct);
        var yearStart = YearStart();
        var rows = await suppliers.FindAsync(Visible(actor), cancellationToken: ct);
        var today = DateTime.UtcNow.Date;
        var states = rows.Select(s => SupplierLists.ContractState(s, today, window)).ToList();
        return Results.Ok(new SupplierSummary(rows.Count, rows.Count(s => StatusOf(s) == SupplierStatuses.Active), states.Count(s => s is "Active" or "Expiring Soon"),
            states.Count(s => s == "Expiring Soon"), states.Count(s => s == "Expired"), rows.Count(s => StatusOf(s) == SupplierStatuses.OnHold),
            rows.Count(s => StatusOf(s) == SupplierStatuses.Inactive), rows.Count(s => StatusOf(s) == SupplierStatuses.Blacklisted),
            Math.Round(trade.Receipts.Where(t => t.TransactionDate >= yearStart && rows.Any(s => Is(s, t.Supplier))).Sum(t => t.TotalCost), 2)));
    }

    public static async Task<IResult> FormOptionsAsync(ISupplierRecordRepository suppliers, InventoryPreferences preferences, InventoryActor actor, CancellationToken ct)
    {
        var defaults = (await preferences.GetAsync(actor.ClientId, ct)).Supplier;
        var rows = await suppliers.FindAsync(Visible(actor), cancellationToken: ct);
        return Results.Ok(new SupplierFormOptions(NextCode(rows), NextContractNo(rows),
            SupplierLists.Categories.Concat(rows.Select(r => r.Category).OfType<string>()).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            SupplierStatuses.All, SupplierLists.PaymentTerms, SupplierLists.Currencies, ["No Contract", "Not Started", "Active", "Expiring Soon", "Expired"],
            defaults.DefaultPaymentTerms, defaults.DefaultCurrency));
    }

    /// <summary>The detail panel: Overview, Spend Summary (Spend YTD, Total Orders, On-time Delivery) and recent activity.</summary>
    public static async Task<IResult> GetAsync(string id, ISupplierRecordRepository suppliers, IInventoryItemRepository items,
        IStockTransactionRepository transactions, IPurchaseRequestRepository requests, InventoryPreferences preferences, InventoryActor actor, CancellationToken ct)
    {
        var supplier = await FindAsync(id, suppliers, actor, ct);
        if (supplier is null) return NotFound("Supplier");
        var trade = await TradeAsync(transactions, requests, actor, ct);
        var (spend, activity) = Spend(supplier, trade);
        var window = (await preferences.GetAsync(actor.ClientId, ct)).Supplier.ExpiryWindowDays;
        return Results.Ok(new SupplierDetail(View(supplier, await PreferredCountsAsync(items, actor, ct), window, spend), spend, activity.Take(10).ToList(),
            Trend(supplier, trade)));
    }

    public static async Task<IResult> PerformanceAsync(string id, ISupplierRecordRepository suppliers, IStockTransactionRepository transactions,
        IPurchaseRequestRepository requests, InventoryActor actor, CancellationToken ct)
    {
        var supplier = await FindAsync(id, suppliers, actor, ct);
        if (supplier is null) return NotFound("Supplier");
        var trade = await TradeAsync(transactions, requests, actor, ct);
        var (spend, activity) = Spend(supplier, trade);
        return Results.Ok(new { spend, activity, trend = Trend(supplier, trade) });
    }

    /// <summary>
    /// Purchase Orders tab, newest first: the supplier's purchase requests (cancelled ones left out), and posted purchase
    /// receipts whose PO reference is not one of them, one row per reference.
    /// </summary>
    public static async Task<IResult> OrdersAsync(string id, ISupplierRecordRepository suppliers, IPurchaseRequestRepository requests, IStockDocumentRepository documents,
        InventoryActor actor, CancellationToken ct)
    {
        var supplier = await FindAsync(id, suppliers, actor, ct);
        if (supplier is null) return NotFound("Supplier");

        var receipts = (await documents.FindAsync(actor.Filter<StockDocument>() & Builders<StockDocument>.Filter.Eq(x => x.Kind, StockDocumentKinds.Receipt)
                & Builders<StockDocument>.Filter.Eq(x => x.DocumentStatus, StockDocumentStatuses.Posted) & Builders<StockDocument>.Filter.Ne(x => x.ReferenceNo, null),
                cancellationToken: ct))
            .ToLookup(d => d.ReferenceNo!.Trim().ToUpperInvariant());
        var all = await requests.FindAsync(actor.Filter<InventoryPurchaseRequest>(), cancellationToken: ct);
        var known = all.Select(r => r.RequestNumber.ToUpperInvariant()).ToHashSet();

        var rows = all.Where(r => r.RequestStatus != PurchaseRequestStatuses.Cancelled).Select(r => (Request: r, Lines: r.Lines.Where(l => Is(supplier, l.Supplier)).ToList()))
            .Where(x => x.Lines.Count > 0)
            .Select(x =>
            {
                var itemIds = x.Lines.Select(l => l.ItemId).ToHashSet();
                var arrived = receipts[x.Request.RequestNumber.ToUpperInvariant()].Any(d => d.Lines.Any(l => itemIds.Contains(l.ItemId) && l.Quantity > 0));
                var status = !PurchaseRequestStatuses.IsOpen(x.Request.RequestStatus) ? "Received" : arrived ? "Partially Received" : "Open";
                return new SupplierOrderRow(x.Request.RequestNumber, x.Request.CreatedAt ?? DateTime.UtcNow, x.Lines.Count,
                    Math.Round(x.Lines.Sum(l => l.Quantity * l.UnitCost), 2), status, "Purchase Request", x.Request.RequiredBy);
            })
            .Concat(receipts.Where(g => !known.Contains(g.Key)).Select(g => (g.Key, Mine: g.Where(d => Is(supplier, d.Supplier)).ToList())).Where(x => x.Mine.Count > 0)
                .Select(x =>
                {
                    // Several receipts against one order repeat its Ordered Qty, so take it once per item.
                    var items = x.Mine.SelectMany(d => d.Lines).GroupBy(l => l.ItemId)
                        .Select(g => (Ordered: g.Max(l => l.OrderedQty ?? 0), Received: g.Sum(l => l.Quantity), Cost: g.Max(l => l.UnitCost))).ToList();
                    return new SupplierOrderRow(x.Key, x.Mine.Min(d => d.DocumentDate), items.Count, Math.Round(items.Sum(i => Math.Max(i.Ordered, i.Received) * i.Cost), 2),
                        items.Any(i => i.Received + 1e-9 < i.Ordered) ? "Partially Received" : "Received", "Stock Receipt", null);
                }))
            .OrderByDescending(r => r.Date).ToList();
        return Results.Ok(rows);
    }

    /// <summary>Supplied items: items with the supplier as preferred supplier, and items received from them.</summary>
    public static async Task<IResult> ItemsAsync(string id, ISupplierRecordRepository suppliers, IInventoryItemRepository items,
        IStockTransactionRepository transactions, IStockBalanceRepository balances, InventoryActor actor, CancellationToken ct)
    {
        var supplier = await FindAsync(id, suppliers, actor, ct);
        if (supplier is null) return NotFound("Supplier");

        var receipts = (await transactions.FindAsync(actor.Filter<StockTransaction>() & Builders<StockTransaction>.Filter.Eq(x => x.TransactionType, StockTransactionTypes.Receipt)
                & Builders<StockTransaction>.Filter.Ne(x => x.Status, StockTransactionStatuses.Reversed) & Builders<StockTransaction>.Filter.Ne(x => x.Supplier, null),
                cancellationToken: ct))
            .Where(t => Is(supplier, t.Supplier)).ToList();
        var preferred = (await items.FindAsync(ItemMasterEndpoints.ItemsOf(actor), cancellationToken: ct)).Where(i => Is(supplier, i.PreferredSupplier)).ToList();
        var ids = preferred.Select(i => i.Id).Concat(receipts.Select(t => t.ItemId)).Distinct().ToList();
        var itemRows = (await items.FindAsync(Builders<InventoryItem>.Filter.In(x => x.Id, ids), cancellationToken: ct)).ToDictionary(i => i.Id);
        var stock = (await balances.FindAsync(Builders<StockBalance>.Filter.In(x => x.ItemId, ids), cancellationToken: ct))
            .GroupBy(b => b.ItemId).ToDictionary(g => g.Key, g => g.Sum(b => b.QuantityOnHand));

        var rows = ids.Where(itemRows.ContainsKey).Select(itemId =>
        {
            var item = itemRows[itemId];
            var mine = receipts.Where(t => t.ItemId == itemId).OrderByDescending(t => t.TransactionDate).ToList();
            return new SuppliedItem(item.Id, item.ItemCode, item.ItemName, item.Category, item.Uom, Is(supplier, item.PreferredSupplier), item.UnitCost,
                mine.FirstOrDefault()?.UnitCost ?? item.UnitCost, mine.Sum(t => t.Quantity), mine.FirstOrDefault()?.TransactionDate, stock.GetValueOrDefault(itemId),
                item.LeadTimeDays);
        }).OrderBy(r => r.ItemCode).ToList();
        return Results.Ok(rows);
    }

    // ================================================================ writes

    public static async Task<IResult> CreateAsync(SaveSupplierRequest request, ISupplierRecordRepository suppliers, IInventoryItemRepository items,
        InventoryPreferences preferences, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);

        var all = await suppliers.FindAsync(Builders<SupplierRecord>.Filter.Eq(x => x.ClientId, actor.ClientId), cancellationToken: ct);
        var supplier = new SupplierRecord { ClientId = actor.ClientId, TenantId = actor.TenantId, CreatedBy = actor.UserName, CreatedAt = DateTime.UtcNow };
        var defaults = (await preferences.GetAsync(actor.ClientId, ct)).Supplier;
        Apply(supplier, request, all, defaults);
        supplier.Code = Text.Clean(request.Code)?.ToUpperInvariant() ?? NextCode(all);
        if (Clash(supplier, all) is { } clash) return clash;

        await suppliers.CreateAsync(supplier, ct);
        await log.LogAsync("Supplier", supplier.Id, supplier.SupplierName, EventAction.Created, ct);
        return Results.Created($"{Root}/{supplier.Id}", View(supplier, await PreferredCountsAsync(items, actor, ct), defaults.ExpiryWindowDays));
    }

    /// <summary>Edits a supplier; a new name is carried to the items that have it as preferred supplier.</summary>
    public static async Task<IResult> UpdateAsync(string id, SaveSupplierRequest request, ISupplierRecordRepository suppliers, IInventoryItemRepository items,
        InventoryPreferences preferences, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);
        var supplier = await FindAsync(id, suppliers, actor, ct);
        if (supplier is null) return NotFound("Supplier");

        var all = await suppliers.FindAsync(Builders<SupplierRecord>.Filter.Eq(x => x.ClientId, supplier.ClientId), cancellationToken: ct);
        var (oldName, oldCode) = (supplier.SupplierName, supplier.Code);
        var defaults = (await preferences.GetAsync(actor.ClientId, ct)).Supplier;
        Apply(supplier, request, all, defaults);
        supplier.Code = Text.Clean(request.Code)?.ToUpperInvariant() ?? supplier.Code;
        if (Clash(supplier, all) is { } clash) return clash;

        supplier.UpdatedBy = actor.UserName;
        supplier.UpdatedAt = DateTime.UtcNow;
        await suppliers.UpdateAsync(supplier.Id, supplier, ct);

        if (!Text.Is(oldName, supplier.SupplierName) || !Text.Is(oldCode, supplier.Code))
        {
            foreach (var item in await items.FindAsync(ItemMasterEndpoints.ItemsOf(actor), cancellationToken: ct))
            {
                if (!Text.Is(item.PreferredSupplier, oldName) && !Text.Is(item.PreferredSupplier, oldCode)) continue;
                item.PreferredSupplier = supplier.SupplierName;
                item.UpdatedBy = actor.UserName;
                item.UpdatedAt = DateTime.UtcNow;
                await items.UpdateAsync(item.Id, item, ct);
            }
        }

        await log.LogAsync("Supplier", supplier.Id, supplier.SupplierName, EventAction.Updated, ct);
        return Results.Ok(View(supplier, await PreferredCountsAsync(items, actor, ct), defaults.ExpiryWindowDays));
    }

    /// <summary>Active, On Hold, Inactive or Blacklisted. The reason is optional (the screen has no field for it) and goes to the event log.</summary>
    public static async Task<IResult> SetStatusAsync(string id, SupplierStatusRequest request, ISupplierRecordRepository suppliers, IInventoryItemRepository items,
        InventoryPreferences preferences, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var supplier = await FindAsync(id, suppliers, actor, ct);
        if (supplier is null) return NotFound("Supplier");
        var status = SupplierStatuses.All.FirstOrDefault(s => Text.Is(s, request.Status));
        if (status is null) return Invalid(new() { ["Status"] = [$"Status must be one of: {string.Join(", ", SupplierStatuses.All)}."] });
        var reason = Text.Clean(request.Reason);

        supplier.Status = status;
        supplier.UpdatedBy = actor.UserName;
        supplier.UpdatedAt = DateTime.UtcNow;
        await suppliers.UpdateAsync(supplier.Id, supplier, ct);
        await log.LogDetailedAsync("Supplier", supplier.Id, supplier.SupplierName, EventAction.Updated, reason is null ? status : $"{status}: {reason}", ct);
        return Results.Ok(View(supplier, await PreferredCountsAsync(items, actor, ct), (await preferences.GetAsync(actor.ClientId, ct)).Supplier.ExpiryWindowDays));
    }

    /// <summary>
    /// Deletes a supplier nothing refers to. One that is an item's preferred supplier or on an open purchase request is
    /// kept; one with receipts is kept for the history (set it Inactive instead).
    /// </summary>
    public static async Task<IResult> DeleteAsync(string id, ISupplierRecordRepository suppliers, IInventoryItemRepository items,
        IStockTransactionRepository transactions, IPurchaseRequestRepository requests, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var supplier = await FindAsync(id, suppliers, actor, ct);
        if (supplier is null) return NotFound("Supplier");

        var preferred = (await items.FindAsync(ItemMasterEndpoints.ItemsOf(actor), cancellationToken: ct)).Count(i => Is(supplier, i.PreferredSupplier));
        if (preferred > 0) return Problem(409, $"{supplier.SupplierName} is the preferred supplier of {preferred} item(s); change them first or set the supplier Inactive.");
        var open = (await requests.FindAsync(actor.Filter<InventoryPurchaseRequest>() & Builders<InventoryPurchaseRequest>.Filter.In(x => x.RequestStatus,
            PurchaseRequestStatuses.Open), cancellationToken: ct)).Where(r => r.Lines.Any(l => Is(supplier, l.Supplier))).ToList();
        if (open.Count > 0) return Problem(409, $"{supplier.SupplierName} is on open purchase request(s) {string.Join(", ", open.Select(r => r.RequestNumber))}.");
        var received = (await transactions.FindAsync(actor.Filter<StockTransaction>() & Builders<StockTransaction>.Filter.Ne(x => x.Supplier, null), cancellationToken: ct))
            .Any(t => Is(supplier, t.Supplier));
        if (received) return Problem(409, $"Stock has been received from {supplier.SupplierName}; the supplier is kept for the history. Set it Inactive instead.");

        await suppliers.DeleteAsync(supplier.Id, ct);
        await log.LogAsync("Supplier", supplier.Id, supplier.SupplierName, EventAction.Deleted, ct);
        return Results.NoContent();
    }

    // ================================================================ helpers

    private static FilterDefinition<SupplierRecord> Visible(InventoryActor actor) =>
        actor.Filter<SupplierRecord>() & Builders<SupplierRecord>.Filter.Ne(x => x.IsDeleted, true);

    private static async Task<SupplierRecord?> FindAsync(string id, ISupplierRecordRepository suppliers, InventoryActor actor, CancellationToken ct)
    {
        var supplier = await suppliers.GetByIdAsync(id, ct);
        return actor.CanSee(supplier) && !supplier!.IsDeleted ? supplier : null;
    }

    private static string StatusOf(SupplierRecord s) => SupplierStatuses.All.FirstOrDefault(v => Text.Is(v, s.Status)) ?? s.Status ?? SupplierStatuses.Active;

    /// <summary>Whether a supplier name / code written on an item, batch or receipt is this supplier.</summary>
    public static bool Is(SupplierRecord s, string? text) => Text.Is(text, s.SupplierName) || Text.Is(text, s.Code);

    private static IResult? Clash(SupplierRecord supplier, IReadOnlyList<SupplierRecord> all)
    {
        if (all.Any(s => s.Id != supplier.Id && Text.Is(s.Code, supplier.Code))) return Problem(409, $"A supplier with code {supplier.Code} already exists.");
        if (all.Any(s => s.Id != supplier.Id && Text.Is(s.SupplierName, supplier.SupplierName))) return Problem(409, $"Supplier {supplier.SupplierName} already exists.");
        if (supplier.ContractNo is { } no && all.Any(s => s.Id != supplier.Id && Text.Is(s.ContractNo, no))) return Problem(409, $"Contract No. {no} is already used.");
        return null;
    }

    private static DateTime? Day(DateTime? value) => value is { } v ? DateTime.SpecifyKind(v.Date, DateTimeKind.Utc) : null;

    private static void Apply(SupplierRecord s, SaveSupplierRequest r, IReadOnlyList<SupplierRecord> all, SupplierPreferences defaults)
    {
        s.SupplierName = Text.Clean(r.SupplierName)!;
        s.Category = Text.Clean(r.Category);
        s.PrimaryContact = Text.Clean(r.ContactPerson);
        s.Email = Text.Clean(r.Email)!.ToLowerInvariant();
        s.Phone = Text.Clean(r.Phone);
        s.Address = Text.Clean(r.Address);
        s.Status = SupplierStatuses.All.FirstOrDefault(v => Text.Is(v, r.Status)) ?? s.Status ?? SupplierStatuses.Active;
        s.Website = Text.Clean(r.Website) ?? s.Website;
        s.Country = Text.Clean(r.Country) ?? s.Country;
        s.SupplierLogo = Text.Clean(r.SupplierLogo) ?? s.SupplierLogo;
        s.PaymentTerms = SupplierLists.PaymentTerms.FirstOrDefault(p => Text.Is(p, r.PaymentTerms)) ?? Text.Clean(r.PaymentTerms) ?? s.PaymentTerms ?? defaults.DefaultPaymentTerms;
        s.Currency = Text.Clean(r.Currency)?.ToUpperInvariant() ?? s.Currency ?? defaults.DefaultCurrency;
        s.ContractStart = Day(r.ContractStart);
        s.ContractEnd = Day(r.ContractEnd);
        s.ContractNo = Text.Clean(r.ContractNo)?.ToUpperInvariant() ?? (s.ContractStart is not null || s.ContractEnd is not null ? s.ContractNo ?? NextContractNo(all) : null);
        s.Notes = Text.Clean(r.Notes) ?? s.Notes;
        s.Rating = r.Rating ?? s.Rating;
        s.PricePercent = r.Price ?? s.PricePercent;
        if (r.Quality is { } quality && quality != s.QualityPercent)
        {
            s.QualityPercent = quality;
            s.QualityHistory.Add(new SupplierQualityPoint { Percent = quality, At = DateTime.UtcNow });
        }

        if (r.Contacts is not null)
        {
            s.Contacts = r.Contacts.Select(c => new SupplierContact { Name = Text.Clean(c.Name)!, Designation = Text.Clean(c.Designation), Phone = Text.Clean(c.Phone),
                Email = Text.Clean(c.Email)?.ToLowerInvariant(), IsPrimary = c.IsPrimary == true }).ToList();
        }
    }

    /// <summary>SUP-0001: one more than the highest SUP-nnnn code in use.</summary>
    public static string NextCode(IEnumerable<SupplierRecord> all)
    {
        var max = all.Select(s => Regex.Match(s.Code ?? "", @"^SUP-(\d+)$", RegexOptions.IgnoreCase)).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value))
            .DefaultIfEmpty(0).Max();
        return $"SUP-{max + 1:D4}";
    }

    /// <summary>CONT-2026-001: one more than the highest this year.</summary>
    public static string NextContractNo(IEnumerable<SupplierRecord> all)
    {
        var year = DateTime.UtcNow.Year;
        var max = all.Select(s => Regex.Match(s.ContractNo ?? "", $@"^CONT-{year}-(\d+)$", RegexOptions.IgnoreCase)).Where(m => m.Success)
            .Select(m => int.Parse(m.Groups[1].Value)).DefaultIfEmpty(0).Max();
        return $"CONT-{year}-{max + 1:D3}";
    }

    private static async Task<List<string>> PreferredCountsAsync(IInventoryItemRepository items, InventoryActor actor, CancellationToken ct) =>
        (await items.FindAsync(ItemMasterEndpoints.ItemsOf(actor) & Builders<InventoryItem>.Filter.Ne(x => x.PreferredSupplier, null), cancellationToken: ct))
            .Select(i => i.PreferredSupplier!.Trim().ToLowerInvariant()).ToList();

    private static SupplierResponse View(SupplierRecord s, IReadOnlyList<string> preferredSuppliers, int expiringDays, SupplierSpend? spend = null)
    {
        var today = DateTime.UtcNow.Date;
        var (name, code) = (s.SupplierName.Trim().ToLowerInvariant(), (s.Code ?? "").Trim().ToLowerInvariant());
        return new SupplierResponse(s.Id, s.Code ?? "", s.SupplierName, s.Category, StatusOf(s), s.PrimaryContact, s.Phone, s.Email, s.Address, s.Website, s.Country,
            s.SupplierLogo, s.ContractNo, s.PaymentTerms, s.ContractStart, s.ContractEnd, s.Currency, SupplierLists.ContractState(s, today, expiringDays),
            s.ContractEnd is { } end ? (int)(end.Date - today).TotalDays : null, s.Contacts, s.Notes, preferredSuppliers.Count(p => p == name || p == code),
            s.CreatedBy, s.CreatedAt, s.UpdatedBy, s.UpdatedAt, s.Rating, s.QualityPercent, s.PricePercent, spend?.SpendYtd, spend?.TotalOrders, spend?.OnTimeDelivery);
    }

    /// <summary>Receipts from any supplier and purchase requests not cancelled, since the start of last year.</summary>
    private sealed record Trade(List<StockTransaction> Receipts, List<InventoryPurchaseRequest> Requests);

    private static DateTime YearStart() => new(DateTime.UtcNow.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static async Task<Trade> TradeAsync(IStockTransactionRepository transactions, IPurchaseRequestRepository requests, InventoryActor actor, CancellationToken ct)
    {
        var from = YearStart().AddYears(-1);
        var receipts = await transactions.FindAsync(actor.Filter<StockTransaction>() & Builders<StockTransaction>.Filter.Eq(x => x.TransactionType, StockTransactionTypes.Receipt)
                & Builders<StockTransaction>.Filter.Ne(x => x.Status, StockTransactionStatuses.Reversed) & Builders<StockTransaction>.Filter.Ne(x => x.Supplier, null)
                & Builders<StockTransaction>.Filter.Gte(x => x.TransactionDate, from), cancellationToken: ct);
        var prs = await requests.FindAsync(actor.Filter<InventoryPurchaseRequest>() & Builders<InventoryPurchaseRequest>.Filter.Gte(x => x.CreatedAt, from)
            & Builders<InventoryPurchaseRequest>.Filter.Ne(x => x.RequestStatus, PurchaseRequestStatuses.Cancelled), cancellationToken: ct);
        return new Trade(receipts, prs);
    }

    private static DateTime DeliveredAt(InventoryPurchaseRequest r) => r.ReceivedAt ?? r.UpdatedAt ?? DateTime.UtcNow;

    private static bool OnTime(InventoryPurchaseRequest r) => r.RequiredBy is null || DeliveredAt(r).Date <= r.RequiredBy.Value.Date;

    /// <summary>The last 12 months, this one last.</summary>
    private static List<SupplierTrendPoint> Trend(SupplierRecord supplier, Trade trade)
    {
        var delivered = trade.Requests.Where(r => r.RequestStatus == PurchaseRequestStatuses.Received && r.Lines.Any(l => Is(supplier, l.Supplier))).ToList();
        var thisMonth = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        return Enumerable.Range(-11, 12).Select(n => thisMonth.AddMonths(n)).Select(month =>
        {
            var mine = delivered.Where(r => DeliveredAt(r) >= month && DeliveredAt(r) < month.AddMonths(1)).ToList();
            return new SupplierTrendPoint(month.ToString("MMM yyyy"), mine.Count == 0 ? null : Math.Round(100.0 * mine.Count(OnTime) / mine.Count, 1),
                supplier.QualityHistory.Where(q => q.At < month.AddMonths(1)).MaxBy(q => q.At)?.Percent);
        }).ToList();
    }

    private static (SupplierSpend, List<SupplierActivity>) Spend(SupplierRecord supplier, Trade trade)
    {
        var now = DateTime.UtcNow;
        var yearStart = YearStart();
        var receipts = trade.Receipts.Where(t => Is(supplier, t.Supplier)).ToList();
        var thisYear = receipts.Where(t => t.TransactionDate >= yearStart).ToList();

        var prs = trade.Requests.Where(r => r.CreatedAt >= yearStart && r.Lines.Any(l => Is(supplier, l.Supplier))).ToList();
        var delivered = prs.Where(r => r.RequestStatus == PurchaseRequestStatuses.Received).ToList();
        var onTime = delivered.Count(OnTime);

        var monthly = Enumerable.Range(1, now.Month).Select(m => new MonthlySpend(new DateTime(now.Year, m, 1).ToString("MMM yyyy"),
            Math.Round(thisYear.Where(t => t.TransactionDate.Month == m).Sum(t => t.TotalCost), 2))).ToList();
        var spend = new SupplierSpend(supplier.Currency ?? "INR", Math.Round(thisYear.Sum(t => t.TotalCost), 2),
            Math.Round(receipts.Where(t => t.TransactionDate < yearStart).Sum(t => t.TotalCost), 2),
            thisYear.Select(t => t.ReferenceNumber ?? t.TransactionNumber).Distinct().Count(), prs.Count, prs.Count(r => PurchaseRequestStatuses.IsOpen(r.RequestStatus)),
            delivered.Count, onTime, delivered.Count == 0 ? null : Math.Round(100.0 * onTime / delivered.Count, 1), receipts.MaxBy(t => t.TransactionDate)?.TransactionDate,
            monthly);

        var activity = receipts.Select(t => new SupplierActivity(t.TransactionDate, "Receipt", t.TransactionNumber, t.ItemCode, t.Quantity, t.TotalCost, t.Status))
            .Concat(prs.Select(r => new SupplierActivity(r.CreatedAt ?? now, "Purchase Request", r.RequestNumber, null,
                r.Lines.Where(l => Is(supplier, l.Supplier)).Sum(l => l.Quantity),
                Math.Round(r.Lines.Where(l => Is(supplier, l.Supplier)).Sum(l => l.Quantity * l.UnitCost), 2), r.RequestStatus)))
            .OrderByDescending(a => a.At).ToList();
        return (spend, activity);
    }
}
