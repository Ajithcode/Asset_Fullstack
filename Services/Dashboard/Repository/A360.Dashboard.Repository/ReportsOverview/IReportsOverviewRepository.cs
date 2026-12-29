namespace A360.Dashboard.Repository.ReportsOverview;

/// <summary>
/// Read-only access to the report library of both reporting services, by their own rules of who sees what: a client's reports,
/// private ones only for their owner, team ones for the roles they are shared with. A null client reads every client's.
/// </summary>
public interface IReportsOverviewRepository
{
    Task<IReadOnlyList<LibraryReport>> GetReportsAsync(ReportViewer viewer, CancellationToken cancellationToken = default);

    /// <summary>The engine's schedules the viewer owns or receives.</summary>
    Task<IReadOnlyList<ReportTimetable>> GetEngineSchedulesAsync(ReportViewer viewer, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ReportExportRecord>> GetExportsAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ReportDeliveryRecord>> GetDeliveriesAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);

    /// <summary>Calls to the engine's external API and how many of them succeeded.</summary>
    Task<(int Calls, int Succeeded)> GetApiCallsAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);

    /// <summary>How often each standard and custom report was opened, ever, by record id.</summary>
    Task<IReadOnlyDictionary<string, int>> CountViewsAsync(string? clientId, CancellationToken cancellationToken = default);

    /// <summary>How often each engine report was run or exported, ever, by code.</summary>
    Task<IReadOnlyDictionary<string, int>> CountRunsAsync(string? clientId, CancellationToken cancellationToken = default);

    /// <summary>What was done to reports and their schedules in [from, to), newest first.</summary>
    Task<IReadOnlyList<ReportEvent>> GetEventsAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);
}
