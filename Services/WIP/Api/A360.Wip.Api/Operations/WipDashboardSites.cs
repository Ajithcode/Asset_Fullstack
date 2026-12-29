using A360.Wip.Api.Contracts;
using A360.Wip.Api.Endpoints;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Wip.Api.Operations;

/// <summary>
/// The Organization and Site dropdowns of the WIP dashboard. Organizations and sites come from Master Data
/// (master_organizations, master_sites; read only), plus the sites of Location Management that Master Data does not have.
/// A job or resource is at a site when its location sits under it, matched on id, code or name because the two lists
/// are maintained separately.
/// </summary>
public sealed class WipDashboardSites(IMongoDatabase database, ILocationMasterRepository locations)
{
    private sealed record Site(string Id, string Name, string? Code, HashSet<string> Keys);

    private sealed record Organization(string Id, string Name, HashSet<string> SiteKeys);

    public async Task<WipDashboardFiltersResponse> OptionsAsync(string? clientId, CancellationToken ct)
    {
        var sites = SitesOf(await MasterAsync("master_sites", clientId, ct), await locations.GetAllForClientAsync(clientId, ct));
        var organizations = OrganizationsOf(await MasterAsync("master_organizations", clientId, ct));

        return new WipDashboardFiltersResponse(
            organizations.Select(o => new WipDashboardOrganizationOption(o.Id, o.Name, sites.Where(s => s.Keys.Overlaps(o.SiteKeys)).Select(s => s.Id).ToList())).ToList(),
            sites.Select(s => new WipDashboardSiteOption(s.Id, s.Name, s.Code)).ToList(),
            [7, 30, 90],
            WipDashboardQuery.DefaultDays);
    }

    /// <summary>The filter for the chosen organization and site, or the errors when one of them does not exist.</summary>
    public async Task<(WipDashboardScope Scope, Dictionary<string, string[]>? Errors)> ScopeAsync(WipDashboardQuery query, string? clientId, CancellationToken ct)
    {
        if (query.Organization is null && query.Site is null) return (WipDashboardScope.Everything, null);

        var all = await locations.GetAllForClientAsync(clientId, ct);
        var sites = SitesOf(await MasterAsync("master_sites", clientId, ct), all);
        var required = new List<HashSet<string>>();

        if (query.Organization is { } wanted)
        {
            var organization = OrganizationsOf(await MasterAsync("master_organizations", clientId, ct))
                .FirstOrDefault(o => WipScreenSupport.Same(o.Id, wanted) || WipScreenSupport.Same(o.Name, wanted));
            if (organization is null) return (WipDashboardScope.Everything, new() { ["organizationId"] = ["Organization not found."] });
            required.Add(Keys(organization.SiteKeys.Concat(sites.Where(s => s.Keys.Overlaps(organization.SiteKeys)).SelectMany(s => s.Keys))));
        }

        if (query.Site is { } siteId)
        {
            // An id is exact; a code or name only counts when no id matches.
            var site = sites.FirstOrDefault(s => WipScreenSupport.Same(s.Id, siteId)) ?? sites.FirstOrDefault(s => s.Keys.Contains(siteId));
            if (site is null) return (WipDashboardScope.Everything, new() { ["siteId"] = ["Site not found."] });
            required.Add(site.Keys);
        }

        return (new WipDashboardScope(required, all), null);
    }

