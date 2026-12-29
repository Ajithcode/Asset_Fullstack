using System.Globalization;
using MongoDB.Bson;
using A360.ReportAnalytics.Api.Analytics.Pages;
using A360.ReportAnalytics.Domain.Entities;
using A360.ReportAnalytics.Repository.Repositories;

namespace A360.ReportAnalytics.Api.DataExport;

/// <summary>Type: id, text, number, money, percent or date.</summary>
public sealed record ExportField(string Group, string Name, string Type);

public sealed record ExportDataset(string Id, string Name, IReadOnlyList<string> Modules, IReadOnlyList<string> Groups)
{
    /// <summary>A name appears once per dataset: Custodian is the asset's when the dataset has assets.</summary>
    public IReadOnlyList<ExportField> Fields { get; } = Groups.SelectMany(group => ExportDatasets.FieldGroups[group]).DistinctBy(field => field.Name).ToList();
}

/// <summary>The screen's datasets, read live from the records of the service that owns them. Amounts are in AED.</summary>
public static class ExportDatasets
{
    private static readonly string[] TextOperators = ["equals", "not equals", "contains"];
    private static readonly string[] IdOperators = ["equals", "starts with"];
    private static readonly string[] NumberOperators = ["=", ">", "<", "≥", "≤"];
    private static readonly string[] DateOperators = ["in last", "before", "after"];

    /// <summary>Fields no service records yet; they export empty.</summary>
    public static readonly string[] EmptyFields = ["Opex", "Score"];

    public static readonly IReadOnlyDictionary<string, IReadOnlyList<ExportField>> FieldGroups = new Dictionary<string, IReadOnlyList<ExportField>>
    {
        ["Assets"] = Group("Assets", "Asset ID:id", "Asset Name:text", "Category:text", "Location:text", "Status:text", "Condition:text", "Purchase Date:date", "Purchase Cost:money", "Custodian:text"),
        ["Maintenance"] = Group("Maintenance", "Work Order ID:id", "Work Type:text", "Priority:text", "Opened On:date", "Labour Hours:number", "Maintenance Cost:money", "Technician:text"),
        ["Inspection"] = Group("Inspection", "Inspection ID:id", "Checklist:text", "Result:text", "Score:percent", "Findings:number", "Inspected On:date", "Inspector:text"),
        ["Inventory"] = Group("Inventory", "Item Code:id", "Item Name:text", "Warehouse:text", "On Hand:number", "Reorder Level:number", "Unit Cost:money", "Last Movement:date"),
        ["Financial"] = Group("Financial", "Cost Center:text", "Capex:money", "Opex:money", "Depreciation:money", "Net Book Value:money", "Period:text"),
        ["Tracking & IoT"] = Group("Tracking & IoT", "Device ID:id", "Signal:text", "Battery:percent", "Utilization:percent", "Last Seen:date"),
        ["Audit & Compliance"] = Group("Audit & Compliance", "Audit ID:id", "Standard:text", "Site:text", "Open Findings:number", "Compliance Score:percent", "Due Date:date"),
        ["WIP / Operations"] = Group("WIP / Operations", "Job ID:id", "Production Line:text", "Stage:text", "Output Units:number", "On-time Completion:percent", "Planned Finish:date"),
        ["Movement & Custody"] = Group("Movement & Custody", "Transfer ID:id", "From Site:text", "To Site:text", "Moved On:date", "Custodian:text"),
        ["Contracts & Warranty"] = Group("Contracts & Warranty", "Contract ID:id", "Vendor:text", "Contract Value:money", "Warranty End:date")
    };

