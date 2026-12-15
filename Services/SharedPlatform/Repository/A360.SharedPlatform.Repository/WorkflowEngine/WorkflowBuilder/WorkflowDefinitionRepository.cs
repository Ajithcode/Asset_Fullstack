using System.Text.RegularExpressions;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.WorkflowEngine.WorkflowBuilder;

public sealed class WorkflowDefinitionRepository(IMongoDatabase database)
    : MongoRepository<WorkflowDefinition>(database.GetCollection<WorkflowDefinition>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_workflow_definitions";

    private static FilterDefinitionBuilder<WorkflowDefinition> F => Builders<WorkflowDefinition>.Filter;

    /// <summary>Not deleted, and the client's own or shared (no client) when a client is given.</summary>
    public static FilterDefinition<WorkflowDefinition> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & (F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null));
    }

    public async Task<IReadOnlyList<WorkflowDefinition>> SearchAsync(
        string? clientId, string? module, string? status, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(module))
        {
            query &= F.Regex(x => x.Module, Exactly(module));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query &= F.Regex(x => x.Status, Exactly(status));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = new MongoDB.Bson.BsonRegularExpression(Regex.Escape(search.Trim()), "i");
            query &= F.Regex(x => x.Name, pattern) | F.Regex(x => x.Code, pattern) | F.Regex(x => x.Description, pattern);
        }

        return await Find(query).SortBy(x => x.Name).Limit(500).ToListAsync(cancellationToken);
    }

    public async Task<WorkflowDefinition?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<WorkflowDefinition?> GetByCodeAsync(string code, string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId) & F.Regex(x => x.Code, Exactly(code)))
            .SortByDescending(x => x.ClientId).FirstOrDefaultAsync(cancellationToken);

    /// <summary>The published workflow a module event starts (the client's own before a shared one).</summary>
    public async Task<WorkflowDefinition?> FindByTriggerAsync(
        string module, string triggerEvent, string? recordType, string? clientId, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId) & F.Eq(x => x.Status, WorkflowDefinitionStatus.Published)
            & F.Regex(x => x.Module, Exactly(module)) & F.Regex(x => x.TriggerEvent, Exactly(triggerEvent));
        var matches = await Find(query).ToListAsync(cancellationToken);
        return matches
            .Where(d => string.IsNullOrWhiteSpace(recordType) || string.IsNullOrWhiteSpace(d.RecordType)
                        || d.RecordType.Equals(recordType.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(d => d.ClientId is not null)
            .ThenByDescending(d => !string.IsNullOrWhiteSpace(d.RecordType))
            .ThenByDescending(d => d.PublishedAt)
            .FirstOrDefault();
    }

    public async Task<bool> CodeTakenAsync(string code, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Code, Exactly(code));
        if (exceptId is not null)
        {
            query &= F.Ne(x => x.Id, exceptId);
        }

        return await Find(query).AnyAsync(cancellationToken);
    }

    /// <summary>
    /// Codes of the workflows whose SLA counts in working calendar <paramref name="calendarCode"/>: in the draft, or in
    /// the live version (<paramref name="liveVersions"/>: definition id → version number that uses it).
    /// </summary>
    public async Task<IReadOnlyList<string>> CodesUsingCalendarAsync(
        string calendarCode, IReadOnlyCollection<(string DefinitionId, int Version)> liveVersions, CancellationToken cancellationToken = default)
    {
        var inDraft = F.Regex("draft.steps.sla_calendar_code", Exactly(calendarCode));
        var ids = liveVersions.Select(v => v.DefinitionId).Distinct().ToList();
        var found = await Find(F.Eq(x => x.IsDeleted, false) & (inDraft | F.In(x => x.Id, ids))).ToListAsync(cancellationToken);
        return found
            .Where(d => d.Draft.Steps.Any(s => string.Equals(s.SlaCalendarCode?.Trim(), calendarCode.Trim(), StringComparison.OrdinalIgnoreCase))
                        || liveVersions.Contains((d.Id, d.PublishedVersion ?? -1)))
            .Select(d => d.Code)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order()
            .ToList();
    }

    public static MongoDB.Bson.BsonRegularExpression Exactly(string value) => new($"^{Regex.Escape(value.Trim())}$", "i");

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<WorkflowDefinition>(
                Builders<WorkflowDefinition>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
                new CreateIndexOptions<WorkflowDefinition>
                {
                    Name = "ux_platform_workflow_definition_code",
                    Unique = true,
                    PartialFilterExpression = F.Eq(x => x.IsDeleted, false)
                }),
            new CreateIndexModel<WorkflowDefinition>(
                Builders<WorkflowDefinition>.IndexKeys.Ascending(x => x.Module).Ascending(x => x.TriggerEvent).Ascending(x => x.Status),
                new CreateIndexOptions { Name = "ix_platform_workflow_definition_trigger" })
        ], cancellationToken);
}

public sealed class WorkflowVersionRepository(IMongoDatabase database)
    : MongoRepository<WorkflowVersion>(database.GetCollection<WorkflowVersion>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_workflow_versions";

    public async Task<WorkflowVersion?> GetAsync(string definitionId, int version, CancellationToken cancellationToken = default) =>
        await Find(x => x.DefinitionId == definitionId && x.Version == version).FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<WorkflowVersion>> ListAsync(string definitionId, CancellationToken cancellationToken = default) =>
        await Find(x => x.DefinitionId == definitionId).SortByDescending(x => x.Version).ToListAsync(cancellationToken);

    /// <summary>The versions whose SLA counts in working calendar <paramref name="calendarCode"/>.</summary>
    public async Task<IReadOnlyList<(string DefinitionId, int Version)>> UsingCalendarAsync(string calendarCode, CancellationToken cancellationToken = default) =>
        (await Find(Builders<WorkflowVersion>.Filter.Regex("graph.steps.sla_calendar_code", WorkflowDefinitionRepository.Exactly(calendarCode)))
            .Project(x => new { x.DefinitionId, x.Version })
            .ToListAsync(cancellationToken))
        .Select(v => (v.DefinitionId, v.Version))
        .ToList();

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<WorkflowVersion>(
                Builders<WorkflowVersion>.IndexKeys.Ascending(x => x.DefinitionId).Ascending(x => x.Version),
                new CreateIndexOptions { Name = "ux_platform_workflow_version", Unique = true }),
            cancellationToken: cancellationToken);
}
