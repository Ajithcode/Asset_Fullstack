using A360.Maintenance.Domain.Entities;
using A360.Maintenance.Repository.Repositories;
using MongoDB.Driver;

namespace A360.Maintenance.Api.Endpoints;

public sealed record OpenWorkOrderItem(string Id, string WorkOrderId, string Title, string? Status, string Priority,
    DateTime? PlannedStart, DateTime? PlannedEnd, DateTime? DueDate);

/// <param name="InMaintenance">A work order is in progress, or downtime is open.</param>
public sealed record AssetMaintenanceStatus(
    string AssetId,
    bool InMaintenance,
    string? InMaintenanceBecause,
    IReadOnlyList<OpenWorkOrderItem> OpenWorkOrders,
    string? NextPmScheduleId,
    DateTime? NextPmDue,
    DateTime? LastMaintenanceDate,
    IReadOnlyList<MeterReadingResponse> LatestMeterReadings);

/// <summary>Per asset: is it under maintenance now, its open work orders, next preventive maintenance and latest meters.</summary>
public static class MaintenanceStatusEndpoints
{
    public static readonly string[] FinishedStatuses = ["Completed", "Closed", "Cancelled", "Canceled", "Rejected"];

    public static RouteGroupBuilder MapMaintenanceStatusEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/maintenance-status").WithTags("MaintenanceStatus");
        group.MapGet("", GetAsync).WithName("GetMaintenanceStatus");
        return group;
    }

    internal static List<string> SplitIds(string? ids) =>
        (ids ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().Take(500).ToList();

    private static async Task<IResult> GetAsync(
        string? assetIds, IWorkOrderRepository workOrders, IMeterReadingRepository meters, IMongoDatabase database,
        CancellationToken cancellationToken)
    {
        var ids = SplitIds(assetIds);
        if (ids.Count == 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["AssetIds"] = ["Give at least one asset id"] });
        }

        var now = DateTime.UtcNow;
        var orders = await workOrders.GetByAssetIdsAsync(ids, cancellationToken);
        var downtime = await database.GetCollection<DowntimeRecord>(DowntimeRecordRepository.CollectionName)
            .Find(Builders<DowntimeRecord>.Filter.In(x => x.AssetId, ids) & Builders<DowntimeRecord>.Filter.Ne(x => x.IsDeleted, true)
                  & Builders<DowntimeRecord>.Filter.Eq(x => x.DowntimeEnd, null) & Builders<DowntimeRecord>.Filter.Lte(x => x.DowntimeStart, now))
            .ToListAsync(cancellationToken);
        var schedules = await database.GetCollection<PreventiveMaintenance>(PreventiveMaintenanceRepository.CollectionName)
            .Find(Builders<PreventiveMaintenance>.Filter.In(x => x.AssetId, ids) & Builders<PreventiveMaintenance>.Filter.Ne(x => x.IsDeleted, true))
            .ToListAsync(cancellationToken);
        var latest = await meters.GetLatestAsync(ids, cancellationToken);

        return Results.Ok(ids.Select(id =>
        {
            var open = orders.Where(order => order.AssetId == id && !FinishedStatuses.Contains(order.Status, StringComparer.OrdinalIgnoreCase)).ToList();
            var working = open.FirstOrDefault(order => string.Equals(order.Status, "In Progress", StringComparison.OrdinalIgnoreCase)
                                                       || order is { ActualStartDate: not null, ActualEndDate: null });
            var down = downtime.FirstOrDefault(record => record.AssetId == id);
            var nextPm = schedules.Where(schedule => schedule.AssetId == id && schedule.NextDueDate is not null && schedule.Status != "Inactive")
                .OrderBy(schedule => schedule.NextDueDate).FirstOrDefault();
            var last = orders.Where(order => order.AssetId == id && order.ActualEndDate is not null).Max(order => order.ActualEndDate);

            return new AssetMaintenanceStatus(
                id,
                working is not null || down is not null,
                working is not null ? $"Work order {working.WorkOrderId} is in progress" : down is not null ? $"Down: {down.ReasonForDowntime ?? "open downtime"}" : null,
                open.Select(order => new OpenWorkOrderItem(order.Id, order.WorkOrderId, order.Title, order.Status, order.Priority,
                    order.PlannedStartDate, order.PlannedEndDate, order.DueDate)).ToList(),
                nextPm?.PmScheduleId,
                nextPm?.NextDueDate,
                last ?? schedules.Where(schedule => schedule.AssetId == id).Max(schedule => schedule.LastMaintenanceDate),
                latest.Where(reading => reading.AssetId == id).Select(MeterReadingResponse.FromEntity).ToList());
        }).ToList());
    }
}
