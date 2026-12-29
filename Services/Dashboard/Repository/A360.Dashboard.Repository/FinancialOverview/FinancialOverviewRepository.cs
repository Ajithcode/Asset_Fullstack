using MongoDB.Bson;
using MongoDB.Driver;
using static A360.Dashboard.Repository.Repositories.SharedRecords;

namespace A360.Dashboard.Repository.FinancialOverview;

public sealed class FinancialOverviewRepository(IMongoDatabase database) : IFinancialOverviewRepository
{
    public const string AssetCollection = "AssetRegistration";
    public const string AssetTypeCollection = "master_asset_types";
    public const string WorkOrderCollection = "work_orders";
    public const string ConsumptionCollection = "material_consumptions";
    public const string StockCollection = "inventory_transactions";
    public const string WarehouseCollection = "inventory_warehouses";
    public const string DisposalCollection = "AssetDisposalRequest";
    public const string ContractCollection = "asset_contracts";
    public const string BudgetCollection = "cost_tracking_records";
    public const string UtilizationCollection = "AssetUtilization";

    private static readonly string[] CancelledOrders = ["Cancelled", "Canceled", "Rejected"];

    private static readonly FilterDefinitionBuilder<BsonDocument> F = Builders<BsonDocument>.Filter;

    public async Task<IReadOnlyList<FinancialAsset>> GetAssetsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        const string purchase = "purchase_warranty.purchase.", technical = "additional_information.technical.";
        var typesTask = FindAsync(database, AssetTypeCollection, Visible(clientId),
            ["asset_type_name", "depreciation_method", "default_lifetime", "financial.salvage_value_percent", "financial.depreciation_rate_percent"], cancellationToken);
        var assetsTask = FindAsync(database, AssetCollection, Visible(clientId),
            ["status", "created_at", "basic_information.status", "classification.asset_type", purchase + "total_cost", purchase + "purchase_cost", purchase + "currency",
             purchase + "purchase_date", technical + "expected_lifespan", technical + "expected_lifespan_unit"], cancellationToken);
        await Task.WhenAll(typesTask, assetsTask);

        var types = typesTask.Result.Where(t => Text(t, "asset_type_name") is not null)
            .GroupBy(t => Text(t, "asset_type_name")!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        return assetsTask.Result.Select(d =>
        {
            var type = Text(d, "classification.asset_type") is { } name ? types.GetValueOrDefault(name) : null;
            return new FinancialAsset(
                IdOf(d), Text(d, "basic_information.status") ?? Text(d, "status"),
                Number(d, purchase + "total_cost") ?? Number(d, purchase + "purchase_cost"), Currency(d, purchase + "currency"),
                Date(d, purchase + "purchase_date"), Date(d, "created_at"),
                Years(Number(d, technical + "expected_lifespan"), Text(d, technical + "expected_lifespan_unit")) ?? (type is null ? null : Number(type, "default_lifetime")),
                type is null ? null : Number(type, "financial.salvage_value_percent"),
                type is null ? null : Number(type, "financial.depreciation_rate_percent"),
                type is null ? null : Text(type, "depreciation_method"));
        }).ToList();
    }

    public async Task<IReadOnlyList<FinancialCost>> GetCostsAsync(string? clientId, DateTime sinceUtc, CancellationToken cancellationToken = default)
    {
        var sources = await Task.WhenAll(
            WorkOrdersAsync(clientId, sinceUtc, cancellationToken),
            ConsumptionAsync(clientId, sinceUtc, cancellationToken),
            StockAsync(clientId, sinceUtc, cancellationToken),
            DisposalsAsync(clientId, sinceUtc, cancellationToken));
        return sources.SelectMany(s => s).Where(c => c.Amount != 0 && c.Date >= sinceUtc).ToList();
    }

    /// <summary>Parts, labour and additional cost, dated as on Maintenance Overview.</summary>
    private async Task<IEnumerable<FinancialCost>> WorkOrdersAsync(string? clientId, DateTime sinceUtc, CancellationToken ct)
    {
        var rows = await FindAsync(database, WorkOrderCollection,
            Visible(clientId) & F.Nin("status", CancelledOrders)
                & F.Or(F.Gte("actual_end_date", sinceUtc), F.Gte("scheduled_date", sinceUtc), F.Gte("due_date", sinceUtc), F.Gte("created_at", sinceUtc)),
            ["work_order_id", "title", "work_type", "asset_id", "asset_name", "site", "actual_end_date", "scheduled_date", "due_date", "created_at",
             "parts.quantity", "parts.unit_cost", "labour.hours", "labour.hourly_rate", "additional_cost"], ct);

        return rows.Select(d => (Row: d, At: Date(d, "actual_end_date") ?? Date(d, "scheduled_date") ?? Date(d, "due_date") ?? Date(d, "created_at")))
            .Where(x => x.At is not null)
            .Select(x => new FinancialCost(
                Text(x.Row, "work_type")?.Contains("inspect", StringComparison.OrdinalIgnoreCase) == true ? CostCategories.Compliance : CostCategories.Maintenance,
                IdOf(x.Row), Text(x.Row, "work_order_id"), Text(x.Row, "title"), x.At!.Value,
                Items(x.Row, "parts").Sum(p => (Number(p, "quantity") ?? 0) * (Number(p, "unit_cost") ?? 0))
                    + Items(x.Row, "labour").Sum(l => (Number(l, "hours") ?? 0) * (Number(l, "hourly_rate") ?? 0)) + (Number(x.Row, "additional_cost") ?? 0),
                null, Text(x.Row, "asset_id"), Text(x.Row, "asset_name"), [Text(x.Row, "site")]));
    }

