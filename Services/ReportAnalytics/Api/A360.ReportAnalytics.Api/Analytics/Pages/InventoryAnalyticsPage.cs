using MongoDB.Bson;
using A360.ReportAnalytics.Repository.Repositories;
using static A360.ReportAnalytics.Api.Analytics.Pages.AnalyticsMath;

namespace A360.ReportAnalytics.Api.Analytics.Pages;

/// <summary>Percentages are null when nothing measures them (no capacity set, no stock count in the period).</summary>
public sealed record InventoryWarehouseRow(
    string Code, string Name, string? Site, double Value, double? Share, double? Utilization, double? Accuracy, double? Turnover, int BelowReorder, string? Keeper);

/// <summary>ReorderLevelId is the warehouse level the row comes from; null when it follows the item's own reorder level.</summary>
public sealed record InventoryReorderRow(
    string? ReorderLevelId, string ItemId, string Code, string Name, string Category, string? Warehouse, string? WarehouseName, string? Store, string? Site, double Available, double ReorderLevel,
    int? LeadTime, string? Supplier, double? DaysCover, string Risk, int RiskRank, bool Critical, double UnitCost);

public sealed record InventorySlowRow(
    string ItemId, string Code, string Name, string Category, string? WarehouseName, string? Store, string? Site, double Quantity, double Value, int? DaysSinceIssue);

public sealed record InventorySupplierRow(string Name, string? Category, int Items, double? OnTime, double? FillRate, int OpenPos);

public sealed record WarehouseChoice(string Code, string Name, string? Site, string? Organization);

public sealed record StoreChoice(string Code, string Name, string Warehouse);

public sealed record NamedValues(string Name, IReadOnlyList<double> Values);

/// <summary>Consumption is the units issued by the three departments that used most. Money is in AED. opening + receipts − issues = closing at every point; statusCounts are units.</summary>
public sealed record InventoryAnalyticsView(
    IReadOnlyList<string> Labels,
    bool HasScope,
    double TotalValue,
    int StockItems,
    double? Turnover,
    int? BelowReorder,
    double? Accuracy,
    IReadOnlyList<double> Opening,
    IReadOnlyList<double> Receipts,
    IReadOnlyList<double> Issues,
    IReadOnlyList<double> Closing,
    IReadOnlyList<string> Categories,
    IReadOnlyList<IReadOnlyList<double>> CategoryStacks,
    IReadOnlyList<string> Statuses,
    IReadOnlyList<double> StatusCounts,
    IReadOnlyList<NamedValues> Consumption,
    IReadOnlyList<InventoryWarehouseRow> Warehouses,
    IReadOnlyList<InventoryReorderRow> ReorderItems,
    IReadOnlyList<InventorySlowRow> SlowItems,
    double SlowValue,
    IReadOnlyList<InventoryReorderRow> CriticalAtRisk,
    IReadOnlyList<InventorySupplierRow> Suppliers);

/// <summary>
/// Inventory Analytics from the Inventory service's stock ledger. Past stock is today's stock with the later ledger entries undone,
/// so it always agrees with the balances the Inventory screens show.
/// </summary>
public sealed class InventoryAnalyticsPage : IAnalyticsPage
{
    public const int SlowDays = 180;
    private const int ConsumptionDays = 90;
    private const string Uncategorised = "Uncategorised";
    private const string NoDepartment = "Unassigned";
    private static readonly string[] Inbound = ["Receipt", "Return", "Adjustment In"];
    private static readonly string[] Usage = ["Issue", "Consumption"];
    private static readonly string[] Statuses = ["Available", "Reserved", "On Order", "Quarantined", "Obsolete"];

    public string Key => "inventory-analytics";

    public string Title => "Inventory Analytics";

    public string ViewPrefix => "IAV";

    public IReadOnlyList<string> FilterNames { get; } = ["organization", "location", "warehouse", "store", "category", "status"];

    private sealed record Item(string Id, string Code, string Name, string Category, double UnitCost, string? Currency, int? LeadTime, string? Supplier, bool Critical, bool Active, double ReorderLevel);

