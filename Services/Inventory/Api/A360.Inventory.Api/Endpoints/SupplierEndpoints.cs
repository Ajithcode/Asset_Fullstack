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
    private const string DefaultTerms = "30 Days";
    private const string DefaultCurrency = "INR";

    public static IEndpointRouteBuilder MapSupplierEndpoints(this IEndpointRouteBuilder routes)
    {
        var root = routes.MapGroup(Root).WithTags("Inventory · Supplier");
        root.MapGet("/", ListAsync).WithName("ListInventorySuppliers");
        root.MapGet("/summary", SummaryAsync).WithName("InventorySupplierSummary");
        root.MapGet("/form-options", FormOptionsAsync).WithName("InventorySupplierFormOptions");
        root.MapGet("/{id}", GetAsync).WithName("GetInventorySupplier");
        root.MapGet("/{id}/items", ItemsAsync).WithName("InventorySupplierItems");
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
        ISupplierRecordRepository suppliers, IInventoryItemRepository items, InventoryActor actor, CancellationToken ct)
    {
        var pattern = Text.Search(search);
        var rows = (await suppliers.FindAsync(Visible(actor), Builders<SupplierRecord>.Sort.Ascending(x => x.Code), cancellationToken: ct))
            .Where(s => Text.Matches(pattern, s.SupplierName, s.Code, s.PrimaryContact, s.Email, s.Phone))
            .Where(s => Text.Clean(category) is not { } c || Text.Is(c, "All") || Text.Is(s.Category, c))
            .Where(s => Text.Clean(status) is not { } st || Text.Is(st, "All") || Text.Is(StatusOf(s), st))
            .Where(s => Text.Clean(contractState) is not { } cs || Text.Is(cs, "All") || Text.Is(SupplierLists.ContractState(s, DateTime.UtcNow.Date), cs))
            .ToList();
        var counts = await PreferredCountsAsync(items, actor, ct);
        return Results.Ok(Paging.Slice(rows.Select(s => View(s, counts)).ToList(), page, pageSize));
    }

    public static async Task<IResult> SummaryAsync(ISupplierRecordRepository suppliers, InventoryActor actor, CancellationToken ct)
    {
        var rows = await suppliers.FindAsync(Visible(actor), cancellationToken: ct);
        var today = DateTime.UtcNow.Date;
        var states = rows.Select(s => SupplierLists.ContractState(s, today)).ToList();
        return Results.Ok(new SupplierSummary(rows.Count, rows.Count(s => StatusOf(s) == SupplierStatuses.Active), states.Count(s => s is "Active" or "Expiring Soon"),
            states.Count(s => s == "Expiring Soon"), states.Count(s => s == "Expired"), rows.Count(s => StatusOf(s) == SupplierStatuses.OnHold),
            rows.Count(s => StatusOf(s) == SupplierStatuses.Inactive), rows.Count(s => StatusOf(s) == SupplierStatuses.Blacklisted)));
    }

    public static async Task<IResult> FormOptionsAsync(ISupplierRecordRepository suppliers, InventoryActor actor, CancellationToken ct)
    {
        var rows = await suppliers.FindAsync(Visible(actor), cancellationToken: ct);
        return Results.Ok(new SupplierFormOptions(NextCode(rows), NextContractNo(rows),
            SupplierLists.Categories.Concat(rows.Select(r => r.Category).OfType<string>()).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            SupplierStatuses.All, SupplierLists.PaymentTerms, SupplierLists.Currencies, ["No Contract", "Not Started", "Active", "Expiring Soon", "Expired"],
            DefaultTerms, DefaultCurrency));
    }

    /// <summary>The detail panel: Overview, Spend Summary (Spend YTD, Total Orders, On-time Delivery) and recent activity.</summary>
    public static async Task<IResult> GetAsync(string id, ISupplierRecordRepository suppliers, IInventoryItemRepository items,
        IStockTransactionRepository transactions, IPurchaseRequestRepository requests, InventoryActor actor, CancellationToken ct)
    {
        var supplier = await FindAsync(id, suppliers, actor, ct);
        if (supplier is null) return NotFound("Supplier");
        var (spend, activity) = await SpendAsync(supplier, transactions, requests, actor, ct);
        return Results.Ok(new SupplierDetail(View(supplier, await PreferredCountsAsync(items, actor, ct)), spend, activity.Take(10).ToList()));
    }

    public static async Task<IResult> PerformanceAsync(string id, ISupplierRecordRepository suppliers, IStockTransactionRepository transactions,
        IPurchaseRequestRepository requests, InventoryActor actor, CancellationToken ct)
    {
        var supplier = await FindAsync(id, suppliers, actor, ct);
        if (supplier is null) return NotFound("Supplier");
        var (spend, activity) = await SpendAsync(supplier, transactions, requests, actor, ct);
        return Results.Ok(new { spend, activity });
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
                mine.FirstOrDefault()?.UnitCost ?? item.UnitCost, mine.Sum(t => t.Quantity), mine.FirstOrDefault()?.TransactionDate, stock.GetValueOrDefault(itemId));
        }).OrderBy(r => r.ItemCode).ToList();
        return Results.Ok(rows);
    }

    // ================================================================ writes

    public static async Task<IResult> CreateAsync(SaveSupplierRequest request, ISupplierRecordRepository suppliers, IInventoryItemRepository items,
        InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);

        var all = await suppliers.FindAsync(Builders<SupplierRecord>.Filter.Eq(x => x.ClientId, actor.ClientId), cancellationToken: ct);
        var supplier = new SupplierRecord { ClientId = actor.ClientId, TenantId = actor.TenantId, CreatedBy = actor.UserName, CreatedAt = DateTime.UtcNow };
        Apply(supplier, request, all);
        supplier.Code = Text.Clean(request.Code)?.ToUpperInvariant() ?? NextCode(all);
        if (Clash(supplier, all) is { } clash) return clash;

        await suppliers.CreateAsync(supplier, ct);
        await log.LogAsync("Supplier", supplier.Id, supplier.SupplierName, EventAction.Created, ct);
        return Results.Created($"{Root}/{supplier.Id}", View(supplier, await PreferredCountsAsync(items, actor, ct)));
    }

    /// <summary>Edits a supplier; a new name is carried to the items that have it as preferred supplier.</summary>
    public static async Task<IResult> UpdateAsync(string id, SaveSupplierRequest request, ISupplierRecordRepository suppliers, IInventoryItemRepository items,
        InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);
        var supplier = await FindAsync(id, suppliers, actor, ct);
        if (supplier is null) return NotFound("Supplier");

        var all = await suppliers.FindAsync(Builders<SupplierRecord>.Filter.Eq(x => x.ClientId, supplier.ClientId), cancellationToken: ct);
        var (oldName, oldCode) = (supplier.SupplierName, supplier.Code);
        Apply(supplier, request, all);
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
        return Results.Ok(View(supplier, await PreferredCountsAsync(items, actor, ct)));
    }

    /// <summary>Active, On Hold, Inactive or Blacklisted; anything but Active needs a reason.</summary>
    public static async Task<IResult> SetStatusAsync(string id, SupplierStatusRequest request, ISupplierRecordRepository suppliers, IInventoryItemRepository items,
        InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var supplier = await FindAsync(id, suppliers, actor, ct);
        if (supplier is null) return NotFound("Supplier");
        var status = SupplierStatuses.All.FirstOrDefault(s => Text.Is(s, request.Status));
        if (status is null) return Invalid(new() { ["Status"] = [$"Status must be one of: {string.Join(", ", SupplierStatuses.All)}."] });
        var reason = Text.Clean(request.Reason);
        if (status != SupplierStatuses.Active && reason is null) return Invalid(new() { ["Reason"] = [$"Give the reason for setting {supplier.SupplierName} {status}."] });

        supplier.Status = status;
        supplier.UpdatedBy = actor.UserName;
        supplier.UpdatedAt = DateTime.UtcNow;
        await suppliers.UpdateAsync(supplier.Id, supplier, ct);
        await log.LogDetailedAsync("Supplier", supplier.Id, supplier.SupplierName, EventAction.Updated, reason is null ? status : $"{status}: {reason}", ct);
        return Results.Ok(View(supplier, await PreferredCountsAsync(items, actor, ct)));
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
            [PurchaseRequestStatuses.Requested, PurchaseRequestStatuses.Ordered]), cancellationToken: ct)).Where(r => r.Lines.Any(l => Is(supplier, l.Supplier))).ToList();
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

    private static void Apply(SupplierRecord s, SaveSupplierRequest r, IReadOnlyList<SupplierRecord> all)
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
        s.PaymentTerms = SupplierLists.PaymentTerms.FirstOrDefault(p => Text.Is(p, r.PaymentTerms)) ?? Text.Clean(r.PaymentTerms) ?? s.PaymentTerms ?? DefaultTerms;
        s.Currency = Text.Clean(r.Currency)?.ToUpperInvariant() ?? s.Currency ?? DefaultCurrency;
        s.ContractStart = Day(r.ContractStart);
        s.ContractEnd = Day(r.ContractEnd);
        s.ContractNo = Text.Clean(r.ContractNo)?.ToUpperInvariant() ?? (s.ContractStart is not null || s.ContractEnd is not null ? s.ContractNo ?? NextContractNo(all) : null);
        s.Notes = Text.Clean(r.Notes) ?? s.Notes;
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

    private static SupplierResponse View(SupplierRecord s, IReadOnlyList<string> preferredSuppliers)
    {
        var today = DateTime.UtcNow.Date;
        var (name, code) = (s.SupplierName.Trim().ToLowerInvariant(), (s.Code ?? "").Trim().ToLowerInvariant());
        return new SupplierResponse(s.Id, s.Code ?? "", s.SupplierName, s.Category, StatusOf(s), s.PrimaryContact, s.Phone, s.Email, s.Address, s.Website, s.Country,
            s.SupplierLogo, s.ContractNo, s.PaymentTerms, s.ContractStart, s.ContractEnd, s.Currency, SupplierLists.ContractState(s, today),
            s.ContractEnd is { } end ? (int)(end.Date - today).TotalDays : null, s.Contacts, s.Notes, preferredSuppliers.Count(p => p == name || p == code),
            s.CreatedBy, s.CreatedAt, s.UpdatedBy, s.UpdatedAt);
    }

    private static async Task<(SupplierSpend, List<SupplierActivity>)> SpendAsync(SupplierRecord supplier, IStockTransactionRepository transactions,
        IPurchaseRequestRepository requests, InventoryActor actor, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var yearStart = new DateTime(now.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var receipts = (await transactions.FindAsync(actor.Filter<StockTransaction>() & Builders<StockTransaction>.Filter.Eq(x => x.TransactionType, StockTransactionTypes.Receipt)
                & Builders<StockTransaction>.Filter.Ne(x => x.Status, StockTransactionStatuses.Reversed) & Builders<StockTransaction>.Filter.Ne(x => x.Supplier, null)
                & Builders<StockTransaction>.Filter.Gte(x => x.TransactionDate, yearStart.AddYears(-1)), cancellationToken: ct))
            .Where(t => Is(supplier, t.Supplier)).ToList();
        var thisYear = receipts.Where(t => t.TransactionDate >= yearStart).ToList();

        var prs = (await requests.FindAsync(actor.Filter<InventoryPurchaseRequest>() & Builders<InventoryPurchaseRequest>.Filter.Gte(x => x.CreatedAt, yearStart),
                cancellationToken: ct))
            .Where(r => r.RequestStatus != PurchaseRequestStatuses.Cancelled && r.Lines.Any(l => Is(supplier, l.Supplier))).ToList();
        var delivered = prs.Where(r => r.RequestStatus == PurchaseRequestStatuses.Received).ToList();
        var onTime = delivered.Count(r => r.RequiredBy is null || (r.ReceivedAt ?? r.UpdatedAt ?? now).Date <= r.RequiredBy.Value.Date);

        var monthly = Enumerable.Range(1, now.Month).Select(m => new MonthlySpend(new DateTime(now.Year, m, 1).ToString("MMM yyyy"),
            Math.Round(thisYear.Where(t => t.TransactionDate.Month == m).Sum(t => t.TotalCost), 2))).ToList();
        var spend = new SupplierSpend(supplier.Currency ?? DefaultCurrency, Math.Round(thisYear.Sum(t => t.TotalCost), 2),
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