    public static readonly IReadOnlyList<ExportDataset> All =
    [
        new("DS-01", "Assets", ["Assets"], ["Assets"]),
        new("DS-02", "Maintenance", ["Maintenance"], ["Assets", "Maintenance"]),
        new("DS-03", "Inspection", ["Inspection"], ["Assets", "Inspection"]),
        new("DS-04", "Inventory", ["Inventory"], ["Inventory"]),
        new("DS-05", "Financial", ["Financial"], ["Assets", "Financial"]),
        new("DS-06", "Tracking & IoT", ["Tracking & IoT"], ["Assets", "Tracking & IoT"]),
        new("DS-07", "Audit & Compliance", ["Audit & Compliance"], ["Audit & Compliance"]),
        new("DS-08", "WIP / Operations", ["WIP / Operations"], ["WIP / Operations"]),
        new("DS-09", "Movement & Custody", ["Movement & Custody"], ["Assets", "Movement & Custody"]),
        new("DS-10", "Contracts & Warranty", ["Contracts & Warranty"], ["Assets", "Contracts & Warranty"]),
        new("DS-11", "Asset + Maintenance + Inspection", ["Assets", "Maintenance", "Inspection"], ["Assets", "Maintenance", "Inspection"])
    ];

    public static ExportDataset? Find(string? id) => All.FirstOrDefault(dataset => AnalyticsPageContext.Same(dataset.Id, id));

    public static IReadOnlyList<string> OperatorsFor(string type) => type switch { "text" => TextOperators, "id" => IdOperators, "date" => DateOperators, _ => NumberOperators };

    /// <summary>What is wrong with a filter, or null. The rules are the Export Builder's.</summary>
    public static string? FilterProblem(ExportDataset dataset, ExportFilterRule rule)
    {
        if (dataset.Fields.FirstOrDefault(field => field.Name == rule.Field) is not { } field)
        {
            return $"'{rule.Field}' is not a field of {dataset.Name}";
        }

        if (!OperatorsFor(field.Type).Contains(rule.Operator))
        {
            return $"{field.Name} can be filtered with: {string.Join(", ", OperatorsFor(field.Type))}";
        }

        return field.Type switch
        {
            _ when string.IsNullOrWhiteSpace(rule.Value) => $"{field.Name} needs a value",
            "number" or "money" or "percent" when !double.TryParse(rule.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out _) => $"{field.Name} needs a number",
            "date" when rule.Operator == "in last" && Since(rule.Value, DateTime.UtcNow) is null => $"Use e.g. \"30 days\" for {field.Name}",
            "date" when rule.Operator != "in last" && !DateOnly.TryParseExact(rule.Value.Trim(), "yyyy-MM-dd", out _) => $"Use YYYY-MM-DD for {field.Name}",
            _ => null
        };
    }

    public static async Task<List<Dictionary<string, object?>>> RowsAsync(ExportDataset dataset, IReadOnlyList<ExportFilterRule> filters, AnalyticsPageContext context) =>
        (await LoadAsync(dataset, context)).Where(row => filters.All(filter => Matches(row, dataset.Fields.First(field => field.Name == filter.Field), filter, context.UtcNow))).ToList();

    internal static bool Matches(IReadOnlyDictionary<string, object?> row, ExportField field, ExportFilterRule rule, DateTime now)
    {
        var value = row.GetValueOrDefault(field.Name);
        var wanted = rule.Value.Trim();
        switch (field.Type)
        {
            case "id" or "text":
                var text = value?.ToString() ?? string.Empty;
                return rule.Operator switch
                {
                    "equals" => text.Equals(wanted, StringComparison.OrdinalIgnoreCase),
                    "not equals" => !text.Equals(wanted, StringComparison.OrdinalIgnoreCase),
                    "starts with" => text.StartsWith(wanted, StringComparison.OrdinalIgnoreCase),
                    _ => text.Contains(wanted, StringComparison.OrdinalIgnoreCase)
                };
            case "date":
                return value is DateTime date && rule.Operator switch
                {
                    "in last" => date >= Since(wanted, now) && date <= now,
                    "before" => date.Date < Day(wanted),
                    _ => date.Date > Day(wanted)
                };
            default:
                var limit = double.Parse(wanted, NumberStyles.Float, CultureInfo.InvariantCulture);
                return value is double number && rule.Operator switch
                {
                    "=" => Math.Abs(number - limit) < 0.005, ">" => number > limit, "<" => number < limit, "≥" => number >= limit, _ => number <= limit
                };
        }
    }