    /// <summary>Material posted to production jobs; reversed postings cancel out and are left out.</summary>
    private async Task<IEnumerable<FinancialCost>> ConsumptionAsync(string? clientId, DateTime sinceUtc, CancellationToken ct)
    {
        var rows = await FindAsync(database, ConsumptionCollection,
            Visible(clientId) & F.Eq("status", "Posted") & F.Gte("consumed_on", sinceUtc) & F.Eq("reversed_at", BsonNull.Value) & F.Eq("reversal_of_id", BsonNull.Value),
            ["consumption_ref", "job_order_name", "job_order_no", "consumed_on", "total_cost", "currency", "asset_id", "asset_name", "location_id", "location_name"], ct);

        return rows.Select(d => new FinancialCost(
            CostCategories.Operations, IdOf(d), Text(d, "consumption_ref"), Text(d, "job_order_name") ?? Text(d, "job_order_no"), Date(d, "consumed_on")!.Value,
            Number(d, "total_cost") ?? 0, Currency(d, "currency"), Text(d, "asset_id"), Text(d, "asset_name"), [Text(d, "location_id"), Text(d, "location_name")]));
    }

    /// <summary>
    /// Stock issued, consumed or scrapped, less returns. Stock used on work orders and production jobs is left out: those carry
    /// its cost themselves.
    /// </summary>
    private async Task<IEnumerable<FinancialCost>> StockAsync(string? clientId, DateTime sinceUtc, CancellationToken ct)
    {
        var rowsTask = FindAsync(database, StockCollection,
            Visible(clientId) & F.In("transaction_type", new[] { "Issue", "Consumption", "Scrap", "Return" }) & F.Gte("transaction_date", sinceUtc)
                & F.Eq("reversed_at", BsonNull.Value) & F.Eq("reversed_by_id", BsonNull.Value),
            ["transaction_number", "transaction_type", "transaction_date", "item_name", "item_code", "total_cost", "warehouse_id", "reference_type", "reference_id", "source_module"], ct);
        var warehousesTask = FindAsync(database, WarehouseCollection, Visible(clientId), ["site"], ct);
        await Task.WhenAll(rowsTask, warehousesTask);

        var sites = warehousesTask.Result.ToDictionary(IdOf, d => Text(d, "site") ?? Text(d, "site.name"));
        return rowsTask.Result.Where(d => !CostedElsewhere(d)).Select(d => new FinancialCost(
            CostCategories.Inventory, IdOf(d), Text(d, "transaction_number"), Text(d, "item_name") ?? Text(d, "item_code"), Date(d, "transaction_date")!.Value,
            (Number(d, "total_cost") ?? 0) * (Text(d, "transaction_type")!.Equals("Return", StringComparison.OrdinalIgnoreCase) ? -1 : 1), null,
            Text(d, "reference_type")?.Equals("Asset", StringComparison.OrdinalIgnoreCase) == true ? Text(d, "reference_id") : null, null,
            [Text(d, "warehouse_id") is { } id ? sites.GetValueOrDefault(id) : null]));

        static bool CostedElsewhere(BsonDocument d)
        {
            var reference = Text(d, "reference_type")?.Replace(" ", "").ToLowerInvariant();
            var source = Text(d, "source_module") ?? string.Empty;
            return reference is "workorder" or "joborder"
                || source.StartsWith("Maintenance", StringComparison.OrdinalIgnoreCase) || source.StartsWith("WIP", StringComparison.OrdinalIgnoreCase);
        }
    }

