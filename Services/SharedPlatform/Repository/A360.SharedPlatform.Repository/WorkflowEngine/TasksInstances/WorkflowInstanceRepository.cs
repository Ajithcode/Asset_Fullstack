using A360.Repository.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.WorkflowEngine.TasksInstances;

/// <param name="StartedByKeys">With <paramref name="InstanceIds"/>: only runs started by one of these lower-case keys or with one of these ids.</param>
/// <param name="StartedByKeys">With <paramref name="InstanceIds"/>: runs started by one of these keys OR with one of those ids.</param>
/// <param name="WorkflowType">Approval Workflow also matches runs from before the type existed.</param>
/// <param name="OnlyInstanceIds">Only these runs (ANDed with everything else).</param>
/// <param name="SentBack">Only runs that do (or don't) wait for the requester's changes.</param>
/// <param name="ArchivedBefore">Leave out runs that finished before this.</param>
/// <param name="CompletedFrom">Finished at or after (with <paramref name="CompletedTo"/>: before).</param>
public sealed record WorkflowInstanceQuery(
    string? ClientId,
    string? Status = null,
    string? DefinitionCode = null,
    string? SourceModule = null,
    string? RecordType = null,
    string? SourceId = null,
    string? Search = null,
    IReadOnlyCollection<string>? StartedByKeys = null,
    IReadOnlyCollection<string>? InstanceIds = null,
    int Limit = 200,
    string? WorkflowType = null,
    string? Priority = null,
    IReadOnlyCollection<string>? OnlyInstanceIds = null,
    DateTime? CompletedFrom = null,
    DateTime? CompletedTo = null,
    bool? SentBack = null,
    DateTime? ArchivedBefore = null);

