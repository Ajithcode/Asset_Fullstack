using MongoDB.Bson;
using MongoDB.Driver;
using static A360.Dashboard.Repository.Repositories.SharedRecords;

namespace A360.Dashboard.Repository.MaintenanceOverview;

public sealed class MaintenanceOverviewRepository(IMongoDatabase database) : IMaintenanceOverviewRepository
{
    public const string WorkOrderCollection = "work_orders";
    public const string DowntimeCollection = "downtime_records";

    private static readonly string[] FinishedStatuses = ["Completed", "Closed", "Cancelled", "Canceled", "Rejected"];

    private static readonly FilterDefinitionBuilder<BsonDocument> F = Builders<BsonDocument>.Filter;

    public async Task<IReadOnlyList<MaintenanceWorkOrder>> GetWorkOrdersAsync(string? clientId, DateTime sinceUtc, CancellationToken cancellationToken = default)
    {
        var match = Visible(clientId) & F.Or(
            F.Nin("status", FinishedStatuses),
            F.Gte("created_at", sinceUtc),
            F.Gte("scheduled_date", sinceUtc),
            F.Gte("due_date", sinceUtc),
            F.Gte("actual_end_date", sinceUtc));

        var rows = await FindAsync(database, WorkOrderCollection, match,
            ["work_order_id", "asset_id", "asset_name", "title", "work_type", "priority", "status", "site", "assigned_technician", "scheduled_date", "due_date", "actual_end_date",
             "created_at", "parts.quantity", "parts.unit_cost", "labour.hours", "labour.hourly_rate", "additional_cost"],
            cancellationToken);

        return rows.Select(d => new MaintenanceWorkOrder(
            IdOf(d), Text(d, "work_order_id"), Text(d, "asset_id"), Text(d, "asset_name"), Text(d, "title"), Text(d, "work_type"), Text(d, "priority"), Text(d, "status"),
            Text(d, "site"), Text(d, "assigned_technician"), Date(d, "scheduled_date"), Date(d, "due_date"), Date(d, "actual_end_date"), Date(d, "created_at"),
            Items(d, "parts").Sum(p => (Number(p, "quantity") ?? 0) * (Number(p, "unit_cost") ?? 0))
                + Items(d, "labour").Sum(l => (Number(l, "hours") ?? 0) * (Number(l, "hourly_rate") ?? 0))
                + (Number(d, "additional_cost") ?? 0))).ToList();
    }

    public async Task<IReadOnlyList<MaintenanceDowntime>> GetDowntimeAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, DowntimeCollection,
            Visible(clientId) & F.Lt("downtime_start", toUtc) & (F.Eq("downtime_end", BsonNull.Value) | F.Gt("downtime_end", fromUtc)),
            ["asset_id", "downtime_start", "downtime_end", "reason_for_downtime"], cancellationToken);

        return rows.Where(d => Date(d, "downtime_start") is not null)
            .Select(d => new MaintenanceDowntime(Text(d, "asset_id"), Date(d, "downtime_start")!.Value, Date(d, "downtime_end"), Text(d, "reason_for_downtime"))).ToList();
    }
}