    private static DateTime Day(string value) => DateTime.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>"30 days", "2 weeks" or "6 months" before now; null when it reads as none of them.</summary>
    private static DateTime? Since(string value, DateTime now)
    {
        var parts = value.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count > 1200 ? null
            : parts[1].TrimEnd('s') switch { "day" => now.AddDays(-count), "week" => now.AddDays(-7 * count), "month" => now.AddMonths(-count), _ => null };
    }

    private static List<ExportField> Group(string group, params string[] fields) =>
        fields.Select(field => field.Split(':')).Select(parts => new ExportField(group, parts[0], parts[1])).ToList();

    // ----- Reading -----

    private static async Task<List<Dictionary<string, object?>>> LoadAsync(ExportDataset dataset, AnalyticsPageContext context)
    {
        var assets = dataset.Groups.Contains("Assets") ? await AssetRowsAsync(context) : [];
        var index = await context.AssetsAsync();
        Dictionary<string, object?> With(string?[] assetIds, params (string Name, object? Value)[] values)
        {
            var asset = index.Find(assetIds);
            var row = asset is not null && assets.TryGetValue(asset.MongoId, out var known) ? new Dictionary<string, object?>(known) : [];
            foreach (var (name, value) in values)
            {
                row.TryAdd(name, value);
            }

            return row;
        }

        switch (dataset.Id)
        {
            case "DS-01":
                return [.. assets.Values];

            case "DS-02":
                return await WorkOrdersAsync(context, With);

            case "DS-03":
                return await InspectionsAsync(context, With);

            // One row per work order and one per inspection; the other side's columns stay empty.
            case "DS-11":
                return [.. await WorkOrdersAsync(context, With), .. await InspectionsAsync(context, With)];

            case "DS-04":
            {
                var items = (await context.ReadAsync("inventory_items")).ToDictionary(item => item.Key());
                var warehouses = (await context.ReadAsync("inventory_warehouses")).ToDictionary(warehouse => warehouse.Key(), warehouse => warehouse.Text("name"));
                var levels = (await context.ReadAsync("inventory_reorder_levels")).GroupBy(level => (level.Text("item_id"), level.Text("warehouse_id")))
                    .ToDictionary(group => group.Key, group => group.Max(level => level.Number("reorder_level")));
                return (await context.ReadAsync("inventory_stock_balances")).GroupBy(balance => (Item: balance.Text("item_id"), Warehouse: balance.Text("warehouse_id")))
                    .Where(group => group.Key.Item is not null && items.ContainsKey(group.Key.Item))
                    .Select(group =>
                    {
                        var item = items[group.Key.Item!];
                        return With([], ("Item Code", item.Text("item_code")), ("Item Name", item.Text("item_name")), ("Warehouse", warehouses.GetValueOrDefault(group.Key.Warehouse ?? string.Empty)),
                            ("On Hand", group.Sum(balance => balance.Number("quantity_on_hand") ?? 0)), ("Reorder Level", levels.GetValueOrDefault(group.Key) ?? item.Number("reorder_level")),
                            ("Unit Cost", context.ToAed(item.Number("unit_cost") ?? 0, item.Text("currency"))), ("Last Movement", group.Max(balance => balance.Date("last_movement_at"))));
                    }).ToList();
            }

            case "DS-05":
            {
                var asOf = $"As of {context.UtcNow:yyyy-MM-dd}";
                return (await FinancialAnalyticsPage.ValuationsAsync(context)).Select(row => With([row.Key], ("Cost Center", row.Value.CostCenter), ("Capex", row.Value.Cost),
                    ("Depreciation", row.Value.Depreciation), ("Net Book Value", Math.Round(row.Value.Cost - row.Value.Depreciation, 2)), ("Period", asOf))).ToList();
            }

            case "DS-06":
            {
                var usage = await FinancialAnalyticsPage.UsageAsync(context, index);
                var health = (await context.ReadAsync("DeviceHealth")).Where(row => row.Text("device_id") is not null).GroupBy(row => row.Text("device_id")!)
                    .ToDictionary(group => group.Key, group => group.OrderByDescending(row => row.Date("last_seen_at")).First());
                return (await context.ReadAsync("IoTDevice")).Select(device =>
                {
                    var record = health.GetValueOrDefault(device.Text("device_id") ?? string.Empty) ?? health.GetValueOrDefault(device.Key());
                    var asset = index.Find(device.Text("asset_registration_id"), device.Text("asset_code"));
                    double? used = asset is not null && usage.TryGetValue(asset.MongoId, out var time) ? AnalyticsMath.Percent(time.Running, time.Running + time.Idle) : null;
                    return With([asset?.MongoId], ("Device ID", device.Text("device_id")), ("Signal", record?.Number("signal_strength_dbm") is { } signal ? $"{signal:0} dBm" : null),
                        ("Battery", device.Number("battery_level") ?? record?.Number("battery_level")), ("Utilization", used), ("Last Seen", device.Date("last_seen_at") ?? record?.Date("last_seen_at")));
                }).ToList();
            }

            case "DS-07":
            {
                var results = (await context.ReadAsync("asset_audit_results", null, "audit_id", "result")).ToLookup(result => result.Text("audit_id"));
                return (await context.ReadAsync("AssetAudit")).Select(audit =>
                {
                    var checkedAssets = results[audit.Key()].ToList();
                    var wrong = checkedAssets.Count(result => AnalyticsMath.Has(result.Text("result"), "missing", "mismatch", "damaged", "discrepan", "not found"));
                    return With([], ("Audit ID", audit.Text("audit_reference")), ("Standard", audit.Text("audit_type")), ("Site", audit.Text("scope.location_name")),
                        ("Open Findings", audit.Number("discrepancy_count") ?? wrong), ("Compliance Score", AnalyticsMath.Percent(checkedAssets.Count - wrong, checkedAssets.Count)),
                        ("Due Date", audit.Date("schedule.end_date")));
                }).ToList();
            }

            case "DS-08":
                return (await context.ReadAsync(DashboardDataRepository.JobCollection)).Select(job =>
                {
                    var (planned, finished) = (job.Date("planned_end_date"), job.Date("actual_end_date") ?? job.Date("completed_date"));
                    return With([], ("Job ID", job.Text("job_id")), ("Production Line", job.Text("production_line") ?? job.Text("line")), ("Stage", job.Text("stage") ?? job.Text("status")),
                        ("Output Units", job.Number("completed_quantity")), ("On-time Completion", planned is null || finished is null ? null : finished.Value.Date <= planned.Value.Date ? 100d : 0d),
                        ("Planned Finish", planned));
                }).ToList();

            case "DS-09":
                return (await context.ReadAsync("asset_movements")).SelectMany(movement => movement.Items("assets").Select(asset => With([asset.Text("asset_id"), asset.Text("asset_tag")],
                    ("Asset Name", asset.Text("asset_name")), ("Transfer ID", movement.Text("movement_number")), ("From Site", movement.Text("from_location.site_name")),
                    ("To Site", movement.Text("to_location.site_name")), ("Moved On", movement.Date("received_at") ?? movement.Date("dispatched_at")), ("Custodian", movement.Text("received_by"))))).ToList();

            case "DS-10":
            {
                var warranties = (await context.ReadAsync(DashboardDataRepository.AssetCollection, null, "purchase_warranty.warranty")).ToDictionary(asset => asset.Key(), WarrantyEnd);
                return (await context.ReadAsync("asset_contracts")).SelectMany(contract => contract.Texts("asset_ids").DefaultIfEmpty(string.Empty).Select(id =>
                {
                    var asset = index.Find(id);
                    return With([asset?.MongoId], ("Contract ID", contract.Text("contract_number")), ("Vendor", contract.Text("counterparty")),
                        ("Contract Value", contract.Number("value") is { } value ? context.ToAed(value, contract.Text("currency")) : null),
                        ("Warranty End", asset is null ? null : warranties.GetValueOrDefault(asset.MongoId)));
                })).ToList();
            }

            default:
                throw new InvalidOperationException($"Dataset {dataset.Id} has no reader");
        }
    }

