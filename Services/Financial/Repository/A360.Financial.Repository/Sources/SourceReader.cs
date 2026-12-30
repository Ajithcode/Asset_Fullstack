using System.Globalization;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Financial.Repository.Sources;

public interface ISourceReader
{
    Task<SourceData> ReadAsync(string? clientId, SourceNeeds needs, CancellationToken cancellationToken = default);
}

/// <summary>Read-only access to the records other services own in the shared database. Tolerant of missing and older fields.</summary>
public sealed class SourceReader(IMongoDatabase database) : ISourceReader
{
    private static readonly FilterDefinitionBuilder<BsonDocument> F = Builders<BsonDocument>.Filter;
    private static readonly Collation IgnoreCase = new("en", strength: CollationStrength.Secondary);
    private static readonly string[] Cancelled = ["Cancelled", "Canceled", "Rejected"];

    public async Task<SourceData> ReadAsync(string? clientId, SourceNeeds needs, CancellationToken cancellationToken = default)
    {
        Task<IReadOnlyList<T>> When<T>(SourceNeeds need, Func<Task<IReadOnlyList<T>>> read) =>
            needs.HasFlag(need) ? read() : Task.FromResult<IReadOnlyList<T>>([]);

        var assets = AssetsAsync(clientId, cancellationToken);
        var orders = When(SourceNeeds.WorkOrders, () => WorkOrdersAsync(clientId, cancellationToken));
        var uses = When(SourceNeeds.Stock, () => StockUsesAsync(clientId, cancellationToken));
        var items = When(SourceNeeds.Stock, () => StockItemsAsync(clientId, cancellationToken));
        var downtime = When(SourceNeeds.Downtime, () => DowntimeAsync(clientId, cancellationToken));
        var meters = When(SourceNeeds.Meters, () => MetersAsync(clientId, cancellationToken));
        var disposals = When(SourceNeeds.Disposals, () => DisposalsAsync(clientId, cancellationToken));
        var budgets = When(SourceNeeds.Budgets, () => BudgetsAsync(clientId, cancellationToken));
        await Task.WhenAll(assets, orders, uses, items, downtime, meters, disposals, budgets);
        return new SourceData(assets.Result, orders.Result, uses.Result, items.Result, downtime.Result, meters.Result, disposals.Result, budgets.Result);
    }

