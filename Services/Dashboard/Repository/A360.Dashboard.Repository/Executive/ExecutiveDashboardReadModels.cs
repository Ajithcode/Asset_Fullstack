namespace A360.Dashboard.Repository.Executive;

// Read-only views of records other services own in the shared Asset360 database.

/// <param name="AssetId">The asset's registration id, tag or _id.</param>
public sealed record ExecutiveWorkOrder(
    string Id,
    string? WorkOrderId,
    string? AssetId,
    string? AssetName,
    string? WorkType,
    string? Priority,
    string? Status,
    string? Site,
    DateTime? ScheduledDate,
    DateTime? DueDate,
    DateTime? ActualEndDate,
    DateTime? CreatedAt,
    DateTime? UpdatedAt);

/// <summary>One asset's running and idle time on one day (Tracking service AssetUtilization).</summary>
public sealed record ExecutiveUtilization(string? AssetId, string? SiteName, DateTime Date, double RunningMinutes, double IdleMinutes);

/// <summary>An IoT alert that is not resolved or closed.</summary>
public sealed record ExecutiveIoTAlert(
    string Id, string? AssetId, string? AssetName, string? SiteId, string? SiteName, string? EventType, string? Severity, string? Message, DateTime RaisedAt);

/// <summary>An inspection that failed, by its status or by one of its answers.</summary>
public sealed record ExecutiveFailedInspection(
    string Id, string? Code, string? Title, string? AssetId, string? AssetName, string? SiteName, DateTime At);

public sealed record ExecutiveLowStockPart(string Id, string? PartId, string? Name, double InStock, double Minimum, DateTime? UpdatedAt);

public sealed record ExecutivePmSchedule(
    string Id, string? PmScheduleId, string? AssetId, string? AssetName, string? Location, DateTime NextDueDate);