public sealed class WorkflowInstanceRepository(IMongoDatabase database)
    : MongoRepository<WorkflowInstance>(database.GetCollection<WorkflowInstance>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_workflow_instances";

    private static FilterDefinitionBuilder<WorkflowInstance> F => Builders<WorkflowInstance>.Filter;

    public static FilterDefinition<WorkflowInstance> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<WorkflowInstance?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<WorkflowInstance?> FindRunningBySourceAsync(
        string? clientId, string sourceModule, string? recordType, string sourceId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.ClientId, clientId) & F.Eq(x => x.Status, WorkflowInstanceStatus.Running)
                   & F.Eq(x => x.SourceModule, sourceModule) & F.Eq(x => x.RecordType, recordType) & F.Eq(x => x.SourceId, sourceId))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<WorkflowInstance>> SearchAsync(WorkflowInstanceQuery query, CancellationToken cancellationToken = default) =>
        await Find(Filter(query)).SortByDescending(x => x.StartedAt).Limit(Math.Clamp(query.Limit, 1, 1000)).ToListAsync(cancellationToken);

    public Task<long> CountAsync(WorkflowInstanceQuery query, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(Filter(query), cancellationToken: cancellationToken);

    private static FilterDefinition<WorkflowInstance> Filter(WorkflowInstanceQuery query)
    {
        var filter = Visible(query.ClientId);
        if (!string.IsNullOrWhiteSpace(query.WorkflowType))
        {
            var type = F.Regex(x => x.WorkflowType, WorkflowDefinitionRepository.Exactly(query.WorkflowType));
            filter &= query.WorkflowType.Trim().Equals(WorkflowTypes.Approval, StringComparison.OrdinalIgnoreCase) ? type | F.Eq(x => x.WorkflowType, null) : type;
        }

        if (!string.IsNullOrWhiteSpace(query.Priority)) filter &= F.Regex(x => x.Priority, WorkflowDefinitionRepository.Exactly(query.Priority));
        if (query.OnlyInstanceIds is not null) filter &= F.In(x => x.Id, query.OnlyInstanceIds);
        if (query.CompletedFrom is { } from) filter &= F.Gte(x => x.CompletedAt, from);
        if (query.CompletedTo is { } to) filter &= F.Lt(x => x.CompletedAt, to);
        if (query.SentBack is { } sentBack) filter &= sentBack ? F.Eq(x => x.SentBack, true) : F.Ne(x => x.SentBack, true);
        if (query.ArchivedBefore is { } archived) filter &= F.Eq(x => x.CompletedAt, null) | F.Gte(x => x.CompletedAt, archived);
        if (!string.IsNullOrWhiteSpace(query.Status)) filter &= F.Regex(x => x.Status, WorkflowDefinitionRepository.Exactly(query.Status));
        if (!string.IsNullOrWhiteSpace(query.DefinitionCode)) filter &= F.Regex(x => x.DefinitionCode, WorkflowDefinitionRepository.Exactly(query.DefinitionCode));
        if (!string.IsNullOrWhiteSpace(query.SourceModule)) filter &= F.Regex(x => x.SourceModule, WorkflowDefinitionRepository.Exactly(query.SourceModule));
        if (!string.IsNullOrWhiteSpace(query.RecordType)) filter &= F.Regex(x => x.RecordType, WorkflowDefinitionRepository.Exactly(query.RecordType));
        if (!string.IsNullOrWhiteSpace(query.SourceId)) filter &= F.Eq(x => x.SourceId, query.SourceId.Trim());
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = new BsonRegularExpression(System.Text.RegularExpressions.Regex.Escape(query.Search.Trim()), "i");
            filter &= F.Regex(x => x.Number, pattern) | F.Regex(x => x.Title, pattern) | F.Regex(x => x.SourceNumber, pattern)
                      | F.Regex(x => x.WorkflowName, pattern);
        }

        if (query.StartedByKeys is not null || query.InstanceIds is not null)
        {
            var mine = F.In("started_by_keys", query.StartedByKeys ?? []);
            filter &= query.InstanceIds is { Count: > 0 } ids ? mine | F.In(x => x.Id, ids) : mine;
        }

        return filter;
    }

    /// <summary>Saves the run only if nobody changed it since it was read (its revision is still <paramref name="expectedRevision"/>).</summary>
    public async Task<bool> ReplaceIfRevisionAsync(WorkflowInstance instance, long expectedRevision, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.Id, instance.Id) & F.Eq(x => x.Revision, expectedRevision);
        var result = Session is { } session
            ? await Collection.ReplaceOneAsync(session, filter, instance, cancellationToken: cancellationToken)
            : await Collection.ReplaceOneAsync(filter, instance, cancellationToken: cancellationToken);
        return result.MatchedCount == 1;
    }

    /// <summary>
    /// Adds a comment or file (or takes a file off) without touching the rest. The revision goes up, so a decision made
    /// from an older copy is refused instead of undoing this.
    /// </summary>
    public async Task<bool> ChangeNotesAsync(
        string id, UpdateDefinition<WorkflowInstance> change, CancellationToken cancellationToken = default) =>
        (await Collection.UpdateOneAsync(F.Eq(x => x.Id, id) & F.Eq(x => x.IsDeleted, false), change.Inc(x => x.Revision, 1), cancellationToken: cancellationToken))
        .MatchedCount == 1;

    /// <summary>Runs whose Timer step is over.</summary>
    public async Task<IReadOnlyList<string>> DueToResumeAsync(DateTime now, int limit, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.Status, WorkflowInstanceStatus.Running) & F.Eq(x => x.IsDeleted, false) & F.Lte(x => x.ResumeAt, now))
            .SortBy(x => x.ResumeAt).Limit(limit).Project(x => x.Id).ToListAsync(cancellationToken);

    /// <summary>How many runs each workflow has had (definition id → runs).</summary>
    public async Task<Dictionary<string, long>> CountByDefinitionAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var groups = await Collection.Aggregate().Match(Visible(clientId))
            .Group(new BsonDocument { { "_id", "$definition_id" }, { "runs", new BsonDocument("$sum", 1L) } }).ToListAsync(cancellationToken);
        return groups.Where(g => g["_id"].IsString || g["_id"].IsObjectId).ToDictionary(g => g["_id"].ToString()!, g => g["runs"].ToInt64());
    }

    public async Task<long> CountRunningAsync(string definitionId, CancellationToken cancellationToken = default) =>
        await Collection.CountDocumentsAsync(
            F.Eq(x => x.DefinitionId, definitionId) & F.Eq(x => x.Status, WorkflowInstanceStatus.Running) & F.Eq(x => x.IsDeleted, false),
            cancellationToken: cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            // One running run per record: a second start for the same record gets the running one.
            new CreateIndexModel<WorkflowInstance>(
                Builders<WorkflowInstance>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.SourceModule)
                    .Ascending(x => x.RecordType).Ascending(x => x.SourceId),
                new CreateIndexOptions<WorkflowInstance>
                {
                    Name = "ux_platform_workflow_instance_running_source",
                    Unique = true,
                    PartialFilterExpression = new BsonDocument
                    {
                        { "status", WorkflowInstanceStatus.Running },
                        { "source_id", new BsonDocument("$type", "string") }
                    }
                }),
            new CreateIndexModel<WorkflowInstance>(
                Builders<WorkflowInstance>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Status).Descending(x => x.StartedAt),
                new CreateIndexOptions { Name = "ix_platform_workflow_instance_status" }),
            new CreateIndexModel<WorkflowInstance>(
                Builders<WorkflowInstance>.IndexKeys.Ascending(x => x.StartedByKeys),
                new CreateIndexOptions { Name = "ix_platform_workflow_instance_started_by" }),
            new CreateIndexModel<WorkflowInstance>(
                Builders<WorkflowInstance>.IndexKeys.Ascending(x => x.DefinitionId).Ascending(x => x.Status),
                new CreateIndexOptions { Name = "ix_platform_workflow_instance_definition" }),
            new CreateIndexModel<WorkflowInstance>(
                Builders<WorkflowInstance>.IndexKeys.Ascending(x => x.Number),
                new CreateIndexOptions { Name = "ix_platform_workflow_instance_number" }),
            new CreateIndexModel<WorkflowInstance>(
                Builders<WorkflowInstance>.IndexKeys.Ascending(x => x.Status).Ascending(x => x.ResumeAt),
                new CreateIndexOptions { Name = "ix_platform_workflow_instance_resume" })
        ], cancellationToken);
}