    private async Task<IEnumerable<FinancialCost>> DisposalsAsync(string? clientId, DateTime sinceUtc, CancellationToken ct)
    {
        var rows = await FindAsync(database, DisposalCollection, Visible(clientId) & F.Eq("status", "Completed") & F.Gt("disposal_cost", 0),
            ["request_number", "request_title", "disposal_cost", "currency", "completion.actual_disposal_date", "completion.completed_at", "updated_at",
             "assets.asset_registration_id", "assets.asset_name", "assets.location"], ct);

        return rows.Select(d => (Row: d, At: Date(d, "completion.actual_disposal_date") ?? Date(d, "completion.completed_at") ?? Date(d, "updated_at")))
            .Where(x => x.At >= sinceUtc)
            .SelectMany(x =>
            {
                var assets = Items(x.Row, "assets").ToList();
                FinancialCost Cost(BsonDocument? asset, int shares) => new(
                    CostCategories.Other, IdOf(x.Row), Text(x.Row, "request_number"), Text(x.Row, "request_title"), x.At!.Value, Number(x.Row, "disposal_cost")!.Value / shares,
                    Currency(x.Row, "currency"), asset is null ? null : Text(asset, "asset_registration_id"), asset is null ? null : Text(asset, "asset_name"),
                    [asset is null ? null : Text(asset, "location")]);

                return assets.Count == 0 ? [Cost(null, 1)] : assets.Select(a => Cost(a, assets.Count));
            });
    }

    public async Task<IReadOnlyList<FinancialContract>> GetContractsAsync(string? clientId, DateTime sinceUtc, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, ContractCollection,
            Visible(clientId) & F.Nin("status", new BsonValue[] { "Draft", BsonNull.Value }) & F.Eq("direction", "In") & F.Gt("value", 0) & (F.Eq("end_date", BsonNull.Value) | F.Gte("end_date", sinceUtc)),
            ["contract_number", "title", "asset_ids", "allowed_site_ids", "value", "currency", "billing_frequency", "start_date", "end_date", "terminated_at"], cancellationToken);

        return rows.Where(d => Date(d, "start_date") is not null).Select(d =>
        {
            var (end, terminated) = (Date(d, "end_date"), Date(d, "terminated_at"));
            return new FinancialContract(
                IdOf(d), Text(d, "contract_number"), Text(d, "title"), Strings(d, "asset_ids"), Strings(d, "allowed_site_ids"), Number(d, "value")!.Value, Currency(d, "currency"),
                Text(d, "billing_frequency"), Date(d, "start_date")!.Value, end, terminated < (end ?? DateTime.MaxValue) ? terminated : end);
        }).ToList();
    }

    public async Task<IReadOnlyList<FinancialBudget>> GetBudgetsAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, BudgetCollection, Visible(clientId) & Between("created_at", fromUtc, toUtc),
            ["asset_id", "asset_name", "created_at", "budget_allocation", "total_maintenance_cost"], cancellationToken);
        return rows.Select(d => new FinancialBudget(
            Text(d, "asset_id"), Text(d, "asset_name"), Date(d, "created_at")!.Value, Number(d, "budget_allocation") ?? 0, Number(d, "total_maintenance_cost") ?? 0)).ToList();
    }

    public async Task<IReadOnlyList<FinancialUsage>> GetUsageAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, UtilizationCollection, Visible(clientId) & Between("date", fromUtc, toUtc),
            ["asset_registration_id", "site_name", "date", "running_minutes", "idle_minutes"], cancellationToken);
        return rows.Select(d => new FinancialUsage(
            Text(d, "asset_registration_id"), Text(d, "site_name"), Date(d, "date")!.Value, Number(d, "running_minutes") ?? 0, Number(d, "idle_minutes") ?? 0)).ToList();
    }

    public async Task<IReadOnlyList<FinancialDisposal>> GetOpenDisposalsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, DisposalCollection, Visible(clientId) & F.In("status", new[] { "Pending Approval", "Approved" }),
            ["request_number", "request_title", "status", "request_date", "submitted_at", "created_at", "method.expected_disposal_date", "disposal_cost", "book_value", "currency",
             "assets.asset_registration_id", "assets.location"], cancellationToken);

        return rows.Select(d => new FinancialDisposal(
            IdOf(d), Text(d, "request_number"), Text(d, "request_title"), Text(d, "status")!, Date(d, "request_date") ?? Date(d, "submitted_at") ?? Date(d, "created_at"),
            Date(d, "method.expected_disposal_date"), Number(d, "disposal_cost"), Number(d, "book_value"), Currency(d, "currency"),
            Items(d, "assets").Select(a => Text(a, "asset_registration_id")).OfType<string>().ToList(),
            Items(d, "assets").Select(a => Text(a, "location")).OfType<string>().ToList())).ToList();
    }

    private static string? Currency(BsonDocument document, string path) => Text(document, path)?.ToUpperInvariant();

    private static List<string> Strings(BsonDocument document, string path) =>
        Value(document, path) is { IsBsonArray: true } value ? value.AsBsonArray.Where(v => v.IsString).Select(v => v.AsString).ToList() : [];
}