    private sealed record Place(string Id, string Code, string Name, string? Site, string? Keeper, double? Capacity);

    private sealed record Position(Item Item, Place Warehouse, string? Store, string? BinId, string BatchNo, double Quantity, double Reserved, double Value);

    /// <summary>One ledger entry's effect on the stock in scope at one warehouse.</summary>
    private sealed record Movement(Item Item, Place Warehouse, DateTime At, double Quantity, double Value, bool IsUsage, string Department);

    private sealed record Stock(
        IReadOnlyDictionary<string, Item> Items, IReadOnlyList<Place> Warehouses, IReadOnlyDictionary<string, string?> BinStores, IReadOnlyList<Position> Positions,
        bool Narrowed);

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> FilterOptionsAsync(AnalyticsPageContext context)
    {
        var options = await context.Data.GetFilterOptionsAsync(context.TenantId, context.ClientId, context.CancellationToken);
        var warehouses = await context.ReadAsync("inventory_warehouses");
        return new Dictionary<string, IReadOnlyList<string>>
        {
            ["organization"] = options.Organizations.Select(option => option.Label).ToList(),
            ["location"] = Names(warehouses.Select(SiteOf)),
            ["warehouse"] = Names(warehouses.Select(warehouse => warehouse.Text("name"))),
            ["store"] = Names((await context.ReadAsync("inventory_stores")).Select(store => store.Text("name"))),
            ["category"] = Names((await context.ReadAsync("inventory_items")).Select(item => item.Text("category") ?? Uncategorised)),
            ["status"] = Statuses
        };
    }

