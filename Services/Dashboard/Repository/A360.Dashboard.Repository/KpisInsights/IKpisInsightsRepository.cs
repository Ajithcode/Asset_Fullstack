namespace A360.Dashboard.Repository.KpisInsights;

/// <summary>A production run of the WIP service (Production / Output) that was not cancelled.</summary>
/// <param name="Date">Started, else planned, else created: the date the Production / Output screen filters by.</param>
/// <param name="IsRunning">Its status is In Progress, so it lasts until now.</param>
public sealed record KpiProductionRun(
    string? AssetId, DateTime Date, DateTime? StartedAt, DateTime? EndedAt, bool IsRunning, double PlannedQty, double ActualQty, double RejectQty, double DowntimeMinutes);

public sealed record KpiStock(int Parts, int AboveMinimum);

/// <summary>
/// Read-only access to the records only the KPIs &amp; Insights dashboard needs: the client's and those shared by every client
/// (no client_id); a null client reads everything. Deleted records are left out.
/// </summary>
public interface IKpisInsightsRepository
{
    Task<IReadOnlyList<KpiProductionRun>> GetProductionRunsAsync(string? clientId, DateTime sinceUtc, CancellationToken cancellationToken = default);

    Task<KpiStock> GetStockAsync(string? clientId, CancellationToken cancellationToken = default);
}
