using A360.Domain.Entities;
using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.ReportingEngine.StandardCustom;

/// <summary>Who is looking: the client, their keys (null when they see everything of the client) and their roles (for team items).</summary>
public sealed record CatalogViewer(string? ClientId, IReadOnlyList<string>? Keys, IReadOnlyList<string>? Roles = null);

/// <summary>
/// Reports and dashboards: the standard ones (no client), and the client's custom ones that are shared or owned by
/// the viewer. Codes are unique per client.
/// </summary>
public abstract class ReportCatalogRepository<T>(IMongoCollection<T> collection, string indexName)
    : MongoRepository<T>(collection), IMongoIndexConfigurator where T : BaseEntity, IReportCatalogItem
{
    private static readonly Collation IgnoreCase = new("en", strength: CollationStrength.Secondary);

    protected static FilterDefinitionBuilder<T> F => Builders<T>.Filter;

    public static FilterDefinition<T> Visible(CatalogViewer viewer)
    {
        var standard = F.Eq("kind", ReportKinds.Standard) & F.Eq(x => x.ClientId, null);
        var custom = F.Eq("kind", ReportKinds.Custom);
        if (!string.IsNullOrWhiteSpace(viewer.ClientId))
        {
            custom &= F.Eq(x => x.ClientId, viewer.ClientId);
        }

        if (viewer.Keys is { } keys)
        {
            var seen = F.Eq("visibility", ReportVisibility.Shared) | F.AnyIn("owner_keys", keys);
            if (viewer.Roles is { Count: > 0 } roles)
            {
                seen |= F.Eq("visibility", ReportVisibility.Team) & F.AnyIn("team_roles", roles.Select(r => r.Trim().ToLowerInvariant()));
            }

            custom &= seen;
        }

        return F.Eq(x => x.IsDeleted, false) & (standard | custom);
    }

    public async Task<IReadOnlyList<T>> SearchAsync(
        CatalogViewer viewer, string? kind, string? category, string? search, FilterDefinition<T>? more, CancellationToken cancellationToken = default)
    {
        var query = Query(viewer, kind, category, search, more);
        return await Find(query).SortBy(x => x.Kind).ThenBy(x => x.Code).Limit(1000).ToListAsync(cancellationToken);
    }

    /// <summary>How many of each kind the viewer sees (Standard / Custom).</summary>
    public async Task<Dictionary<string, long>> CountByKindAsync(CatalogViewer viewer, FilterDefinition<T>? more, CancellationToken cancellationToken = default)
    {
        var query = Visible(viewer);
        if (more is not null) query &= more;
        var counts = new Dictionary<string, long>();
        foreach (var kind in ReportKinds.All)
        {
            counts[kind] = await Collection.CountDocumentsAsync(query & F.Eq("kind", kind), cancellationToken: cancellationToken);
        }

        return counts;
    }

    public static FilterDefinition<T> ModuleIs(string module) => F.Regex("module", MongoText.Exactly(module));

    protected FilterDefinition<T> Query(CatalogViewer viewer, string? kind, string? category, string? search, FilterDefinition<T>? more)
    {
        var query = Visible(viewer);
        if (!string.IsNullOrWhiteSpace(kind)) query &= F.Regex("kind", MongoText.Exactly(kind));
        if (!string.IsNullOrWhiteSpace(category)) query &= F.Regex("category", MongoText.Exactly(category));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex("code", pattern) | F.Regex("name", pattern) | F.Regex("description", pattern);
        }

        if (more is not null) query &= more;
        return query;
    }

    public async Task<T?> GetVisibleAsync(string id, CatalogViewer viewer, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(viewer) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>By code: the client's own before a standard one.</summary>
    public async Task<T?> GetByCodeAsync(string code, CatalogViewer viewer, CancellationToken cancellationToken = default)
    {
        var found = await Find(Visible(viewer) & F.Regex("code", MongoText.Exactly(code))).Limit(5).ToListAsync(cancellationToken);
        return found.FirstOrDefault(x => x.ClientId is not null && x.ClientId == viewer.ClientId) ?? found.FirstOrDefault();
    }

    /// <summary>By id, else by code.</summary>
    public async Task<T?> FindAsync(string idOrCode, CatalogViewer viewer, CancellationToken cancellationToken = default) =>
        await GetVisibleAsync(idOrCode, viewer, cancellationToken) ?? await GetByCodeAsync(idOrCode, viewer, cancellationToken);

    public async Task<bool> CodeTakenAsync(string code, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex("code", MongoText.Exactly(code));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    /// <summary>Saves when nobody saved in between; the caller has raised <c>Revision</c> by one.</summary>
    public async Task<bool> ReplaceIfRevisionAsync(T item, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.Id, item.Id) & F.Eq("revision", item.Revision - 1);
        var result = Session is { } session
            ? await Collection.ReplaceOneAsync(session, filter, item, cancellationToken: cancellationToken)
            : await Collection.ReplaceOneAsync(filter, item, cancellationToken: cancellationToken);
        return result.MatchedCount == 1;
    }

    /// <summary>Creates or replaces a built-in item (by code, no client), keeping its id.</summary>
    public async Task UpsertStandardAsync(T item, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.ClientId, null) & F.Eq("kind", ReportKinds.Standard) & F.Eq("code", item.Code);
        var existing = await Find(filter).FirstOrDefaultAsync(cancellationToken);
        item.Id = existing?.Id ?? ObjectId.GenerateNewId().ToString();
        item.Revision = (existing?.Revision ?? 0) + 1;
        await Collection.ReplaceOneAsync(filter, item, new ReplaceOptions { IsUpsert = true }, cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<T>(Builders<T>.IndexKeys.Ascending(x => x.ClientId).Ascending("code"),
                new CreateIndexOptions<T> { Name = indexName, Unique = true, Collation = IgnoreCase, PartialFilterExpression = new BsonDocument("is_deleted", false) }),
            new CreateIndexModel<T>(Builders<T>.IndexKeys.Ascending(x => x.ClientId).Ascending("owner_keys"), new CreateIndexOptions { Name = indexName + "_owner" })
        ], cancellationToken);
}

public sealed class ReportDefinitionRepository(IMongoDatabase database)
    : ReportCatalogRepository<ReportDefinition>(database.GetCollection<ReportDefinition>(CollectionName), "ux_platform_report_code")
{
    public const string CollectionName = "platform_reports";
}

public sealed class ReportTemplateRepository(IMongoDatabase database)
    : ReportCatalogRepository<ReportTemplate>(database.GetCollection<ReportTemplate>(CollectionName), "ux_platform_report_template_code")
{
    public const string CollectionName = "platform_report_templates";

    public Task CountUseAsync(string id, CancellationToken cancellationToken = default) =>
        Collection.UpdateOneAsync(F.Eq(x => x.Id, id), Builders<ReportTemplate>.Update.Inc(x => x.UseCount, 1), cancellationToken: cancellationToken);
}
