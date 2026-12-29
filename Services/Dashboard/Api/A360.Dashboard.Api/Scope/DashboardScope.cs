using A360.Dashboard.Repository.Scope;

namespace A360.Dashboard.Api.Scope;

/// <summary>
/// Which records the chosen organization and site cover, and which site each asset is at. Assets name their site by
/// Master Data id or by name; a site only found on assets is listed too. Work orders, alerts and utilization follow their
/// asset, or their own site when the asset is not registered.
/// </summary>
public sealed class DashboardScope
{
    private readonly List<ScopeSite> _sites;
    private readonly Dictionary<string, ScopeSite> _siteByKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ScopeAsset> _assetByKey = new(StringComparer.OrdinalIgnoreCase);
    private ScopeOrganization? _organization;
    private ScopeSite? _site;

    public DashboardScope(IReadOnlyList<ScopeSite> sites, IReadOnlyList<ScopeAsset> assets)
    {
        _sites = [.. sites];

        // Ids first, then codes and names, so a name never hides another site's id.
        foreach (var site in sites) _siteByKey.TryAdd(site.Id, site);
        foreach (var site in sites)
        {
            if (site.Code is not null) _siteByKey.TryAdd(site.Code, site);
            _siteByKey.TryAdd(site.Name, site);
        }

        foreach (var asset in assets)
        {
            if (SiteOf(asset) is null && (asset.SiteId ?? asset.SiteName) is { } id)
            {
                var site = new ScopeSite(id, asset.SiteName ?? id, null);
                _sites.Add(site);
                _siteByKey.TryAdd(site.Id, site);
                _siteByKey.TryAdd(site.Name, site);
            }

            _assetByKey.TryAdd(asset.Id, asset);
            if (asset.RegistrationId is not null) _assetByKey.TryAdd(asset.RegistrationId, asset);
            if (asset.Tag is not null) _assetByKey.TryAdd(asset.Tag, asset);
        }

        _sites = _sites.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public IReadOnlyList<ScopeSite> Sites => _sites;

    public bool IsEverything => _organization is null && _site is null;

    /// <summary>Applies the filters; returns the errors when one of them does not exist.</summary>
    public Dictionary<string, string[]>? Select(string? organization, string? site, IReadOnlyList<ScopeOrganization> organizations)
    {
        if (organization is not null)
        {
            _organization = organizations.FirstOrDefault(o => Same(o.Id, organization)) ?? organizations.FirstOrDefault(o => Same(o.Name, organization));
            if (_organization is null) return new() { ["organizationId"] = ["Organization not found."] };
        }

        if (site is not null)
        {
            _site = FindSite(site);
            if (_site is null) return new() { ["siteId"] = ["Site not found."] };
        }

        return null;
    }

    public List<string> SiteIdsOf(ScopeOrganization organization) =>
        organization.SiteKeys.Select(FindSite).OfType<ScopeSite>().Select(s => s.Id).Distinct().ToList();

    public ScopeAsset? FindAsset(string? key) => key is null ? null : _assetByKey.GetValueOrDefault(key);

    public ScopeSite? SiteOf(ScopeAsset asset) => FindSite(asset.SiteId) ?? FindSite(asset.SiteName);

    /// <summary>The site of a record: its asset's site, else the site the record names itself.</summary>
    public ScopeSite? SiteOf(string? assetKey, params string?[] siteKeys) =>
        (FindAsset(assetKey) is { } asset ? SiteOf(asset) : null) ?? siteKeys.Select(FindSite).FirstOrDefault(s => s is not null);

    public bool Covers(ScopeAsset asset) => Covers(SiteOf(asset), asset.BusinessUnit);

    public bool Covers(string? assetKey, params string?[] siteKeys) =>
        IsEverything || Covers(SiteOf(assetKey, siteKeys), FindAsset(assetKey)?.BusinessUnit);

    private bool Covers(ScopeSite? site, string? businessUnit)
    {
        if (_site is not null && site?.Id != _site.Id) return false;
        return _organization is null
            || (site is not null && SiteIdsOf(_organization).Contains(site.Id))
            || (businessUnit is not null && _organization.BusinessUnitKeys.Contains(businessUnit, StringComparer.OrdinalIgnoreCase));
    }

    private ScopeSite? FindSite(string? key) => string.IsNullOrWhiteSpace(key) ? null : _siteByKey.GetValueOrDefault(key.Trim());

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
}
