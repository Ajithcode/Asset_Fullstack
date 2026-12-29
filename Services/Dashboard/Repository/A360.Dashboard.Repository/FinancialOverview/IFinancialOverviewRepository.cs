namespace A360.Dashboard.Repository.FinancialOverview;

/// <summary>
/// Read-only access to the records behind the Financial Overview dashboard: the client's records and those shared by every
/// client (no client_id); a null client reads everything. Deleted records are left out.
/// </summary>
public interface IFinancialOverviewRepository
{
    Task<IReadOnlyList<FinancialAsset>> GetAssetsAsync(string? clientId, CancellationToken cancellationToken = default);

    /// <summary>
    /// What was spent since <paramref name="sinceUtc"/>, each amount once: work orders (inspections apart), material used in
    /// production, stock issued for anything else, and carried-out disposals. Contracts are read apart.
    /// </summary>
    Task<IReadOnlyList<FinancialCost>> GetCostsAsync(string? clientId, DateTime sinceUtc, CancellationToken cancellationToken = default);

    /// <summary>Contracts we pay for that ran at some time since <paramref name="sinceUtc"/>.</summary>
    Task<IReadOnlyList<FinancialContract>> GetContractsAsync(string? clientId, DateTime sinceUtc, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FinancialBudget>> GetBudgetsAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FinancialUsage>> GetUsageAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FinancialDisposal>> GetOpenDisposalsAsync(string? clientId, CancellationToken cancellationToken = default);
}
