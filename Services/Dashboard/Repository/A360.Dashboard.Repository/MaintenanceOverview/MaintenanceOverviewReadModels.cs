namespace A360.Dashboard.Repository.MaintenanceOverview;

// Read-only views of records the Maintenance service owns in the shared Asset360 database.

/// <param name="AssetId">The asset's registration id, tag or _id.</param>
/// <param name="Cost">Parts, labour and additional cost, as the Maintenance service totals them.</param>
public sealed record MaintenanceWorkOrder(
    string Id,
    string? WorkOrderId,
    string? AssetId,
    string? AssetName,
    string? Title,
    string? WorkType,
    string? Priority,
    string? Status,
    string? Site,
    string? Technician,
    DateTime? ScheduledDate,
    DateTime? DueDate,
    DateTime? ActualEndDate,
    DateTime? CreatedAt,
    double Cost);

/// <param name="End">Null while the asset is still down.</param>
public sealed record MaintenanceDowntime(string? AssetId, DateTime Start, DateTime? End, string? Reason);
