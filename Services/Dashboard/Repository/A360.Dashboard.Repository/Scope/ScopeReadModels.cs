namespace A360.Dashboard.Repository.Scope;

/// <summary>A site of Master Data (master_sites).</summary>
public sealed record ScopeSite(string Id, string Name, string? Code);

/// <summary>A Master Data organization with the ids and names of its sites and business units.</summary>
public sealed record ScopeOrganization(string Id, string Name, IReadOnlyList<string> SiteKeys, IReadOnlyList<string> BusinessUnitKeys);

public sealed record ScopeAsset(
    string Id,
    string? RegistrationId,
    string? Tag,
    string? Name,
    string? Status,
    string? Category,
    string? Criticality,
    string? BusinessUnit,
    string? SiteId,
    string? SiteName,
    double? Latitude,
    double? Longitude,
    DateTime? CreatedAt);
