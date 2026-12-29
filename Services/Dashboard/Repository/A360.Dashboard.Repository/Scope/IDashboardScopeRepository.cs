namespace A360.Dashboard.Repository.Scope;

/// <summary>
/// The sites, organizations and assets the dashboard filters are built from: the client's records and those shared by every
/// client (no client_id); a null client reads everything. Deleted records are left out.
/// </summary>
public interface IDashboardScopeRepository
{
    Task<IReadOnlyList<ScopeSite>> GetSitesAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ScopeOrganization>> GetOrganizationsAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ScopeAsset>> GetAssetsAsync(string? clientId, CancellationToken cancellationToken = default);
}