    private static DateTime? WarrantyEnd(BsonDocument asset) => new[] { "warranty_end_date", "end_date", "warranty_expiry_date", "expiry_date" }
        .Select(name => asset.Date($"purchase_warranty.warranty.{name}")).FirstOrDefault(date => date is not null);

    private static async Task<Dictionary<string, Dictionary<string, object?>>> AssetRowsAsync(AnalyticsPageContext context)
    {
        var details = (await context.ReadAsync(DashboardDataRepository.AssetCollection, null, "purchase_warranty.purchase", "location_assignment.assignment.assigned_to_name")).ToDictionary(row => row.Key());
        return (await context.AssetsAsync()).All.ToDictionary(asset => asset.MongoId, asset =>
        {
            var detail = details.GetValueOrDefault(asset.MongoId) ?? [];
            var cost = detail.Number("purchase_warranty.purchase.total_cost") ?? detail.Number("purchase_warranty.purchase.purchase_cost");
            return new Dictionary<string, object?>
            {
                ["Asset ID"] = asset.AssetId ?? asset.MongoId, ["Asset Name"] = asset.AssetName, ["Category"] = asset.Category, ["Location"] = asset.Location, ["Status"] = asset.Status,
                ["Condition"] = asset.Condition, ["Purchase Date"] = detail.Date("purchase_warranty.purchase.purchase_date"),
                ["Purchase Cost"] = cost is null ? null : context.ToAed(cost.Value, detail.Text("purchase_warranty.purchase.currency")),
                ["Custodian"] = detail.Text("location_assignment.assignment.assigned_to_name")
            };
        });
    }

