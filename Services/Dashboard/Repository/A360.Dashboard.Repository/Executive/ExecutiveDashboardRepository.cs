using A360.Dashboard.Repository.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;
using static A360.Dashboard.Repository.Repositories.SharedRecords;

namespace A360.Dashboard.Repository.Executive;

public sealed class ExecutiveDashboardRepository(IMongoDatabase database) : IExecutiveDashboardRepository
{
    public const string WorkOrderCollection = "work_orders";
    public const string UtilizationCollection = "AssetUtilization";
    public const string IoTAlertCollection = "IoTAlert";
    public const string InspectionCollection = "inspections";
    public const string SparePartCollection = "spare_parts";
    public const string PmScheduleCollection = "preventive_maintenance_schedules";

    /// <summary>Statuses after which a work order needs no more work (as in the Maintenance service).</summary>
    public static readonly string[] FinishedWorkOrderStatuses = ["Completed", "Closed", "Cancelled", "Canceled", "Rejected"];

    private static readonly string[] ResolvedAlertStatuses = ["Resolved", "Closed", "Dismissed"];
    private static readonly string[] FailedResults = ["Fail", "Failed"];

    private static readonly FilterDefinitionBuilder<BsonDocument> F = Builders<BsonDocument>.Filter;

    public async Task<IReadOnlyList<ExecutiveWorkOrder>> GetWorkOrdersAsync(string? clientId, DateTime sinceUtc, CancellationToken cancellationToken = default)
    {
        var match = Visible(clientId) & F.Or(
            F.Nin("status", FinishedWorkOrderStatuses),
            F.Gte("created_at", sinceUtc),
            F.Gte("scheduled_date", sinceUtc),
            F.Gte("actual_end_date", sinceUtc),
            F.Gte("updated_at", sinceUtc));

        var rows = await FindAsync(WorkOrderCollection, match,
            ["work_order_id", "asset_id", "asset_name", "work_type", "priority", "status", "site", "scheduled_date", "due_date", "actual_end_date", "created_at", "updated_at"],
            cancellationToken);

        return rows.Select(d => new ExecutiveWorkOrder(
            IdOf(d), Text(d, "work_order_id"), Text(d, "asset_id"), Text(d, "asset_name"), Text(d, "work_type"), Text(d, "priority"), Text(d, "status"), Text(d, "site"),
            Date(d, "scheduled_date"), Date(d, "due_date"), Date(d, "actual_end_date"), Date(d, "created_at"), Date(d, "updated_at"))).ToList();
    }

    public async Task<IReadOnlyList<ExecutiveUtilization>> GetUtilizationAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(UtilizationCollection, Visible(clientId) & Between("date", fromUtc, toUtc),
            ["asset_registration_id", "site_name", "date", "running_minutes", "idle_minutes"], cancellationToken);

        return rows.Select(d => new ExecutiveUtilization(
            Text(d, "asset_registration_id"), Text(d, "site_name"), Date(d, "date")!.Value, Number(d, "running_minutes") ?? 0, Number(d, "idle_minutes") ?? 0)).ToList();
    }

    public async Task<IReadOnlyList<ExecutiveIoTAlert>> GetUnresolvedIoTAlertsAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(IoTAlertCollection,
            Visible(clientId) & Between("raised_at", fromUtc, toUtc) & F.Nin("status", ResolvedAlertStatuses),
            ["asset_registration_id", "asset_name", "site_id", "site_name", "event_type", "severity", "message", "raised_at"], cancellationToken);

        return rows.Select(d => new ExecutiveIoTAlert(
            IdOf(d), Text(d, "asset_registration_id"), Text(d, "asset_name"), Text(d, "site_id"), Text(d, "site_name"),
            Text(d, "event_type"), Text(d, "severity"), Text(d, "message"), Date(d, "raised_at")!.Value)).ToList();
    }

    public async Task<IReadOnlyList<ExecutiveFailedInspection>> GetFailedInspectionsAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(InspectionCollection,
            Visible(clientId) & (F.In("status", FailedResults) | F.In("responses.result", FailedResults)),
            ["inspection_code", "title", "asset_code", "asset_name", "site_name", "completed_at", "created_at"], cancellationToken);

        // completed_at is an ISO string in this collection, so the period is applied here.
        return rows
            .Select(d => (Row: d, At: Date(d, "completed_at") ?? Date(d, "created_at")))
            .Where(x => x.At >= fromUtc && x.At < toUtc)
            .Select(x => new ExecutiveFailedInspection(
                IdOf(x.Row), Text(x.Row, "inspection_code"), Text(x.Row, "title"), Text(x.Row, "asset_code"), Text(x.Row, "asset_name"), Text(x.Row, "site_name"), x.At!.Value))
            .ToList();
    }

    public async Task<IReadOnlyList<ExecutiveLowStockPart>> GetLowStockPartsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var low = new BsonDocument("$expr", new BsonDocument("$lte", new BsonArray { "$quantity_in_stock", "$minimum_stock_level" }));
        var rows = await FindAsync(SparePartCollection, Visible(clientId) & low,
            ["part_id", "part_name", "quantity_in_stock", "minimum_stock_level", "created_at", "updated_at"], cancellationToken);

        return rows.Select(d => new ExecutiveLowStockPart(
            IdOf(d), Text(d, "part_id"), Text(d, "part_name"), Number(d, "quantity_in_stock") ?? 0, Number(d, "minimum_stock_level") ?? 0,
            Date(d, "updated_at") ?? Date(d, "created_at"))).ToList();
    }

    public async Task<IReadOnlyList<ExecutivePmSchedule>> GetPmSchedulesDueAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(PmScheduleCollection, Visible(clientId) & Between("next_due_date", fromUtc, toUtc),
            ["pm_schedule_id", "asset_id", "asset_name", "location", "next_due_date"], cancellationToken);

        return rows.Select(d => new ExecutivePmSchedule(
            IdOf(d), Text(d, "pm_schedule_id"), Text(d, "asset_id"), Text(d, "asset_name"), Text(d, "location"), Date(d, "next_due_date")!.Value)).ToList();
    }

    private Task<List<BsonDocument>> FindAsync(string collection, FilterDefinition<BsonDocument> match, string[] fields, CancellationToken ct) =>
        SharedRecords.FindAsync(database, collection, match, fields, ct);
}
