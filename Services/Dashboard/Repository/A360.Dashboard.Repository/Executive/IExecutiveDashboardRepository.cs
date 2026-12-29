namespace A360.Dashboard.Repository.Executive;

/// <summary>
/// Read-only access to the records behind the Executive Dashboard. Every method returns the client's records and those
/// shared by every client (no client_id); a null client reads everything. Deleted records are left out.
/// </summary>
public interface IExecutiveDashboardRepository
{
    /// <summary>Unfinished work orders, plus every one created, scheduled, finished or changed since <paramref name="sinceUtc"/>.</summary>
    Task<IReadOnlyList<ExecutiveWorkOrder>> GetWorkOrdersAsync(string? clientId, DateTime sinceUtc, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ExecutiveUtilization>> GetUtilizationAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ExecutiveIoTAlert>> GetUnresolvedIoTAlertsAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ExecutiveFailedInspection>> GetFailedInspectionsAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);

    /// <summary>Spare parts at or below their minimum stock level.</summary>
    Task<IReadOnlyList<ExecutiveLowStockPart>> GetLowStockPartsAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ExecutivePmSchedule>> GetPmSchedulesDueAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);
}
