using A360.Dashboard.Api.Contracts;
using A360.Dashboard.Repository.Scope;

namespace A360.Dashboard.Api.Scope;

/// <summary>Loads the scope of a request, and the options of the Organization, Site and period dropdowns.</summary>
public sealed class DashboardScopeLoader(IDashboardScopeRepository repository)
{
    /// <summary>The scope with the query's organization and site applied, or the errors when one of them does not exist.</summary>
    public async Task<(DashboardScope Scope, IReadOnlyList<ScopeAsset> Assets, Dictionary<string, string[]>? Errors)> LoadAsync(
        string? clientId, DashboardFilterQuery query, CancellationToken ct)
    {
        var (scope, assets, organizations) = await ReadAsync(clientId, ct);
        return (scope, assets, scope.Select(query.Organization, query.Site, organizations));
    }

    public async Task<DashboardFiltersResponse> GetFiltersAsync(string? clientId, CancellationToken ct)
    {
        var (scope, _, organizations) = await ReadAsync(clientId, ct);
        return new DashboardFiltersResponse(
            organizations.Select(o => new DashboardOrganizationOption(o.Id, o.Name, scope.SiteIdsOf(o))).ToList(),
            scope.Sites.Select(s => new DashboardSiteOption(s.Id, s.Name, s.Code)).ToList(),
            [7, 30, 90],
            DashboardFilterQuery.DefaultDays);
    }

    private async Task<(DashboardScope Scope, IReadOnlyList<ScopeAsset> Assets, IReadOnlyList<ScopeOrganization> Organizations)> ReadAsync(
        string? clientId, CancellationToken ct)
    {
        var sites = repository.GetSitesAsync(clientId, ct);
        var assets = repository.GetAssetsAsync(clientId, ct);
        var organizations = repository.GetOrganizationsAsync(clientId, ct);
        await Task.WhenAll(sites, assets, organizations);
        return (new DashboardScope(sites.Result, assets.Result), assets.Result, organizations.Result);
    }
}
