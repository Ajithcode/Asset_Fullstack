using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Integration.Maintenance;

/// <summary>A time an asset is under maintenance, so it cannot be reserved.</summary>
/// <param name="AssetReference">The asset as the Maintenance service names it (_id, registration id or tag).</param>
/// <param name="Source">"Work Order" or "Downtime".</param>
/// <param name="Ongoing">Started and not finished; End is then the planned end, or now when unknown.</param>
public sealed record MaintenanceWindow(
    string AssetReference,
    string Source,
    string? Reference,
    string? Title,
    DateTime Start,
    DateTime End,
    bool Ongoing);

public interface IMaintenanceWindowReader
{
    /// <summary>Maintenance overlapping fromUtc–toUtc; only of the given asset references when some are given.</summary>
    Task<IReadOnlyList<MaintenanceWindow>> GetAsync(
        IReadOnlyCollection<string>? assetReferences, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);
}

/// <summary>
/// Reads the Maintenance service's work_orders and downtime_records collections (same database). Read only.
/// A work order blocks its actual start–end, else its planned start–end; one with only a scheduled date blocks that day.
/// </summary>
public sealed class MaintenanceWindowReader : IMaintenanceWindowReader
{
    private static readonly string[] Finished = ["Completed", "Closed", "Cancelled", "Canceled", "Rejected"];

    private readonly IMongoCollection<BsonDocument> _workOrders;
    private readonly IMongoCollection<BsonDocument> _downtime;
    private readonly TimeProvider _clock;

    public MaintenanceWindowReader(IMongoDatabase database, TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _workOrders = database.GetCollection<BsonDocument>("work_orders");
        _downtime = database.GetCollection<BsonDocument>("downtime_records");
    }

    public Task<IReadOnlyList<MaintenanceWindow>> GetAsync(
        IReadOnlyCollection<string>? assetReferences, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.Maintenance, "read maintenance windows",
            () => ReadAsync(assetReferences, fromUtc, toUtc, cancellationToken));

    private async Task<IReadOnlyList<MaintenanceWindow>> ReadAsync(
        IReadOnlyCollection<string>? assetReferences, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var filter = Builders<BsonDocument>.Filter;
        var assetFilter = assetReferences is { Count: > 0 }
            ? filter.In("asset_id", assetReferences)
            : filter.Empty;
        var notDeleted = filter.Ne("is_deleted", true);

        var workOrders = await _workOrders
            .Find(notDeleted & assetFilter & filter.Or(
                filter.Gte("planned_end_date", fromUtc),
                filter.Gte("actual_end_date", fromUtc),
                filter.Gte("scheduled_date", fromUtc.AddDays(-1)),
                filter.And(filter.Ne("actual_start_date", BsonNull.Value), filter.Exists("actual_start_date"),
                    filter.Or(filter.Exists("actual_end_date", false), filter.Eq("actual_end_date", BsonNull.Value)))))
            .Project(Builders<BsonDocument>.Projection
                .Include("asset_id").Include("work_order_id").Include("title").Include("status")
                .Include("planned_start_date").Include("planned_end_date").Include("actual_start_date")
                .Include("actual_end_date").Include("scheduled_date").Include("estimated_hours"))
            .ToListAsync(cancellationToken);

        var windows = new List<MaintenanceWindow>();
        foreach (var document in workOrders)
        {
            if (WorkOrderWindow(document, now) is { } window && window.Start < toUtc && window.End > fromUtc)
            {
                windows.Add(window);
            }
        }

        var downtime = await _downtime
            .Find(notDeleted & assetFilter & filter.Or(
                filter.Gte("downtime_end", fromUtc),
                filter.Exists("downtime_end", false),
                filter.Eq("downtime_end", BsonNull.Value)))
            .Project(Builders<BsonDocument>.Projection
                .Include("asset_id").Include("downtime_start").Include("downtime_end").Include("reason_for_downtime"))
            .ToListAsync(cancellationToken);

        foreach (var document in downtime)
        {
            var asset = Text(document, "asset_id");
            var start = Date(document, "downtime_start");
            if (asset is null || start is null)
            {
                continue;
            }

            var end = Date(document, "downtime_end");
            var window = new MaintenanceWindow(asset, "Downtime", null, Text(document, "reason_for_downtime"),
                start.Value, end ?? (now > start ? now : start.Value.AddHours(1)), end is null);
            if (window.Start < toUtc && window.End > fromUtc)
            {
                windows.Add(window);
            }
        }

        return windows;
    }

    private static MaintenanceWindow? WorkOrderWindow(BsonDocument document, DateTime now)
    {
        var asset = Text(document, "asset_id");
        if (asset is null)
        {
            return null;
        }

        var status = Text(document, "status");
        var finished = status is not null && Finished.Contains(status, StringComparer.OrdinalIgnoreCase);
        var reference = Text(document, "work_order_id");
        var title = Text(document, "title");
        var plannedEnd = Date(document, "planned_end_date");

        if (Date(document, "actual_start_date") is { } actualStart)
        {
            if (Date(document, "actual_end_date") is { } actualEnd)
            {
                return new MaintenanceWindow(asset, "Work Order", reference, title, actualStart, actualEnd, false);
            }

            if (finished)
            {
                return null;
            }

            var end = plannedEnd is { } planned && planned > now ? planned : now;
            return new MaintenanceWindow(asset, "Work Order", reference, title, actualStart, end > actualStart ? end : actualStart.AddHours(1), true);
        }

        if (finished)
        {
            return null;
        }

        if (Date(document, "planned_start_date") is { } plannedStart)
        {
            var end = plannedEnd ?? plannedStart.AddHours(Hours(document) ?? 24);
            return end > plannedStart ? new MaintenanceWindow(asset, "Work Order", reference, title, plannedStart, end, false) : null;
        }

        if (Date(document, "scheduled_date") is { } scheduled)
        {
            var start = scheduled.Date;
            return new MaintenanceWindow(asset, "Work Order", reference, title, start, plannedEnd ?? start.AddDays(1), false);
        }

        return null;
    }

    private static string? Text(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsString && !string.IsNullOrWhiteSpace(value.AsString)
            ? value.AsString.Trim()
            : null;

    private static DateTime? Date(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsValidDateTime ? value.ToUniversalTime() : null;

    private static double? Hours(BsonDocument document) =>
        document.TryGetValue("estimated_hours", out var value) && value.IsNumeric && value.ToDouble() > 0 ? value.ToDouble() : null;
}