    /// <summary>The warehouse and store lists: a store is only offered for its own warehouse.</summary>
    public async Task<object?> LookupsAsync(AnalyticsPageContext context)
    {
        var sites = await context.ReadAsync("master_sites", null, "site_name", "code", "organization");
        var warehouses = await context.ReadAsync("inventory_warehouses");
        var codes = warehouses.ToDictionary(warehouse => warehouse.Key(), warehouse => warehouse.Text("code") ?? warehouse.Key());
        return new
        {
            warehouses = warehouses.Select(warehouse => new WarehouseChoice(
                    codes[warehouse.Key()], warehouse.Text("name") ?? codes[warehouse.Key()], SiteOf(warehouse),
                    sites.FirstOrDefault(site => AnalyticsPageContext.Same(site.Text("site_name"), SiteOf(warehouse)))?.Text("organization.name")))
                .OrderBy(warehouse => warehouse.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            stores = (await context.ReadAsync("inventory_stores")).Where(store => store.Text("name") is not null)
                .Select(store => new StoreChoice(store.Text("code") ?? store.Key(), store.Text("name")!,
                    codes.GetValueOrDefault(store.Text("warehouse_id") ?? string.Empty) ?? store.Text("warehouse_code") ?? string.Empty))
                .OrderBy(store => store.Name, StringComparer.OrdinalIgnoreCase).ToList()
        };
    }

    public async Task<AnalyticsPageResult> BuildAsync(AnalyticsPageContext context)
    {
        var stock = await context.SharedAsync("inventory.stock", () => LoadStockAsync(context));
        var oldest = new[] { context.Period.PreviousFromUtc, context.UtcNow.AddDays(-ConsumptionDays) }.Min();
        var movements = await context.SharedAsync($"inventory.movements.{oldest:yyyyMMdd}", () => LoadMovementsAsync(context, stock, oldest));
        var end = context.EndUtc;

        double ValueNow() => stock.Positions.Sum(position => position.Value);
        double ValueAt(DateTime at) => Round(ValueNow() - movements.Where(move => move.At >= at).Sum(move => move.Value));

        var quantities = stock.Positions.GroupBy(position => position.Item.Id).ToDictionary(group => group.Key, group => group.Sum(position => position.Quantity));
        double QuantityAt(string itemId, DateTime at) =>
            quantities.GetValueOrDefault(itemId) - movements.Where(move => move.Item.Id == itemId && move.At >= at).Sum(move => move.Quantity);

        var buckets = context.Buckets;
        var opening = buckets.Select(bucket => ValueAt(bucket.FromUtc)).ToList();
        var closing = buckets.Select(bucket => ValueAt(bucket.ToUtc)).ToList();
        var receipts = buckets.Select(bucket => Round(movements.Where(move => bucket.Contains(move.At) && move.Value > 0).Sum(move => move.Value))).ToList();
        var issues = buckets.Select(bucket => Round(-movements.Where(move => bucket.Contains(move.At) && move.Value < 0).Sum(move => move.Value))).ToList();

        var inPeriod = movements.Where(move => move.At >= context.Period.FromUtc && move.At < end).ToList();
        var days = Math.Max(1, (end - context.Period.FromUtc).TotalDays);
        double? Turnover(IEnumerable<Movement> used, double averageValue) =>
            averageValue <= 0 ? null : Round(-used.Where(move => move.IsUsage).Sum(move => move.Value) / averageValue * 365 / days, 1);

        var categories = Names(stock.Positions.Select(position => position.Item.Category).Concat(movements.Select(move => move.Item.Category)));
        double CategoryAt(string category, DateTime at) =>
            stock.Positions.Where(position => position.Item.Category == category).Sum(position => position.Quantity)
            - movements.Where(move => move.Item.Category == category && move.At >= at).Sum(move => move.Quantity);

        var consumption = Names(movements.Where(move => move.IsUsage).Select(move => move.Department))
            .Select(department => new NamedValues(department, buckets
                .Select(bucket => Round(-movements.Where(move => move.IsUsage && AnalyticsPageContext.Same(move.Department, department) && bucket.Contains(move.At)).Sum(move => move.Quantity)))
                .ToList()))
            .Where(series => series.Values.Any(value => value != 0))
            .OrderByDescending(series => series.Values.Sum())
            .Take(3)
            .ToList();

        var reorder = await ReorderAsync(context, stock, movements);
        var counts = await CountsAsync(context, stock);
        var requests = await context.ReadAsync("inventory_purchase_requests");
        var slow = await SlowAsync(context, stock);
        var total = ValueNow();

        var warehouses = stock.Warehouses.Select(place =>
        {
            var held = stock.Positions.Where(position => position.Warehouse.Id == place.Id).ToList();
            var moved = movements.Where(move => move.Warehouse.Id == place.Id).ToList();
            var value = held.Sum(position => position.Value);
            double At(DateTime at) => value - moved.Where(move => move.At >= at).Sum(move => move.Value);
            return new InventoryWarehouseRow(
                place.Code, place.Name, place.Site, Round(value), Percent(value, total),
                place.Capacity is > 0 ? Percent(held.Sum(position => position.Quantity), place.Capacity.Value) : null,
                counts.TryGetValue(place.Id, out var count) ? Percent(count.Matched, count.Lines) : null,
                Turnover(moved.Where(move => move.At >= context.Period.FromUtc && move.At < end), (At(context.Period.FromUtc) + At(end)) / 2),
                reorder.Count(row => row.Warehouse == place.Code), place.Keeper);
        }).OrderByDescending(row => row.Value).ToList();

        var statusUnits = await StatusUnitsAsync(context, stock, requests);
        var statuses = Statuses.Where(status => context.Filter("status") is not { } wanted || AnalyticsPageContext.Same(status, wanted)).ToList();
        var stockItems = quantities.Keys.Concat(movements.Select(move => move.Item.Id)).Distinct().Count(id => QuantityAt(id, end) > 0.0001);
        var average = buckets.Count == 0 ? 0 : opening.Take(1).Concat(closing).Average();
        var turnover = Turnover(inPeriod, average);
        var accuracy = Percent(counts.Values.Sum(count => count.Matched), counts.Values.Sum(count => count.Lines));
        var valueAtEnd = ValueAt(end);

        // The list is today's; a past period has no reservation or level history, so its count is left out instead of guessed.
        int? belowReorder = end >= context.UtcNow ? reorder.Count : null;
        var critical = reorder.Where(row => row.Critical && row.DaysCover < 7).ToList();
        var suppliers = await SuppliersAsync(stock, requests, context);

        var view = new InventoryAnalyticsView(
            context.Labels, stock.Warehouses.Count > 0, valueAtEnd, stockItems, turnover, belowReorder, accuracy, opening, receipts, issues, closing,
            categories, categories.Select(category => (IReadOnlyList<double>)buckets.Select(bucket => Round(CategoryAt(category, bucket.ToUtc))).ToList()).ToList(),
            statuses, statuses.Select(status => Round(statusUnits[status])).ToList(), consumption, warehouses, reorder, slow, Round(slow.Sum(row => row.Value)), critical, suppliers);

        return new AnalyticsPageResult(
            view,
            [
                new("inventory-value", "Total Inventory Value", valueAtEnd, "currency"),
                new("stock-items", "Stock Items", stockItems, "number"),
                new("turnover", "Inventory Turnover", turnover, "number"),
                new("below-reorder", "Items Below Reorder", belowReorder, "number"),
                new("stock-accuracy", "Stock Accuracy", accuracy, "percent", false)
            ],
            [
                new("Stock Value", ["Period", "Opening", "Receipts", "Issues", "Closing"], buckets.Select((bucket, i) => (object?[])[bucket.Label, opening[i], receipts[i], issues[i], closing[i]])),
                new("Warehouses", ["Code", "Warehouse", "Site", "Value", "Share (%)", "Utilization (%)", "Accuracy (%)", "Turnover", "Below Reorder", "Manager"],
                    warehouses.Select(row => (object?[])[row.Code, row.Name, row.Site, row.Value, row.Share, row.Utilization, row.Accuracy, row.Turnover, row.BelowReorder, row.Keeper])),
                new("Below Reorder", ["Item", "Name", "Category", "Warehouse", "Available", "Reorder Level", "Lead Time (days)", "Supplier", "Days Cover", "Risk"],
                    reorder.Select(row => (object?[])[row.Code, row.Name, row.Category, row.WarehouseName, row.Available, row.ReorderLevel, row.LeadTime, row.Supplier, row.DaysCover, row.Risk])),
                new("Slow Moving", ["Item", "Name", "Category", "Warehouse", "Quantity", "Value", "Days Since Issue"],
                    slow.Select(row => (object?[])[row.Code, row.Name, row.Category, row.WarehouseName, row.Quantity, row.Value, row.DaysSinceIssue])),
                new("Suppliers", ["Supplier", "Category", "Items", "On Time (%)", "Fill Rate (%)", "Open Requests"],
                    suppliers.Select(row => (object?[])[row.Name, row.Category, row.Items, row.OnTime, row.FillRate, row.OpenPos]))
            ],
            context.Notes());
    }

    private static string? SiteOf(BsonDocument warehouse) => warehouse.Text("site") ?? warehouse.Text("location_name");

    private static async Task<Stock> LoadStockAsync(AnalyticsPageContext context)
    {
        var sites = await context.SitesAsync();
        var warehouses = (await context.ReadAsync("inventory_warehouses"))
            .Where(document => sites.Contains(SiteOf(document), document.Text("location_name"), document.Text("location_id")))
            .Where(document => context.Filter("warehouse") is not { } wanted || AnalyticsPageContext.Same(document.Text("name"), wanted) || AnalyticsPageContext.Same(document.Text("code"), wanted))
            .Select(document => new Place(
                document.Key(), document.Text("code") ?? document.Key(), document.Text("name") ?? document.Text("code") ?? "Warehouse", SiteOf(document),
                document.Text("manager_name"), document.Number("capacity_items")))
            .ToList();
        var stores = (await context.ReadAsync("inventory_stores")).ToDictionary(store => store.Key(), store => store.Text("name"));
        var bins = (await context.ReadAsync("inventory_bins"))
            .ToDictionary(bin => bin.Key(), bin => bin.Text("store_id") is { } id ? stores.GetValueOrDefault(id) : null);

        var items = (await context.ReadAsync("inventory_items"))
            .Select(document => new Item(
                document.Key(), document.Text("item_code") ?? document.Key(), document.Text("item_name") ?? document.Text("item_code") ?? "Item",
                document.Text("category") ?? Uncategorised, document.Number("unit_cost") ?? 0, document.Text("currency"), (int?)document.Number("lead_time_days"),
                document.Text("preferred_supplier"), document.Flag("is_critical"), !AnalyticsPageContext.Same(document.Text("status"), "Inactive"),
                document.Number("reorder_level") ?? 0))
            .Where(item => context.Filter("category") is not { } wanted || AnalyticsPageContext.Same(item.Category, wanted))
            .ToDictionary(item => item.Id);

        var places = warehouses.ToDictionary(place => place.Id);
        var positions = new List<Position>();
        foreach (var balance in await context.ReadAsync("inventory_stock_balances"))
        {
            if (!items.TryGetValue(balance.Text("item_id") ?? string.Empty, out var item) || !places.TryGetValue(balance.Text("warehouse_id") ?? string.Empty, out var place)
                || !InStore(context, bins, balance.Text("bin_id"), out var store))
            {
                continue;
            }

            var quantity = balance.Number("quantity_on_hand") ?? 0;
            var cost = balance.Number("average_cost") is > 0 and var average ? average : item.UnitCost;
            positions.Add(new Position(item, place, store, balance.Text("bin_id"), balance.Text("batch_no") ?? string.Empty, quantity,
                balance.Number("quantity_reserved") ?? 0, context.ToAed(quantity * cost, item.Currency) ?? 0));
        }

        var narrowed = new[] { "organization", "location", "warehouse", "store" }.Any(name => context.Filter(name) is not null);
        return new Stock(items, warehouses, bins, positions, narrowed);
    }

    private static bool InStore(AnalyticsPageContext context, IReadOnlyDictionary<string, string?> bins, string? binId, out string? store)
    {
        store = binId is null ? null : bins.GetValueOrDefault(binId);
        return context.Filter("store") is not { } wanted || AnalyticsPageContext.Same(store, wanted);
    }

    private static async Task<List<Movement>> LoadMovementsAsync(AnalyticsPageContext context, Stock stock, DateTime from)
    {
        var places = stock.Warehouses.ToDictionary(place => place.Id);
        var entries = await context.ReadAsync("inventory_transactions", new BsonDocument("transaction_date", new BsonDocument("$gte", from)));
        var types = entries.ToDictionary(entry => entry.Key(), entry => entry.Text("transaction_type"));
        var movements = new List<Movement>();

        // A posted issue form names the department; its lines keep the ledger entries they made.
        var departments = new Dictionary<string, string>();
        foreach (var document in await context.ReadAsync("inventory_stock_documents", new BsonDocument("kind", "Issue"), "department", "issue_to_type", "issue_to", "lines.postings.transaction_id"))
        {
            var name = document.Text("department") ?? (AnalyticsPageContext.Same(document.Text("issue_to_type"), "Department") ? document.Text("issue_to") : null);
            foreach (var id in document.Items("lines").SelectMany(line => line.Items("postings")).Select(posting => posting.Text("transaction_id")))
            {
                if (name is not null && id is not null)
                {
                    departments[id] = name;
                }
            }
        }

        // Material another module took for its own work (Maintenance, WIP) counts as that module's.
        string DepartmentOf(BsonDocument entry) =>
            departments.GetValueOrDefault(entry.Text("reversal_of_id") ?? entry.Key())
            ?? (entry.Text("source_module") is { } module && !Has(module, "inventory") ? module : NoDepartment);

        foreach (var entry in entries)
        {
            if (!stock.Items.TryGetValue(entry.Text("item_id") ?? string.Empty, out var item) || entry.Date("transaction_date") is not { } at)
            {
                continue;
            }

            var type = entry.Text("transaction_type") ?? string.Empty;
            var sign = 1;
            if (type == "Reversal")
            {
                // The undone entry's type; an entry older than the range is named in the remarks: "Reversal of ISS-000004 (Issue)".
                var remarks = entry.Text("remarks") ?? string.Empty;
                type = types.GetValueOrDefault(entry.Text("reversal_of_id") ?? string.Empty) ?? remarks[(remarks.LastIndexOf('(') + 1)..].TrimEnd(')');
                sign = -1;
            }

            var quantity = entry.Number("quantity") ?? 0;
            var value = context.ToAed(entry.Number("total_cost") ?? quantity * (entry.Number("unit_cost") ?? 0), item.Currency) ?? 0;

            void Add(string? warehouseId, string? binId, int direction)
            {
                if (places.TryGetValue(warehouseId ?? string.Empty, out var place) && InStore(context, stock.BinStores, binId, out _))
                {
                    movements.Add(new Movement(item, place, at, quantity * direction * sign, value * direction * sign, Usage.Contains(type), DepartmentOf(entry)));
                }
            }

            Add(entry.Text("warehouse_id"), entry.Text("bin_id"), Inbound.Contains(type) ? 1 : -1);
            if (type == "Transfer")
            {
                Add(entry.Text("to_warehouse_id"), entry.Text("to_bin_id"), 1);
            }
        }

        return movements;
    }

    private static async Task<List<InventoryReorderRow>> ReorderAsync(AnalyticsPageContext context, Stock stock, IReadOnlyList<Movement> movements)
    {
        var since = context.UtcNow.AddDays(-ConsumptionDays);
        var places = stock.Warehouses.ToDictionary(place => place.Id);
        var rows = new List<InventoryReorderRow>();
        var covered = new HashSet<string>();

        InventoryReorderRow? Row(string? levelId, Item item, Place? place, string? store, double level, int? lead, IEnumerable<Position> held)
        {
            var available = held.Sum(position => position.Quantity - position.Reserved);
            if (level <= 0 || available > level)
            {
                return null;
            }

            var daily = -movements.Where(move => move.IsUsage && move.Item.Id == item.Id && move.At >= since && (place is null || move.Warehouse.Id == place.Id))
                .Sum(move => move.Quantity) / ConsumptionDays;
            double? cover = available <= 0 ? 0 : daily > 0 ? Round(available / daily, 1) : null;
            var leadDays = lead is > 0 ? lead : item.LeadTime;
            var risk = available <= 0 || cover is not null && cover < (leadDays ?? 7) ? "High" : cover is not null && cover < (leadDays ?? 7) * 2 || available <= level / 2 ? "Medium" : "Low";
            return new InventoryReorderRow(levelId, item.Id, item.Code, item.Name, item.Category, place?.Code, place?.Name, store, place?.Site, Round(available), level, leadDays,
                item.Supplier, cover, risk, risk == "High" ? 0 : risk == "Medium" ? 1 : 2, item.Critical, Round(context.ToAed(item.UnitCost, item.Currency) ?? 0));
        }

        foreach (var level in await context.ReadAsync("inventory_reorder_levels"))
        {
            if (!stock.Items.TryGetValue(level.Text("item_id") ?? string.Empty, out var item) || !item.Active)
            {
                continue;
            }

            covered.Add(item.Id);
            var bin = level.Text("bin_id");
            if (!places.TryGetValue(level.Text("warehouse_id") ?? string.Empty, out var place) || !InStore(context, stock.BinStores, bin, out var store))
            {
                continue;
            }

            var held = stock.Positions.Where(position => position.Item.Id == item.Id && position.Warehouse.Id == place.Id && (bin is null || position.BinId == bin));
            if (Row(level.Key(), item, place, store, level.Number("reorder_level") ?? 0, (int?)level.Number("lead_time_days"), held) is { } row)
            {
                rows.Add(row);
            }
        }

        // An item without warehouse levels uses its own, against all its stock; that only makes sense for the whole company.
        if (!stock.Narrowed)
        {
            var held = stock.Positions.ToLookup(position => position.Item.Id);
            rows.AddRange(stock.Items.Values.Where(item => item.Active && !covered.Contains(item.Id))
                .Select(item => Row(null, item, null, null, item.ReorderLevel, item.LeadTime, held[item.Id])).OfType<InventoryReorderRow>());
        }

        return rows.OrderBy(row => row.RiskRank).ThenBy(row => row.DaysCover ?? double.MaxValue).ThenBy(row => row.Code).ToList();
    }

    /// <summary>Counted lines of the period's stock adjustments, by warehouse; a line matches when the count equals the system quantity.</summary>
    private static async Task<Dictionary<string, (int Matched, int Lines)>> CountsAsync(AnalyticsPageContext context, Stock stock)
    {
        var documents = await context.ReadAsync("inventory_stock_documents", new BsonDocument("kind", "Adjustment"));
        return documents
            .Where(document => document.Text("document_status") == "Posted" && document.Date("document_date") is { } date && date >= context.Period.FromUtc && date < context.EndUtc)
            .Where(document => stock.Warehouses.Any(place => place.Id == document.Text("warehouse.warehouse_id")))
            .SelectMany(document => document.Items("lines")
                .Where(line => line.Number("counted_qty") is not null && line.Number("system_qty") is not null && stock.Items.ContainsKey(line.Text("item_id") ?? string.Empty)
                               && InStore(context, stock.BinStores, line.Text("bin_id") ?? document.Text("warehouse.bin_id"), out _))
                .Select(line => (Warehouse: document.Text("warehouse.warehouse_id")!, Match: Math.Abs(line.Number("counted_qty")!.Value - line.Number("system_qty")!.Value) < 0.0001)))
            .GroupBy(line => line.Warehouse)
            .ToDictionary(group => group.Key, group => (group.Count(line => line.Match), group.Count()));
    }

    /// <summary>Stock on hand that has not been issued for <see cref="SlowDays"/> days; stock never issued counts from its last movement.</summary>
    private static async Task<List<InventorySlowRow>> SlowAsync(AnalyticsPageContext context, Stock stock)
    {
        var issued = (await context.AggregateAsync("inventory_transactions",
                new BsonDocument { { "transaction_type", new BsonDocument("$in", new BsonArray(Usage)) }, { "status", new BsonDocument("$ne", "Reversed") } },
                new BsonDocument("$group", new BsonDocument
                {
                    { "_id", new BsonDocument { { "item", "$item_id" }, { "warehouse", "$warehouse_id" } } }, { "last", new BsonDocument("$max", "$transaction_date") }
                })))
            .ToDictionary(row => (row.Text("_id.item"), row.Text("_id.warehouse")), row => row.Date("last"));
        var received = (await context.AggregateAsync("inventory_transactions", new BsonDocument("transaction_type", "Receipt"),
                new BsonDocument("$group", new BsonDocument
                {
                    { "_id", new BsonDocument { { "item", "$item_id" }, { "warehouse", "$warehouse_id" } } }, { "first", new BsonDocument("$min", "$transaction_date") }
                })))
            .ToDictionary(row => (row.Text("_id.item"), row.Text("_id.warehouse")), row => row.Date("first"));

        return stock.Positions.Where(position => position.Quantity > 0)
            .GroupBy(position => (Item: position.Item.Id, Warehouse: position.Warehouse.Id))
            .Select(group =>
            {
                (string?, string?) key = (group.Key.Item, group.Key.Warehouse);
                var since = issued.GetValueOrDefault(key) ?? received.GetValueOrDefault(key);
                var first = group.First();
                return new InventorySlowRow(first.Item.Id, first.Item.Code, first.Item.Name, first.Item.Category, first.Warehouse.Name, first.Store, first.Warehouse.Site,
                    Round(group.Sum(position => position.Quantity)), Round(group.Sum(position => position.Value)), since is null ? null : -DaysUntil(since.Value, context.UtcNow));
            })
            .Where(row => row.DaysSinceIssue >= SlowDays)
            .OrderByDescending(row => row.Value)
            .ToList();
    }

    private static async Task<Dictionary<string, double>> StatusUnitsAsync(AnalyticsPageContext context, Stock stock, IReadOnlyList<BsonDocument> requests)
    {
        var held = (await context.ReadAsync("inventory_batches"))
            .Where(batch => batch.Text("status") is "Quarantine" or "Blocked")
            .Select(batch => (batch.Text("item_id"), batch.Text("batch_no")))
            .ToHashSet();
        var units = Statuses.ToDictionary(status => status, _ => 0d);
        foreach (var position in stock.Positions)
        {
            if (!position.Item.Active)
            {
                units["Obsolete"] += position.Quantity;
            }
            else if (position.BatchNo.Length > 0 && held.Contains((position.Item.Id, position.BatchNo)))
            {
                units["Quarantined"] += position.Quantity;
            }
            else
            {
                units["Reserved"] += position.Reserved;
                units["Available"] += position.Quantity - position.Reserved;
            }
        }

        units["On Order"] = OpenRequests(requests).SelectMany(request => request.Items("lines")).Where(line => LineInScope(stock, line)).Sum(line => line.Number("quantity") ?? 0);
        return units;
    }

    private static IEnumerable<BsonDocument> OpenRequests(IEnumerable<BsonDocument> requests) =>
        requests.Where(request => request.Text("request_status") is "Requested" or "Approved" or "Ordered");

    private static bool LineInScope(Stock stock, BsonDocument line) =>
        stock.Items.ContainsKey(line.Text("item_id") ?? string.Empty)
        && (line.Text("warehouse_id") is { } warehouse ? stock.Warehouses.Any(place => place.Id == warehouse) : !stock.Narrowed);

    /// <summary>On time: purchase requests received by their required date. Fill rate: received against ordered quantity on stock receipts.</summary>
    private static async Task<List<InventorySupplierRow>> SuppliersAsync(Stock stock, IReadOnlyList<BsonDocument> requests, AnalyticsPageContext context)
    {
        var lines = requests.SelectMany(request => request.Items("lines")
            .Where(line => line.Text("supplier") is not null && LineInScope(stock, line))
            .Select(line => (Supplier: line.Text("supplier")!, Request: request))).ToList();
        var receipts = (await context.ReadAsync("inventory_stock_documents", new BsonDocument("kind", "Receipt")))
            .Where(document => document.Text("document_status") == "Posted" && document.Text("supplier") is not null)
            .SelectMany(document => document.Items("lines").Where(line => line.Number("ordered_qty") is > 0)
                .Select(line => (Supplier: document.Text("supplier")!, Ordered: line.Number("ordered_qty")!.Value, Received: line.Number("quantity") ?? 0)))
            .ToList();
        var items = stock.Items.Values.Where(item => item.Supplier is not null).ToList();

        return Names(items.Select(item => item.Supplier).Concat(lines.Select(line => (string?)line.Supplier)))
            .Select(name =>
            {
                var own = items.Where(item => AnalyticsPageContext.Same(item.Supplier, name)).ToList();
                var asked = lines.Where(line => AnalyticsPageContext.Same(line.Supplier, name)).Select(line => line.Request).DistinctBy(request => request.Key()).ToList();
                var dated = asked.Where(request => request.Date("received_at") is not null && request.Date("required_by") is not null).ToList();
                var filled = receipts.Where(line => AnalyticsPageContext.Same(line.Supplier, name)).ToList();
                return new InventorySupplierRow(
                    name, own.GroupBy(item => item.Category).OrderByDescending(group => group.Count()).FirstOrDefault()?.Key, own.Count,
                    Percent(dated.Count(request => request.Date("received_at")!.Value.Date <= request.Date("required_by")!.Value.Date), dated.Count),
                    Percent(filled.Sum(line => Math.Min(line.Received, line.Ordered)), filled.Sum(line => line.Ordered)), OpenRequests(asked).Count());
            })
            .OrderByDescending(row => row.Items)
            .ToList();
    }

    private static List<string> Names(IEnumerable<string?> values) =>
        values.Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
}
