using A360.Repository.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.WorkflowEngine.TasksInstances;

/// <param name="StartedByKeys">With <paramref name="InstanceIds"/>: only runs started by one of these lower-case keys or with one of these ids.</param>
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
    int Limit = 200);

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

    public async Task<IReadOnlyList<WorkflowInstance>> SearchAsync(WorkflowInstanceQuery query, CancellationToken cancellationToken = default)
    {
        var filter = Visible(query.ClientId);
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

        return await Find(filter).SortByDescending(x => x.StartedAt).Limit(Math.Clamp(query.Limit, 1, 1000)).ToListAsync(cancellationToken);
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
                new CreateIndexOptions { Name = "ix_platform_workflow_instance_number" })
        ], cancellationToken);
}