    private delegate Dictionary<string, object?> RowBuilder(string?[] assetIds, params (string Name, object? Value)[] values);

    private static async Task<List<Dictionary<string, object?>>> WorkOrdersAsync(AnalyticsPageContext context, RowBuilder with) =>
        (await context.ReadAsync(DashboardDataRepository.WorkOrderCollection)).Select(order => with([order.Text("asset_id")],
            ("Asset Name", order.Text("asset_name")), ("Work Order ID", order.Text("work_order_id")), ("Work Type", order.Text("work_type")), ("Priority", order.Text("priority")),
            ("Opened On", order.Date("created_at")), ("Labour Hours", order.Items("labour").Sum(line => line.Number("hours") ?? 0)),
            ("Maintenance Cost", Math.Round(order.Items("labour").Sum(line => (line.Number("hours") ?? 0) * (line.Number("hourly_rate") ?? 0))
                + order.Items("parts").Sum(part => (part.Number("quantity") ?? 0) * (part.Number("unit_cost") ?? 0)) + (order.Number("additional_cost") ?? 0), 2)),
            ("Technician", order.Text("assigned_technician")))).ToList();

    private static async Task<List<Dictionary<string, object?>>> InspectionsAsync(AnalyticsPageContext context, RowBuilder with)
    {
        var findings = (await context.ReadAsync("inspection_findings", null, "inspection_code")).ToLookup(finding => finding.Text("inspection_code"));
        return (await context.ReadAsync("inspections")).Select(inspection => with([inspection.Text("asset_code")],
            ("Asset Name", inspection.Text("asset_name")), ("Inspection ID", inspection.Text("inspection_code")), ("Checklist", inspection.Text("inspection_type_name")),
            ("Result", inspection.Text("overall_result")), ("Findings", (double)findings[inspection.Text("inspection_code")].Count()),
            ("Inspected On", inspection.Date("completed_at")), ("Inspector", inspection.Text("assigned_to")))).ToList();
    }
}
