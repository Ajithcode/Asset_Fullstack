using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.RbacSecurityEngine.ModuleAccess;

public sealed record RbacSite(string Id, string? Code, string Name);

public sealed record RbacSiteGroup(string? Id, string Name, IReadOnlyList<RbacSite> Sites);

/// <summary>Read-only look-up of Master Data › Organizations and Sites.</summary>
public sealed class RbacSites(IMongoDatabase database)
{
    private const int Most = 2000;

    public async Task<IReadOnlyList<RbacSiteGroup>> TreeAsync(string? clientId, CancellationToken cancellationToken)
    {
        var f = Builders<BsonDocument>.Filter;
        var visible = f.Ne("is_deleted", true);
        if (!string.IsNullOrWhiteSpace(clientId)) visible &= f.Eq("client_id", clientId) | f.Exists("client_id", false) | f.Eq("client_id", BsonNull.Value);
        var sites = (await database.GetCollection<BsonDocument>("master_sites").Find(visible).Limit(Most).ToListAsync(cancellationToken))
            .Select(d => new RbacSite(d["_id"].ToString()!, Text(d, "code"), Text(d, "site_name") ?? Text(d, "code") ?? d["_id"].ToString()!))
            .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var organizations = await database.GetCollection<BsonDocument>("master_organizations").Find(visible)
            .Project(Builders<BsonDocument>.Projection.Include("organization_name").Include("sites")).Limit(Most).ToListAsync(cancellationToken);

        // A site belongs to the first organization naming it (by id, or by name where the link has no id).
        var left = sites.ToList();
        var groups = new List<RbacSiteGroup>();
        foreach (var organization in organizations.OrderBy(o => Text(o, "organization_name"), StringComparer.OrdinalIgnoreCase))
        {
            if (!organization.TryGetValue("sites", out var links) || !links.IsBsonArray) continue;
            var ids = links.AsBsonArray.OfType<BsonDocument>().Select(l => Text(l, "id")).OfType<string>().ToHashSet();
            var names = links.AsBsonArray.OfType<BsonDocument>().Where(l => Text(l, "id") is null).Select(l => Text(l, "name")).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            var own = left.Where(s => ids.Contains(s.Id) || names.Contains(s.Name)).ToList();
            if (own.Count == 0) continue;
            left.RemoveAll(own.Contains);
            groups.Add(new RbacSiteGroup(organization["_id"].ToString(), Text(organization, "organization_name") ?? "Organization", own));
        }

        if (left.Count > 0) groups.Add(new RbacSiteGroup(null, groups.Count == 0 ? "Sites" : "Other sites", left));
        return groups;
    }

    private static string? Text(BsonDocument document, string field) =>
        document.TryGetValue(field, out var v) && !v.IsBsonNull && v.ToString() is { } text && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;
}