    private static List<Site> SitesOf(IReadOnlyList<BsonDocument> master, IReadOnlyList<LocationMaster> all)
    {
        var sites = master.Select(d =>
        {
            var id = d["_id"].ToString()!;
            var code = Text(d, "code");
            var name = Text(d, "site_name") ?? code ?? id;
            return new Site(id, name, code, Keys([id, code, name]));
        }).ToList();

        foreach (var root in all.Where(l => LocationLevels.Infer(l) == LocationLevels.Site))
        {
            var keys = WipDashboardScope.SiteKeys(root);
            if (sites.FirstOrDefault(s => s.Keys.Overlaps(keys)) is { } known) known.Keys.UnionWith(keys);
            else sites.Add(new Site(root.Id, WipScreenSupport.Clean(root.FacilityName) ?? WipScreenSupport.Clean(root.LocationName) ?? WipScreenSupport.Clean(root.Site) ?? root.LocationId, root.LocationId, keys));
        }

        return sites.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<Organization> OrganizationsOf(IReadOnlyList<BsonDocument> master) => master
        .Select(d => new Organization(
            d["_id"].ToString()!,
            Text(d, "organization_name") ?? Text(d, "code") ?? d["_id"].ToString()!,
            Keys(d.TryGetValue("sites", out var links) && links.IsBsonArray
                ? links.AsBsonArray.OfType<BsonDocument>().Select(l => Text(l, "id") ?? Text(l, "name"))
                : [])))
        .OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// <summary>The client's records and those shared by every client (no client_id), as elsewhere for Master Data.</summary>
    private Task<List<BsonDocument>> MasterAsync(string collection, string? clientId, CancellationToken ct)
    {
        var f = Builders<BsonDocument>.Filter;
        var visible = f.Ne("is_deleted", true);
        if (!string.IsNullOrWhiteSpace(clientId)) visible &= f.Eq("client_id", clientId) | f.Eq("client_id", BsonNull.Value);

        return database.GetCollection<BsonDocument>(collection).Find(visible)
            .Project(Builders<BsonDocument>.Projection.Include("site_name").Include("organization_name").Include("code").Include("sites"))
            .ToListAsync(ct);
    }

    private static string? Text(BsonDocument document, string field) =>
        document.TryGetValue(field, out var value) && !value.IsBsonNull ? WipScreenSupport.Clean(value.ToString()) : null;

    internal static HashSet<string> Keys(IEnumerable<string?> values) =>
        values.Select(WipScreenSupport.Clean).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Which jobs and resources the chosen organization and site cover.</summary>
public sealed class WipDashboardScope
{
    public static readonly WipDashboardScope Everything = new([], []);

    private readonly IReadOnlyList<HashSet<string>> _required;
    private readonly Dictionary<string, LocationMaster> _byId;
    private readonly Dictionary<string, LocationMaster> _byCode;
    private readonly ILookup<string, LocationMaster> _byName;

    /// <param name="required">Site keys (ids, codes, names); a record must match every set.</param>
    public WipDashboardScope(IReadOnlyList<HashSet<string>> required, IReadOnlyList<LocationMaster> locations)
    {
        _required = required;
        _byId = locations.ToDictionary(l => l.Id);
        _byCode = locations.Where(l => !string.IsNullOrWhiteSpace(l.LocationId))
            .GroupBy(l => l.LocationId.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        _byName = locations.Where(l => !string.IsNullOrWhiteSpace(l.LocationName)).ToLookup(l => l.LocationName!.Trim(), StringComparer.OrdinalIgnoreCase);
    }

    public bool IsEverything => _required.Count == 0;

    public bool Covers(JobOrder job) => Covers(job.LocationId, job.LocationName, job.Plant);

    public bool Covers(ResourceMaster resource) => Covers(resource.LocationId, resource.LocationName, null);

    private bool Covers(string? locationId, string? locationName, string? plant)
    {
        if (IsEverything) return true;

        var keys = WipDashboardSites.Keys([locationId, locationName, plant]);
        if (Find(locationId) is { } location)
        {
            keys = SiteKeys(location);
            if (location.SiteId is { } rootId && _byId.TryGetValue(rootId, out var root)) keys.UnionWith(SiteKeys(root));
        }

        return _required.All(set => set.Overlaps(keys));

        // A name is used only when one location has it ("Floor 1" exists in many buildings).
        LocationMaster? Find(string? id) =>
            WipScreenSupport.Clean(id) is { } key && (_byId.TryGetValue(key, out var found) || _byCode.TryGetValue(key, out found)) ? found
            : WipScreenSupport.Clean(locationName) is { } name && _byName[name].Take(2).ToList() is [var only] ? only
            : null;
    }

    /// <summary>What names the site of a location: its root site's id and name, and its own id, code and names when it is the site.</summary>
    internal static HashSet<string> SiteKeys(LocationMaster location) =>
        LocationLevels.Infer(location) == LocationLevels.Site
            ? WipDashboardSites.Keys([location.Id, location.LocationId, location.LocationName, location.FacilityName, location.Site])
            : WipDashboardSites.Keys([location.SiteId, location.Site]);
}