    private async Task<IReadOnlyList<SourceAsset>> AssetsAsync(string? clientId, CancellationToken ct)
    {
        const string purchase = "purchase_warranty.purchase.", technical = "additional_information.technical.", location = "location_assignment.location.";
        var typesTask = FindAsync("master_asset_types", Visible(clientId), ["asset_type_name", "asset_class", "depreciation_method", "default_lifetime", "financial"], ct);
        var assetsTask = FindAsync("AssetRegistration", Visible(clientId),
            ["asset_registration_id", "status", "basic_information", "classification", "location_assignment", "purchase_warranty.purchase", "purchase_warranty.documents",
             technical + "expected_lifespan", technical + "expected_lifespan_unit"], ct);
        await Task.WhenAll(typesTask, assetsTask);

        var types = typesTask.Result.Where(t => Text(t, "asset_type_name") is not null)
            .GroupBy(t => Text(t, "asset_type_name")!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        return assetsTask.Result.Select(d =>
        {
            var type = (Text(d, "classification.asset_type") is { } name ? types.GetValueOrDefault(name) : null) ?? [];
            return new SourceAsset(
                IdOf(d), Text(d, "asset_registration_id") ?? IdOf(d), Text(d, "basic_information.asset_tag"), Text(d, "basic_information.asset_name"),
                Text(d, "classification.category"), Text(d, "classification.asset_class") ?? Text(type, "asset_class"),
                Text(d, "basic_information.status") ?? Text(d, "status"), Text(d, "basic_information.condition"),
                Text(d, "classification.criticality") ?? Text(d, "basic_information.criticality"),
                Text(d, "classification.department") ?? Text(d, "location_assignment.assignment.custodian_department"),
                Text(d, location + "site_id"), Text(d, location + "site_name"), Text(d, location + "zone_name") ?? Text(d, location + "room_name"),
                Text(d, purchase + "purchase_order_number"), Text(d, purchase + "invoice_number"), Text(d, purchase + "supplier_vendor"),
                Date(d, purchase + "purchase_date"), Date(d, purchase + "installation_date"),
                Number(d, purchase + "total_cost") ?? Number(d, purchase + "purchase_cost"), Text(d, purchase + "currency"), Text(d, purchase + "project_reference"),
                // Same order as the Dashboard's Financial Overview; the classification's life only fills a gap.
                Years(Number(d, technical + "expected_lifespan"), Text(d, technical + "expected_lifespan_unit"))
                    ?? (double?)Number(type, "default_lifetime") ?? (double?)Number(d, "classification.useful_life_years"),
                (double?)Number(type, "financial.salvage_value_percent"), (double?)Number(type, "financial.depreciation_rate_percent"), Text(type, "depreciation_method"),
                Value(type, "financial.capitalize") is { IsBoolean: true } capitalize && capitalize.AsBoolean, Number(type, "financial.capitalization_threshold"),
                Text(type, "financial.asset_gl_account"), Text(type, "financial.depreciation_gl_account"), Text(type, "financial.accumulated_depreciation_gl_account"),
                Items(d, "purchase_warranty.documents").Where(f => Text(f, "file_name") is not null && Text(f, "url") is not null)
                    .Select(f => new SourceDocument(Text(f, "file_name")!, Text(f, "url")!)).ToList());
        }).ToList();
    }

    private async Task<IReadOnlyList<SourceWorkOrder>> WorkOrdersAsync(string? clientId, CancellationToken ct)
    {
        var rows = await FindAsync("work_orders", Visible(clientId) & F.Nin("status", Cancelled),
            ["work_order_id", "asset_id", "asset_name", "work_type", "status", "site", "vendor", "assigned_technician", "team", "actual_end_date", "scheduled_date",
             "due_date", "created_at", "parts", "labour", "additional_cost"], ct);
        return rows.Select(d => (Row: d, At: Date(d, "actual_end_date") ?? Date(d, "scheduled_date") ?? Date(d, "due_date") ?? Date(d, "created_at")))
            .Where(x => x.At is not null)
            .Select(x => new SourceWorkOrder(
                IdOf(x.Row), Text(x.Row, "work_order_id") ?? IdOf(x.Row), Text(x.Row, "asset_id"), Text(x.Row, "asset_name"), Text(x.Row, "work_type"),
                Text(x.Row, "status"), Text(x.Row, "site"), Text(x.Row, "vendor"), Text(x.Row, "assigned_technician"), Text(x.Row, "team"), x.At!.Value,
                Items(x.Row, "parts").Select(p => new SourcePart(Text(p, "part_number"), Text(p, "part_name") ?? Text(p, "part_number") ?? "-", Number(p, "quantity") ?? 0, Number(p, "unit_cost") ?? 0)).ToList(),
                Items(x.Row, "labour").Select(l => new SourceLabour(Text(l, "technician") ?? "-", Text(l, "role"), Number(l, "hours") ?? 0, Number(l, "hourly_rate") ?? 0)).ToList(),
                Number(x.Row, "additional_cost") ?? 0))
            .ToList();
    }

    private async Task<IReadOnlyList<SourceStockUse>> StockUsesAsync(string? clientId, CancellationToken ct)
    {
        var rows = await FindAsync("inventory_transactions",
            Visible(clientId) & F.In("transaction_type", new[] { "Issue", "Consumption", "Return" }) & F.Eq("reference_type", "Asset")
                & F.Eq("reversed_at", BsonNull.Value) & F.Eq("reversed_by_id", BsonNull.Value) & F.Eq("reversal_of_id", BsonNull.Value),
            ["transaction_number", "transaction_type", "transaction_date", "item_code", "item_name", "quantity", "unit_cost", "total_cost", "reference_id", "source_module"], ct);
        return rows.Where(d => Date(d, "transaction_date") is not null && !CostedElsewhere(Text(d, "source_module"))).Select(d =>
        {
            var sign = "Return".Equals(Text(d, "transaction_type"), StringComparison.OrdinalIgnoreCase) ? -1 : 1;
            var quantity = Math.Abs(Number(d, "quantity") ?? 0);
            return new SourceStockUse(IdOf(d), Text(d, "transaction_number") ?? IdOf(d), Text(d, "reference_id"), Text(d, "item_code"),
                Text(d, "item_name") ?? Text(d, "item_code") ?? "-", sign * quantity,
                sign * Math.Abs(Number(d, "total_cost") ?? quantity * (Number(d, "unit_cost") ?? 0)), Date(d, "transaction_date")!.Value);
        }).ToList();

        static bool CostedElsewhere(string? source) =>
            source is not null && (source.StartsWith("Maintenance", StringComparison.OrdinalIgnoreCase) || source.StartsWith("WIP", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Spare parts of Inventory with their stock; parts only Maintenance keeps are added.</summary>
    private async Task<IReadOnlyList<SourceStockItem>> StockItemsAsync(string? clientId, CancellationToken ct)
    {
        var itemsTask = FindAsync("inventory_items", Visible(clientId) & F.Eq("item_type", "Spare Part"),
            ["item_code", "item_name", "part_number", "category", "unit_cost", "currency", "reorder_level", "preferred_supplier", "lead_time_days", "compatible_asset_ids"], ct);
        var balancesTask = FindAsync("inventory_stock_balances", Visible(clientId), ["item_id", "quantity_on_hand"], ct);
        var sparesTask = FindAsync("spare_parts", Visible(clientId), ["part_id", "asset_id", "part_name", "category", "quantity_in_stock", "minimum_stock_level", "unit_cost", "supplier"], ct);
        await Task.WhenAll(itemsTask, balancesTask, sparesTask);

        var stock = balancesTask.Result.Where(b => Text(b, "item_id") is not null).GroupBy(b => Text(b, "item_id")!).ToDictionary(g => g.Key, g => g.Sum(b => Number(b, "quantity_on_hand") ?? 0));
        var items = itemsTask.Result.Select(d => new SourceStockItem(
            Text(d, "part_number") ?? Text(d, "item_code") ?? IdOf(d), Text(d, "item_code"), Text(d, "item_name") ?? "-", Text(d, "category") ?? Text(d, "category.name"),
            Number(d, "unit_cost"), Text(d, "currency"), stock.GetValueOrDefault(IdOf(d)), Number(d, "reorder_level"),
            Text(d, "preferred_supplier.name") ?? (Value(d, "preferred_supplier") is { IsString: true } ? Text(d, "preferred_supplier") : null),
            (int?)Number(d, "lead_time_days"),
            Value(d, "compatible_asset_ids") is { IsBsonArray: true } ids ? ids.AsBsonArray.Where(v => v.IsString).Select(v => v.AsString).ToList() : [])).ToList();

        var known = items.SelectMany(i => new[] { i.PartNumber, i.ItemCode }).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        items.AddRange(sparesTask.Result.Where(d => Text(d, "part_id") is { } id && !known.Contains(id)).Select(d => new SourceStockItem(
            Text(d, "part_id")!, null, Text(d, "part_name") ?? "-", Text(d, "category"), Number(d, "unit_cost"), null, Number(d, "quantity_in_stock") ?? 0,
            Number(d, "minimum_stock_level"), Text(d, "supplier"), null, Text(d, "asset_id") is { } asset ? [asset] : [])));
        return items;
    }

    private async Task<IReadOnlyList<SourceDowntime>> DowntimeAsync(string? clientId, CancellationToken ct)
    {
        var rows = await FindAsync("downtime_records", Visible(clientId), ["asset_id", "asset_name", "downtime_start", "downtime_end", "reason_for_downtime"], ct);
        return rows.Where(d => Date(d, "downtime_start") is not null)
            .Select(d => new SourceDowntime(IdOf(d), Text(d, "asset_id"), Text(d, "asset_name"), Text(d, "reason_for_downtime"), Date(d, "downtime_start")!.Value, Date(d, "downtime_end")))
            .ToList();
    }

    private async Task<IReadOnlyList<SourceMeterReading>> MetersAsync(string? clientId, CancellationToken ct)
    {
        var rows = await FindAsync("meter_readings", Visible(clientId) & F.In("unit", new[] { "kWh", "MWh", "L", "Litre", "Litres", "Liter", "Liters" }),
            ["asset_id", "meter", "value", "unit", "read_at"], ct);
        return rows.Where(d => Text(d, "asset_id") is not null && Date(d, "read_at") is not null && Number(d, "value") is not null).Select(d =>
        {
            var unit = Text(d, "unit")!;
            var mega = unit.Equals("MWh", StringComparison.OrdinalIgnoreCase);
            return new SourceMeterReading(IdOf(d), Text(d, "asset_id")!, Text(d, "meter") ?? "-",
                unit.EndsWith("Wh", StringComparison.OrdinalIgnoreCase) ? "kWh" : "L", Number(d, "value")!.Value * (mega ? 1000 : 1), Date(d, "read_at")!.Value);
        }).ToList();
    }

    private async Task<IReadOnlyList<SourceDisposal>> DisposalsAsync(string? clientId, CancellationToken ct)
    {
        var rows = await FindAsync("AssetDisposalRequest", Visible(clientId) & F.In("status", new[] { "Approved", "Completed" }),
            ["request_number", "status", "method.method", "method.expected_disposal_date", "completion.actual_disposal_date", "completion.completed_at",
             "completion.recovered_value", "updated_at", "currency", "book_value", "disposal_cost", "assets"], ct);
        return rows.Select(d =>
        {
            var completed = "Completed".Equals(Text(d, "status"), StringComparison.OrdinalIgnoreCase);
            return new SourceDisposal(IdOf(d), Text(d, "request_number") ?? IdOf(d), completed, Text(d, "method.method"),
                completed ? Date(d, "completion.actual_disposal_date") ?? Date(d, "completion.completed_at") ?? Date(d, "updated_at") : Date(d, "method.expected_disposal_date"),
                Text(d, "currency"), Number(d, "completion.recovered_value"), Number(d, "book_value"), Number(d, "disposal_cost"),
                Items(d, "assets").Where(a => Text(a, "asset_registration_id") is not null)
                    .Select(a => new SourceDisposalAsset(Text(a, "asset_registration_id")!, Text(a, "asset_name"), Number(a, "estimated_value") ?? 0)).ToList());
        }).ToList();
    }

    private async Task<IReadOnlyList<SourceBudget>> BudgetsAsync(string? clientId, CancellationToken ct)
    {
        var rows = await FindAsync("cost_tracking_records", Visible(clientId) & F.Gt("budget_allocation", 0), ["asset_id", "created_at", "budget_allocation"], ct);
        return rows.Where(d => Date(d, "created_at") is not null)
            .Select(d => new SourceBudget(Text(d, "asset_id"), Date(d, "created_at")!.Value, Number(d, "budget_allocation") ?? 0)).ToList();
    }

    private Task<List<BsonDocument>> FindAsync(string collection, FilterDefinition<BsonDocument> match, string[] fields, CancellationToken ct) =>
        database.GetCollection<BsonDocument>(collection).Find(match, new FindOptions { Collation = IgnoreCase })
            .Project(new BsonDocument(fields.Select(field => new BsonElement(field, 1)))).ToListAsync(ct);

    private static FilterDefinition<BsonDocument> Visible(string? clientId)
    {
        var visible = F.Ne("is_deleted", true);
        return string.IsNullOrWhiteSpace(clientId) ? visible : visible & F.In("client_id", new BsonValue[] { clientId.Trim(), BsonNull.Value });
    }

    private static string IdOf(BsonDocument document) => document["_id"].ToString()!;

    private static BsonValue? Value(BsonDocument document, string path)
    {
        BsonValue current = document;
        foreach (var part in path.Split('.'))
        {
            if (!current.IsBsonDocument || !current.AsBsonDocument.TryGetValue(part, out current!)) return null;
        }

        return current.IsBsonNull ? null : current;
    }

    private static string? Text(BsonDocument document, string path) =>
        Value(document, path) is { IsBsonDocument: false, IsBsonArray: false } value && value.ToString()?.Trim() is { Length: > 0 } text ? text : null;

    private static DateTime? Date(BsonDocument document, string path) => Value(document, path) switch
    {
        { IsValidDateTime: true } value => value.ToUniversalTime(),
        { IsString: true } value when DateTime.TryParse(value.AsString, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed) => parsed,
        _ => null
    };

    private static decimal? Number(BsonDocument document, string path) => Value(document, path) switch
    {
        { IsDouble: true } value => double.IsFinite(value.AsDouble) && Math.Abs(value.AsDouble) < 1e20 ? (decimal)value.AsDouble : null,
        { IsNumeric: true } value => value.ToDecimal(),
        { IsString: true } value when decimal.TryParse(value.AsString, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null
    };

    private static IEnumerable<BsonDocument> Items(BsonDocument document, string path) =>
        Value(document, path) is { IsBsonArray: true } value ? value.AsBsonArray.OfType<BsonDocument>() : [];

    private static double? Years(decimal? value, string? unit) => value is not > 0 ? null
        : unit?.StartsWith("Month", StringComparison.OrdinalIgnoreCase) == true ? (double)value / 12
        : unit?.StartsWith("Day", StringComparison.OrdinalIgnoreCase) == true ? (double)value / 365.25
        : unit is null || unit.StartsWith("Year", StringComparison.OrdinalIgnoreCase) ? (double)value
        : null; // hours or cycles say nothing about age
}
