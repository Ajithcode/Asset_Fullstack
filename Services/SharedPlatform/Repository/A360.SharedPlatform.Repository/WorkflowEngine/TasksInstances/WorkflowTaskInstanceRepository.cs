using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.WorkflowEngine.TasksInstances;

/// <param name="Status">A stored status, or "Overdue" (open and past the SLA due time).</param>
/// <param name="Workflow">Workflow id, code or name.</param>
/// <param name="ArchivedBefore">Leave out tasks that finished before this.</param>
/// <param name="AssigneeKeys">Only tasks assigned to one of these lower-case keys ("my tasks").</param>
public sealed record WorkflowTaskInstanceQuery(
    string? ClientId,
    DateTime Now,
    string? Module = null,
    string? Workflow = null,
    string? Status = null,
    string? Priority = null,
    string? Assignee = null,
    IReadOnlyCollection<string>? AssigneeKeys = null,
    string? Search = null,
    int Skip = 0,
    int Limit = 50,
    DateTime? ArchivedBefore = null);

public sealed record WorkflowTaskInstanceCounts(long Total, long Pending, long InProgress, long Completed, long Cancelled, long Overdue);

public sealed class WorkflowTaskInstanceRepository(IMongoDatabase database)
    : MongoRepository<WorkflowTaskInstance>(database.GetCollection<WorkflowTaskInstance>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_workflow_task_instances";

    private static FilterDefinitionBuilder<WorkflowTaskInstance> F => Builders<WorkflowTaskInstance>.Filter;

    private static readonly string[] OpenStatuses = [WorkflowTaskInstanceStatus.Pending, WorkflowTaskInstanceStatus.InProgress];

    public static FilterDefinition<WorkflowTaskInstance> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    private static FilterDefinition<WorkflowTaskInstance> Overdue(DateTime now) => F.In(x => x.Status, OpenStatuses) & F.Lt(x => x.SlaDueAt, now);

    public async Task<WorkflowTaskInstance?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    private static FilterDefinition<WorkflowTaskInstance> Filter(WorkflowTaskInstanceQuery query)
    {
        var filter = Visible(query.ClientId);
        if (!string.IsNullOrWhiteSpace(query.Module)) filter &= F.Regex(x => x.Module, MongoText.Exactly(query.Module));
        if (!string.IsNullOrWhiteSpace(query.Workflow))
        {
            var workflow = query.Workflow.Trim();
            filter &= F.Eq(x => x.WorkflowId, workflow) | F.Regex(x => x.WorkflowCode, MongoText.Exactly(workflow)) | F.Regex(x => x.WorkflowName, MongoText.Exactly(workflow));
        }

        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            filter &= query.Status.Trim().Equals(WorkflowTaskInstanceStatus.Overdue, StringComparison.OrdinalIgnoreCase)
                ? Overdue(query.Now)
                : F.Regex(x => x.Status, MongoText.Exactly(query.Status));
        }

        if (!string.IsNullOrWhiteSpace(query.Priority)) filter &= F.Regex(x => x.Priority, MongoText.Exactly(query.Priority));
        if (!string.IsNullOrWhiteSpace(query.Assignee)) filter &= F.Eq(x => x.AssigneeKey, query.Assignee.Trim().ToLowerInvariant());
        if (query.AssigneeKeys is not null) filter &= F.In(x => x.AssigneeKey, query.AssigneeKeys);
        if (query.ArchivedBefore is { } archived) filter &= F.Eq(x => x.CompletedAt, null) | F.Gte(x => x.CompletedAt, archived);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = MongoText.Containing(query.Search);
            filter &= F.Regex(x => x.Number, pattern) | F.Regex(x => x.WorkflowName, pattern) | F.Regex(x => x.TaskName, pattern)
                      | F.Regex(x => x.RelatedCode, pattern) | F.Regex(x => x.RelatedName, pattern) | F.Regex(x => x.AssigneeName, pattern)
                      | F.Regex(x => x.Assignee, pattern);
        }

        return filter;
    }

    /// <summary>A page of tasks, newest first, and how many match in all.</summary>
    public async Task<(IReadOnlyList<WorkflowTaskInstance> Items, long Total)> SearchAsync(WorkflowTaskInstanceQuery query, CancellationToken cancellationToken = default)
    {
        var filter = Filter(query);
        var total = await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);
        var items = await Find(filter).SortByDescending(x => x.CreatedAt).ThenByDescending(x => x.Number)
            .Skip(Math.Max(0, query.Skip)).Limit(Math.Clamp(query.Limit, 1, 1000)).ToListAsync(cancellationToken);
        return (items, total);
    }

    /// <summary>The cards above the list: total, by status, and overdue (open past SLA), for the same filters.</summary>
    public async Task<WorkflowTaskInstanceCounts> CountsAsync(WorkflowTaskInstanceQuery query, CancellationToken cancellationToken = default)
    {
        var filter = Filter(query with { Status = null });
        Task<long> Count(FilterDefinition<WorkflowTaskInstance> extra) => Collection.CountDocumentsAsync(filter & extra, cancellationToken: cancellationToken);
        var counts = await Task.WhenAll(
            Count(F.Empty),
            Count(F.Eq(x => x.Status, WorkflowTaskInstanceStatus.Pending)),
            Count(F.Eq(x => x.Status, WorkflowTaskInstanceStatus.InProgress)),
            Count(F.Eq(x => x.Status, WorkflowTaskInstanceStatus.Completed)),
            Count(F.Eq(x => x.Status, WorkflowTaskInstanceStatus.Cancelled)),
            Count(Overdue(query.Now)));
        return new WorkflowTaskInstanceCounts(counts[0], counts[1], counts[2], counts[3], counts[4], counts[5]);
    }

    /// <summary>Adds a comment or file (or takes a file off) without touching the rest; the revision goes up.</summary>
    public async Task<bool> ChangeNotesAsync(string id, UpdateDefinition<WorkflowTaskInstance> change, CancellationToken cancellationToken = default) =>
        (await Collection.UpdateOneAsync(F.Eq(x => x.Id, id) & F.Eq(x => x.IsDeleted, false), change.Inc(x => x.Revision, 1), cancellationToken: cancellationToken))
        .MatchedCount == 1;

    /// <summary>Saves the task only if nobody saved it since it was read.</summary>
    public async Task<bool> ReplaceIfRevisionAsync(WorkflowTaskInstance task, long expectedRevision, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.Id, task.Id) & F.Eq(x => x.Revision, expectedRevision);
        var result = Session is { } session
            ? await Collection.ReplaceOneAsync(session, filter, task, cancellationToken: cancellationToken)
            : await Collection.ReplaceOneAsync(filter, task, cancellationToken: cancellationToken);
        return result.MatchedCount == 1;
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<WorkflowTaskInstance>(
                Builders<WorkflowTaskInstance>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Number),
                new CreateIndexOptions { Name = "ux_platform_workflow_task_instance_number", Unique = true }),
            new CreateIndexModel<WorkflowTaskInstance>(
                Builders<WorkflowTaskInstance>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.CreatedAt),
                new CreateIndexOptions { Name = "ix_platform_workflow_task_instance_recent" }),
            new CreateIndexModel<WorkflowTaskInstance>(
                Builders<WorkflowTaskInstance>.IndexKeys.Ascending(x => x.AssigneeKey).Ascending(x => x.Status),
                new CreateIndexOptions { Name = "ix_platform_workflow_task_instance_assignee" }),
            new CreateIndexModel<WorkflowTaskInstance>(
                Builders<WorkflowTaskInstance>.IndexKeys.Ascending(x => x.Status).Ascending(x => x.SlaDueAt),
                new CreateIndexOptions { Name = "ix_platform_workflow_task_instance_sla" })
        ], cancellationToken);
}
