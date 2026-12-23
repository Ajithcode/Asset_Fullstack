using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.ChecklistEngine.ReusableAcrossModules;

public sealed class ChecklistBindingRepository(IMongoDatabase database)
    : MongoRepository<ChecklistBinding>(database.GetCollection<ChecklistBinding>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_checklist_bindings";

    private static FilterDefinitionBuilder<ChecklistBinding> F => Builders<ChecklistBinding>.Filter;

    public static FilterDefinition<ChecklistBinding> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & (F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null));
    }

    public async Task<IReadOnlyList<ChecklistBinding>> SearchAsync(
        string? clientId, string? module, string? context, string? templateCode, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(module)) query &= F.Regex(x => x.Module, MongoText.Exactly(module));
        if (!string.IsNullOrWhiteSpace(context)) query &= F.Regex(x => x.Context, MongoText.Exactly(context));
        if (!string.IsNullOrWhiteSpace(templateCode)) query &= F.Regex(x => x.TemplateCode, MongoText.Exactly(templateCode));
        return await Find(query).SortBy(x => x.Module).ThenBy(x => x.Context).ThenBy(x => x.AssetCategory).ToListAsync(cancellationToken);
    }

    public async Task<ChecklistBinding?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>
    /// The link that applies to a module's process point and asset category: the client's own before a shared one, and
    /// a link for the category before a link for every category.
    /// </summary>
    public async Task<ChecklistBinding?> ResolveAsync(
        string module, string context, string? assetCategory, string? clientId, CancellationToken cancellationToken = default)
    {
        var candidates = await Find(Visible(clientId) & F.Eq(x => x.Active, true)
                                    & F.Regex(x => x.Module, MongoText.Exactly(module)) & F.Regex(x => x.Context, MongoText.Exactly(context)))
            .ToListAsync(cancellationToken);
        return candidates
            .Where(b => string.IsNullOrWhiteSpace(b.AssetCategory)
                        || (assetCategory is not null && b.AssetCategory.Equals(assetCategory.Trim(), StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(b => !string.IsNullOrWhiteSpace(b.AssetCategory))
            .ThenByDescending(b => b.ClientId is not null)
            .FirstOrDefault();
    }

    /// <summary>Another link (not <paramref name="exceptId"/>) for the same module, process point and category.</summary>
    public async Task<bool> DuplicateAsync(ChecklistBinding binding, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, binding.ClientId)
                    & F.Regex(x => x.Module, MongoText.Exactly(binding.Module)) & F.Regex(x => x.Context, MongoText.Exactly(binding.Context))
                    & (string.IsNullOrWhiteSpace(binding.AssetCategory)
                        ? F.Eq(x => x.AssetCategory, null)
                        : F.Regex(x => x.AssetCategory, MongoText.Exactly(binding.AssetCategory)));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    public async Task<long> CountForTemplateAsync(string templateId, CancellationToken cancellationToken = default) =>
        await Collection.CountDocumentsAsync(F.Eq(x => x.TemplateId, templateId) & F.Eq(x => x.IsDeleted, false), cancellationToken: cancellationToken);

    /// <summary>Active links per template id (the "In Use (Assignments)" figures).</summary>
    public async Task<Dictionary<string, int>> ActiveCountsByTemplateAsync(string? clientId, CancellationToken cancellationToken = default) =>
        (await Find(Visible(clientId) & F.Eq(x => x.Active, true)).Project(x => x.TemplateId).ToListAsync(cancellationToken))
        .GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<ChecklistBinding>(
                Builders<ChecklistBinding>.IndexKeys.Ascending(x => x.Module).Ascending(x => x.Context).Ascending(x => x.AssetCategory),
                new CreateIndexOptions { Name = "ix_platform_checklist_binding_lookup" }),
            cancellationToken: cancellationToken);
}

/// <param name="ParticipantKeys">Only checklists these lower-case keys may fill in (the caller's own list).</param>
public sealed record ChecklistRunQuery(
    string? ClientId,
    string? Status = null,
    string? Result = null,
    string? TemplateCode = null,
    string? SourceModule = null,
    string? Context = null,
    string? SourceId = null,
    string? AssetId = null,
    string? Search = null,
    bool PendingFollowUpsOnly = false,
    IReadOnlyCollection<string>? ParticipantKeys = null,
    int Limit = 200);

/// <summary>Checklists of one template started in one month (UTC) for one module.</summary>
public sealed record ChecklistRunCount(string TemplateId, string? Module, int Year, int Month, int Count);

public sealed record ChecklistRunDue(string? Module, string? Context, string? AssetCategory, DateTime DueAt);

public sealed class ChecklistRunRepository(IMongoDatabase database)
    : MongoRepository<ChecklistRun>(database.GetCollection<ChecklistRun>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_checklist_runs";

    private static FilterDefinitionBuilder<ChecklistRun> F => Builders<ChecklistRun>.Filter;

    public static FilterDefinition<ChecklistRun> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<ChecklistRun?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<ChecklistRun?> FindOpenAsync(
        string? clientId, string sourceModule, string sourceId, string templateCode, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.ClientId, clientId) & F.Eq(x => x.Status, ChecklistRunStatus.InProgress) & F.Eq(x => x.SourceModule, sourceModule)
                   & F.Eq(x => x.SourceId, sourceId) & F.Eq(x => x.TemplateCode, templateCode))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<ChecklistRun>> SearchAsync(ChecklistRunQuery query, CancellationToken cancellationToken = default)
    {
        var filter = Visible(query.ClientId);
        if (!string.IsNullOrWhiteSpace(query.Status)) filter &= F.Regex(x => x.Status, MongoText.Exactly(query.Status));
        if (!string.IsNullOrWhiteSpace(query.Result)) filter &= F.Regex(x => x.Result, MongoText.Exactly(query.Result));
        if (!string.IsNullOrWhiteSpace(query.TemplateCode)) filter &= F.Regex(x => x.TemplateCode, MongoText.Exactly(query.TemplateCode));
        if (!string.IsNullOrWhiteSpace(query.SourceModule)) filter &= F.Regex(x => x.SourceModule, MongoText.Exactly(query.SourceModule));
        if (!string.IsNullOrWhiteSpace(query.Context)) filter &= F.Regex(x => x.Context, MongoText.Exactly(query.Context));
        if (!string.IsNullOrWhiteSpace(query.SourceId)) filter &= F.Eq(x => x.SourceId, query.SourceId.Trim());
        if (!string.IsNullOrWhiteSpace(query.AssetId)) filter &= F.Eq(x => x.AssetId, query.AssetId.Trim());
        if (query.PendingFollowUpsOnly) filter &= F.ElemMatch(x => x.FollowUps, f => f.Status == ChecklistFollowUpStatus.Pending);
        if (query.ParticipantKeys is not null) filter &= F.AnyIn(x => x.ParticipantKeys, query.ParticipantKeys);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = MongoText.Containing(query.Search);
            filter &= F.Regex(x => x.Number, pattern) | F.Regex(x => x.Title, pattern) | F.Regex(x => x.SourceNumber, pattern)
                      | F.Regex(x => x.AssetCode, pattern) | F.Regex(x => x.TemplateName, pattern);
        }

        return await Find(filter).SortByDescending(x => x.StartedAt).Limit(Math.Clamp(query.Limit, 1, 1000)).ToListAsync(cancellationToken);
    }

    /// <summary>Saves the checklist only if nobody saved it since it was read.</summary>
    public async Task<bool> ReplaceIfRevisionAsync(ChecklistRun run, long expectedRevision, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.Id, run.Id) & F.Eq(x => x.Revision, expectedRevision);
        var result = Session is { } session
            ? await Collection.ReplaceOneAsync(session, filter, run, cancellationToken: cancellationToken)
            : await Collection.ReplaceOneAsync(filter, run, cancellationToken: cancellationToken);
        return result.MatchedCount == 1;
    }

    public async Task<long> CountOpenForTemplateAsync(string templateId, CancellationToken cancellationToken = default) =>
        await Collection.CountDocumentsAsync(F.Eq(x => x.TemplateId, templateId) & F.Eq(x => x.Status, ChecklistRunStatus.InProgress) & F.Eq(x => x.IsDeleted, false),
            cancellationToken: cancellationToken);

    /// <summary>Checklists per template, module and month, without the cancelled ones.</summary>
    public async Task<IReadOnlyList<ChecklistRunCount>> CountByModuleAndMonthAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var groups = await Collection.Aggregate()
            .Match(Visible(clientId) & F.Ne(x => x.Status, ChecklistRunStatus.Cancelled))
            .Group(x => new { x.TemplateId, x.SourceModule, x.StartedAt.Year, x.StartedAt.Month }, g => new { g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);
        return groups.Select(g => new ChecklistRunCount(g.Key.TemplateId, g.Key.SourceModule, g.Key.Year, g.Key.Month, g.Count)).ToList();
    }

    /// <summary>Where and when the template's checklists in progress are due (those with a due date).</summary>
    public async Task<IReadOnlyList<ChecklistRunDue>> OpenDueAsync(string templateId, string? clientId, CancellationToken cancellationToken = default) =>
        (await Find(Visible(clientId) & F.Eq(x => x.TemplateId, templateId) & F.Eq(x => x.Status, ChecklistRunStatus.InProgress) & F.Ne(x => x.DueAt, null))
            .Project(x => new { x.SourceModule, x.Context, x.AssetCategory, x.DueAt }).ToListAsync(cancellationToken))
        .Select(x => new ChecklistRunDue(x.SourceModule, x.Context, x.AssetCategory, x.DueAt!.Value)).ToList();

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            // One open checklist per record and template: starting again returns the open one.
            new CreateIndexModel<ChecklistRun>(
                Builders<ChecklistRun>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.SourceModule).Ascending(x => x.SourceId).Ascending(x => x.TemplateCode),
                new CreateIndexOptions<ChecklistRun>
                {
                    Name = "ux_platform_checklist_run_open_source",
                    Unique = true,
                    PartialFilterExpression = new BsonDocument
                    {
                        { "status", ChecklistRunStatus.InProgress },
                        { "source_id", new BsonDocument("$type", "string") }
                    }
                }),
            new CreateIndexModel<ChecklistRun>(
                Builders<ChecklistRun>.IndexKeys.Ascending(x => x.ParticipantKeys).Ascending(x => x.Status),
                new CreateIndexOptions { Name = "ix_platform_checklist_run_participant" }),
            new CreateIndexModel<ChecklistRun>(
                Builders<ChecklistRun>.IndexKeys.Ascending(x => x.SourceModule).Ascending(x => x.SourceId),
                new CreateIndexOptions { Name = "ix_platform_checklist_run_source" }),
            new CreateIndexModel<ChecklistRun>(
                Builders<ChecklistRun>.IndexKeys.Ascending(x => x.AssetId).Descending(x => x.StartedAt),
                new CreateIndexOptions { Name = "ix_platform_checklist_run_asset" }),
            new CreateIndexModel<ChecklistRun>(
                Builders<ChecklistRun>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Status).Descending(x => x.StartedAt),
                new CreateIndexOptions { Name = "ix_platform_checklist_run_status" })
        ], cancellationToken);
}
