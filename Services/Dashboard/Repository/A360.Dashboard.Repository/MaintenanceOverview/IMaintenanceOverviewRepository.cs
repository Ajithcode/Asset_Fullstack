namespace A360.Dashboard.Repository.MaintenanceOverview;

/// <summary>
/// Read-only access to the records behind the Maintenance Overview dashboard: the client's records and those shared by every
/// client (no client_id); a null client reads everything. Deleted records are left out.
/// </summary>
public interface IMaintenanceOverviewRepository
{
    /// <summary>Unfinished work orders, plus every one created, scheduled, due or finished since <paramref name="sinceUtc"/>.</summary>
    Task<IReadOnlyList<MaintenanceWorkOrder>> GetWorkOrdersAsync(string? clientId, DateTime sinceUtc, CancellationToken cancellationToken = default);

    /// <summary>Downtime overlapping [from, to), including what is still open.</summary>
    Task<IReadOnlyList<MaintenanceDowntime>> GetDowntimeAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);
}
