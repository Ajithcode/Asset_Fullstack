using MongoDB.Bson;
using MongoDB.Driver;
using static A360.Dashboard.Repository.Repositories.SharedRecords;

namespace A360.Dashboard.Repository.Scope;

public sealed class DashboardScopeRepository(IMongoDatabase database) : IDashboardScopeRepository
{
    public const string SiteCollection = "master_sites";
    public const string OrganizationCollection = "master_organizations";
    public const string AssetRegistrationCollection = "AssetRegistration";

    public async Task<IReadOnlyList<ScopeSite>> GetSitesAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, SiteCollection, Visible(clientId), ["site_name", "code"], cancellationToken);
        return rows.Select(d => new ScopeSite(IdOf(d), Text(d, "site_name") ?? Text(d, "code") ?? IdOf(d), Text(d, "code"))).ToList();
    }

    public async Task<IReadOnlyList<ScopeOrganization>> GetOrganizationsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, OrganizationCollection, Visible(clientId), ["organization_name", "code", "sites", "business_units"], cancellationToken);
        return rows
            .Select(d => new ScopeOrganization(IdOf(d), Text(d, "organization_name") ?? Text(d, "code") ?? IdOf(d), References(d, "sites"), References(d, "business_units")))
            .OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<IReadOnlyList<ScopeAsset>> GetAssetsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        const string location = "location_assignment.location.";
        var rows = await FindAsync(database, AssetRegistrationCollection, Visible(clientId),
            ["asset_registration_id", "status", "created_at", "basic_information.asset_name", "basic_information.asset_tag", "basic_information.status",
             "classification.category", "classification.criticality", "basic_information.criticality", "classification.business_unit", location + "site_id", location + "site_name", location + "latitude", location + "longitude"],
            cancellationToken);

        return rows.Select(d => new ScopeAsset(
            IdOf(d),
            Text(d, "asset_registration_id"),
            Text(d, "basic_information.asset_tag"),
            Text(d, "basic_information.asset_name"),
            Text(d, "basic_information.status") ?? Text(d, "status"),
            Text(d, "classification.category"),
            Text(d, "classification.criticality") ?? Text(d, "basic_information.criticality"),
            Text(d, "classification.business_unit"),
            Text(d, location + "site_id"),
            Text(d, location + "site_name"),
            Number(d, location + "latitude"),
            Number(d, location + "longitude"),
            Date(d, "created_at"))).ToList();
    }

    /// <summary>The ids and names of a list of { id, name } references.</summary>
    private static List<string> References(BsonDocument document, string field) =>
        Items(document, field).SelectMany(r => new[] { Text(r, "id"), Text(r, "name") }).OfType<string>().ToList();
}
