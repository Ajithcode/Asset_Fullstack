using A360.Repository.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.WorkflowEngine.Approvals;

/// <param name="AssigneeKeys">Only tasks assigned to one of these "user:" / "role:" keys (the caller's own list).</param>
public sealed record WorkflowTaskQuery(
    string? ClientId,
    string? Status = null,
    string? Kind = null,
    string? SlaState = null,
    string? DefinitionCode = null,
    string? InstanceId = null,
    string? Search = null,
    IReadOnlyCollection<string>? AssigneeKeys = null,
    int Limit = 200);

public sealed record WorkflowSlaCounts(long Open, long OnTrack, long AtRisk, long Breached, long NoSla, long CompletedWithSla, long CompletedOnTime);

public sealed class WorkflowTaskRepository(IMongoDatabase database)
    : MongoRepository<WorkflowTask>(database.GetCollection<WorkflowTask>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_workflow_tasks";

    private static FilterDefinitionBuilder<WorkflowTask> F => Builders<WorkflowTask>.Filter;

    private static FilterDefinition<WorkflowTask> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<WorkflowTask?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<IReadOnlyList<WorkflowTask>> ForInstanceAsync(string instanceId, CancellationToken cancellationToken = default) =>
        await Find(x => x.InstanceId == instanceId).SortBy(x => x.AssignedAt).ThenBy(x => x.Slot).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<WorkflowTask>> OpenForActivationAsync(string instanceId, int activation, CancellationToken cancellationToken = default) =>
        await Find(x => x.InstanceId == instanceId && x.Activation == activation && x.Status == WorkflowTaskStatus.Open)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<WorkflowTask>> OpenForInstancesAsync(IReadOnlyCollection<string> instanceIds, CancellationToken cancellationToken = default) =>
        instanceIds.Count == 0
            ? []
            : await Find(F.In(x => x.InstanceId, instanceIds) & F.Eq(x => x.Status, WorkflowTaskStatus.Open)).SortBy(x => x.Slot).ToListAsync(cancellationToken);

    /// <summary>Tasks with a due time finished (or, still open, due) since <paramref name="from"/>: what SLA figures are made of. Newest first.</summary>
    public async Task<IReadOnlyList<WorkflowTask>> WithSlaSinceAsync(string? clientId, DateTime from, DateTime now, int limit, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId) & F.Ne(x => x.DueAt, null)
                   & ((F.Eq(x => x.Status, WorkflowTaskStatus.Completed) & F.Gte(x => x.CompletedAt, from))
                      | F.Eq(x => x.Status, WorkflowTaskStatus.Open)))
            .SortByDescending(x => x.AssignedAt).Limit(limit).ToListAsync(cancellationToken);

    public async Task<bool> SetRemindedAsync(string id, DateTime at, CancellationToken cancellationToken = default) =>
        (await UpdateOneAsync(F.Eq(x => x.Id, id) & F.Eq(x => x.Status, WorkflowTaskStatus.Open) & F.Eq(x => x.RemindedAt, null),
            Builders<WorkflowTask>.Update.Set(x => x.RemindedAt, at), cancellationToken)).ModifiedCount == 1;

    /// <summary>Marks the task's SLA alert as dealt with; false when it already was.</summary>
    public async Task<bool> ResolveAlertAsync(string id, string by, string? note, DateTime at, CancellationToken cancellationToken = default) =>
        (await UpdateOneAsync(F.Eq(x => x.Id, id) & F.Eq(x => x.AlertResolvedAt, null),
            Builders<WorkflowTask>.Update.Set(x => x.AlertResolvedAt, at).Set(x => x.AlertResolvedBy, by).Set(x => x.AlertNote, note)
                .Set(x => x.UpdatedAt, at).Set(x => x.UpdatedBy, by), cancellationToken)).ModifiedCount == 1;

    public async Task<IReadOnlyList<WorkflowTask>> SearchAsync(WorkflowTaskQuery query, CancellationToken cancellationToken = default) =>
        await Find(Filter(query)).SortBy(x => x.DueAt).ThenByDescending(x => x.AssignedAt)
            .Limit(Math.Clamp(query.Limit, 1, 1000)).ToListAsync(cancellationToken);

    /// <summary>The ids of runs where any of these keys has (or had) a task; only tasks of <paramref name="status"/> / <paramref name="kind"/> when given.</summary>
    public async Task<IReadOnlyList<string>> InstanceIdsForAsync(
        IReadOnlyCollection<string> assigneeKeys, string? clientId, CancellationToken cancellationToken = default, string? status = null, string? kind = null)
    {
        var filter = Visible(clientId) & F.AnyIn(x => x.AssigneeKeys, assigneeKeys);
        if (status is not null) filter &= F.Eq(x => x.Status, status);
        if (kind is not null) filter &= F.Eq(x => x.Kind, kind);
        return (await Collection.DistinctAsync(x => x.InstanceId, filter, cancellationToken: cancellationToken).ConfigureAwait(false)).ToList();
    }

    private static FilterDefinition<WorkflowTask> Filter(WorkflowTaskQuery query)
    {
        var filter = Visible(query.ClientId);
        if (!string.IsNullOrWhiteSpace(query.Status)) filter &= F.Regex(x => x.Status, WorkflowDefinitionRepository.Exactly(query.Status));
        if (!string.IsNullOrWhiteSpace(query.Kind)) filter &= F.Regex(x => x.Kind, WorkflowDefinitionRepository.Exactly(query.Kind));
        if (!string.IsNullOrWhiteSpace(query.SlaState)) filter &= F.Regex(x => x.SlaState, WorkflowDefinitionRepository.Exactly(query.SlaState));
        if (!string.IsNullOrWhiteSpace(query.DefinitionCode)) filter &= F.Regex(x => x.DefinitionCode, WorkflowDefinitionRepository.Exactly(query.DefinitionCode));
        if (!string.IsNullOrWhiteSpace(query.InstanceId)) filter &= F.Eq(x => x.InstanceId, query.InstanceId);
        if (query.AssigneeKeys is not null) filter &= F.AnyIn(x => x.AssigneeKeys, query.AssigneeKeys);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = new BsonRegularExpression(System.Text.RegularExpressions.Regex.Escape(query.Search.Trim()), "i");
            filter &= F.Regex(x => x.Number, pattern) | F.Regex(x => x.Title, pattern) | F.Regex(x => x.InstanceNumber, pattern)
                      | F.Regex(x => x.SourceNumber, pattern) | F.Regex(x => x.WorkflowName, pattern);
        }

        return filter;
    }

    /// <summary>Completes the task if it is still open; false when someone else got there first.</summary>
    public async Task<bool> CompleteIfOpenAsync(
        string id, string outcome, string? by, DateTime at, string? remarks, CancellationToken cancellationToken = default)
    {
        var update = Builders<WorkflowTask>.Update
            .Set(x => x.Status, WorkflowTaskStatus.Completed)
            .Set(x => x.Outcome, outcome)
            .Set(x => x.CompletedBy, by)
            .Set(x => x.CompletedAt, at)
            .Set(x => x.Remarks, remarks)
            .Set(x => x.UpdatedBy, by)
            .Set(x => x.UpdatedAt, at);
        return (await UpdateOneAsync(F.Eq(x => x.Id, id) & F.Eq(x => x.Status, WorkflowTaskStatus.Open), update, cancellationToken)).ModifiedCount == 1;
    }

    /// <summary>Cancels the run's open tasks (of one step entry when <paramref name="activation"/> is set).</summary>
    public async Task<long> CancelOpenAsync(string instanceId, int? activation, string reason, string? by, DateTime at, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.InstanceId, instanceId) & F.Eq(x => x.Status, WorkflowTaskStatus.Open);
        if (activation is not null)
        {
            filter &= F.Eq(x => x.Activation, activation.Value);
        }

        var update = Builders<WorkflowTask>.Update
            .Set(x => x.Status, WorkflowTaskStatus.Cancelled)
            .Set(x => x.Remarks, reason)
            .Set(x => x.CompletedAt, at)
            .Set(x => x.UpdatedBy, by)
            .Set(x => x.UpdatedAt, at);
        var result = Session is { } session
            ? await Collection.UpdateManyAsync(session, filter, update, cancellationToken: cancellationToken)
            : await Collection.UpdateManyAsync(filter, update, cancellationToken: cancellationToken);
        return result.ModifiedCount;
    }

    /// <summary>Hands an open task to new assignees; false when it is no longer open.</summary>
    public async Task<bool> ReassignIfOpenAsync(WorkflowTask task, string? by, DateTime at, CancellationToken cancellationToken = default)
    {
        var update = Builders<WorkflowTask>.Update
            .Set(x => x.AssignedUsers, task.AssignedUsers)
            .Set(x => x.AssignedRoles, task.AssignedRoles)
            .Set(x => x.AssigneeKeys, task.AssigneeKeys)
            .Set(x => x.UpdatedBy, by)
            .Set(x => x.UpdatedAt, at);
        return (await UpdateOneAsync(F.Eq(x => x.Id, task.Id) & F.Eq(x => x.Status, WorkflowTaskStatus.Open), update, cancellationToken)).ModifiedCount == 1;
    }

    /// <summary>Open tasks with a due time, soonest first (the SLA scan).</summary>
    public async Task<IReadOnlyList<WorkflowTask>> OpenWithDueTimeAsync(int limit, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.Status, WorkflowTaskStatus.Open) & F.Eq(x => x.IsDeleted, false) & F.Ne(x => x.DueAt, null))
            .SortBy(x => x.DueAt).Limit(limit).ToListAsync(cancellationToken);

    /// <summary>Moves an open task to a new SLA state; false when it changed meanwhile (another scan or a decision).</summary>
    public async Task<bool> SetSlaStateAsync(WorkflowTask task, string state, DateTime? breachedAt, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.Id, task.Id) & F.Eq(x => x.Status, WorkflowTaskStatus.Open) & F.Eq(x => x.SlaState, task.SlaState);
        var update = Builders<WorkflowTask>.Update.Set(x => x.SlaState, state).Set(x => x.BreachedAt, breachedAt);
        return (await UpdateOneAsync(filter, update, cancellationToken)).ModifiedCount == 1;
    }

    /// <summary>
    /// Applies the next escalation level to an open task: only if no other scan applied it first (its level is still
    /// <paramref name="expectedLevel"/>). New assignees are saved when the level reassigns.
    /// </summary>
    public async Task<bool> ApplyEscalationAsync(WorkflowTask task, int expectedLevel, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.Id, task.Id) & F.Eq(x => x.Status, WorkflowTaskStatus.Open) & F.Eq(x => x.EscalationLevel, expectedLevel);
        var update = Builders<WorkflowTask>.Update
            .Set(x => x.EscalationLevel, task.EscalationLevel)
            .Set(x => x.Escalations, task.Escalations)
            .Set(x => x.AssignedUsers, task.AssignedUsers)
            .Set(x => x.AssignedRoles, task.AssignedRoles)
            .Set(x => x.AssigneeKeys, task.AssigneeKeys)
            .Set(x => x.UpdatedAt, task.UpdatedAt)
            .Set(x => x.UpdatedBy, task.UpdatedBy);
        return (await UpdateOneAsync(filter, update, cancellationToken)).ModifiedCount == 1;
    }

    /// <summary>Open tasks by SLA state, and how many tasks with an SLA finished on time (completed between the dates).</summary>
    public async Task<WorkflowSlaCounts> CountSlaAsync(string? clientId, string? definitionCode, DateTime from, DateTime to, CancellationToken cancellationToken = default)
    {
        var scope = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(definitionCode))
        {
            scope &= F.Regex(x => x.DefinitionCode, WorkflowDefinitionRepository.Exactly(definitionCode));
        }

        var open = scope & F.Eq(x => x.Status, WorkflowTaskStatus.Open);
        Task<long> Count(FilterDefinition<WorkflowTask> filter) => Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);

        var completed = scope & F.Eq(x => x.Status, WorkflowTaskStatus.Completed) & F.Ne(x => x.DueAt, null)
                        & F.Gte(x => x.CompletedAt, from) & F.Lte(x => x.CompletedAt, to);
        var onTime = completed & new BsonDocument("$expr", new BsonDocument("$lte", new BsonArray { "$completed_at", "$due_at" }));

        var counts = await Task.WhenAll(
            Count(open),
            Count(open & F.Eq(x => x.SlaState, WorkflowSlaStates.OnTrack)),
            Count(open & F.Eq(x => x.SlaState, WorkflowSlaStates.AtRisk)),
            Count(open & F.Eq(x => x.SlaState, WorkflowSlaStates.Breached)),
            Count(open & F.Eq(x => x.SlaState, WorkflowSlaStates.None)),
            Count(completed),
            Count(onTime));
        return new WorkflowSlaCounts(counts[0], counts[1], counts[2], counts[3], counts[4], counts[5], counts[6]);
    }

    private Task<UpdateResult> UpdateOneAsync(FilterDefinition<WorkflowTask> filter, UpdateDefinition<WorkflowTask> update, CancellationToken cancellationToken) =>
        Session is { } session
            ? Collection.UpdateOneAsync(session, filter, update, cancellationToken: cancellationToken)
            : Collection.UpdateOneAsync(filter, update, cancellationToken: cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<WorkflowTask>(
                Builders<WorkflowTask>.IndexKeys.Ascending(x => x.InstanceId).Ascending(x => x.Activation).Ascending(x => x.Slot),
                new CreateIndexOptions { Name = "ux_platform_workflow_task_slot", Unique = true }),
            new CreateIndexModel<WorkflowTask>(
                Builders<WorkflowTask>.IndexKeys.Ascending(x => x.AssigneeKeys).Ascending(x => x.Status),
                new CreateIndexOptions { Name = "ix_platform_workflow_task_assignee" }),
            new CreateIndexModel<WorkflowTask>(
                Builders<WorkflowTask>.IndexKeys.Ascending(x => x.Status).Ascending(x => x.DueAt),
                new CreateIndexOptions { Name = "ix_platform_workflow_task_due" }),
            new CreateIndexModel<WorkflowTask>(
                Builders<WorkflowTask>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Status).Ascending(x => x.SlaState),
                new CreateIndexOptions { Name = "ix_platform_workflow_task_sla" })
        ], cancellationToken);
}
