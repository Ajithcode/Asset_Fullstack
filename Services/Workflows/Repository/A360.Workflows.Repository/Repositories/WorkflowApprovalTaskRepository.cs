
using WorkflowApprovalTaskEntity = A360.Workflows.Domain.Entities.WorkflowApprovalTask;
using A360.Domain.Workflows;
using MongoDB.Bson;
using MongoDB.Driver;
using A360.Repository.Repositories;

namespace A360.Workflows.Repository.Repositories;

public sealed class WorkflowApprovalTaskRepository : MongoRepository<WorkflowApprovalTaskEntity>,
    IWorkflowApprovalTaskRepository,
    IMongoIndexConfigurator
{
    public const string CollectionName = "workflow_approval_tasks";

    public WorkflowApprovalTaskRepository(IMongoDatabase database)
        : base(database.GetCollection<WorkflowApprovalTaskEntity>(CollectionName))
    {
    }

    public async Task<IReadOnlyCollection<WorkflowApprovalTaskEntity>> GetByAssignedToAsync(
        string assignedTo,
        CancellationToken cancellationToken = default)
    {
        return await Collection
            .Find(entity => entity.AssignedTo == assignedTo)
            .ToListAsync(cancellationToken);
    }

    public async Task<int> SyncFromSourceAsync(ApprovalSyncRequest sync, CancellationToken cancellationToken = default)
    {
        var filter = Builders<WorkflowApprovalTaskEntity>.Filter;
        var source = filter.Eq(task => task.SourceModule, sync.SourceModule) & filter.Eq(task => task.SourceId, sync.SourceId);
        var now = DateTime.UtcNow;
        var changed = 0;

        foreach (var step in sync.Steps)
        {
            var status = TaskStatusOf(sync, step);
            var update = Builders<WorkflowApprovalTaskEntity>.Update
                .Set(task => task.WorkflowName, $"{sync.SourceType} approval")
                .Set(task => task.AssetRequest, string.IsNullOrWhiteSpace(sync.Title) ? sync.SourceNumber : $"{sync.SourceNumber} · {sync.Title}")
                .Set(task => task.RequestedBy, sync.RequestedBy)
                .Set(task => task.AssignedTo, step.UserName)
                .Set(task => task.AssignedRole, step.UserName is null ? step.Role : null)
                .Set(task => task.DueDate, sync.DueDate)
                .Set(task => task.Priority, sync.Priority)
                .Set(task => task.Status, status)
                .Set(task => task.SourceType, sync.SourceType)
                .Set(task => task.SourceNumber, sync.SourceNumber)
                .Set(task => task.SourceLink, sync.Link)
                .Set(task => task.SourceVersion, sync.Version)
                .Set(task => task.DecidedBy, step.ActedBy)
                .Set(task => task.DecidedAt, step.ActedAt)
                .Set(task => task.Remarks, step.Remarks)
                .Set(task => task.UpdatedAt, now)
                .Set(task => task.UpdatedBy, sync.SourceModule)
                .SetOnInsert(task => task.SourceModule, sync.SourceModule)
                .SetOnInsert(task => task.SourceId, sync.SourceId)
                .SetOnInsert(task => task.Level, step.Level)
                .SetOnInsert(task => task.ClientId, sync.ClientId)
                .SetOnInsert(task => task.TenantId, sync.TenantId)
                .SetOnInsert(task => task.CreatedAt, now)
                .SetOnInsert(task => task.CreatedBy, sync.SourceModule)
                .SetOnInsert(task => task.IsDeleted, false);

            // Only a newer state replaces what is stored; an older one (a late retry) matches nothing and, because the
            // task exists, its upsert hits the unique index and is ignored.
            var newer = source & filter.Eq(task => task.Level, step.Level)
                & filter.Or(filter.Eq(task => task.SourceVersion, null), filter.Lt(task => task.SourceVersion, sync.Version));
            try
            {
                var result = await Collection.UpdateOneAsync(newer, update, new UpdateOptions { IsUpsert = true }, cancellationToken);
                changed += (int)(result.ModifiedCount + (result.UpsertedId is null ? 0 : 1));
            }
            catch (MongoWriteException exception) when (exception.WriteError.Category == ServerErrorCategory.DuplicateKey)
            {
            }
        }

        // Levels the request no longer has are closed.
        var levels = sync.Steps.Select(step => (int?)step.Level).ToList();
        var removed = await Collection.UpdateManyAsync(
            source & filter.Nin(task => task.Level, levels) & filter.Ne(task => task.Status, ApprovalTaskStatus.Closed)
                & filter.Or(filter.Eq(task => task.SourceVersion, null), filter.Lt(task => task.SourceVersion, sync.Version)),
            Builders<WorkflowApprovalTaskEntity>.Update
                .Set(task => task.Status, ApprovalTaskStatus.Closed)
                .Set(task => task.SourceVersion, sync.Version)
                .Set(task => task.UpdatedAt, now),
            cancellationToken: cancellationToken);

        return changed + (int)removed.ModifiedCount;
    }

    /// <summary>A level that has not decided is Pending only while the request still waits for it; else Closed.</summary>
    private static string TaskStatusOf(ApprovalSyncRequest sync, ApprovalSyncStep step) =>
        step.Status switch
        {
            ApprovalTaskStatus.Approved or ApprovalTaskStatus.Rejected or ApprovalTaskStatus.Skipped => step.Status,
            ApprovalTaskStatus.Pending when sync.AwaitingDecision => ApprovalTaskStatus.Pending,
            ApprovalTaskStatus.Waiting when sync.AwaitingDecision => ApprovalTaskStatus.Waiting,
            _ => ApprovalTaskStatus.Closed
        };

    public async Task<IReadOnlyCollection<WorkflowApprovalTaskEntity>> GetPendingForAsync(
        string? userName, IReadOnlyCollection<string> roles, bool everything, string? clientId, CancellationToken cancellationToken = default)
    {
        var filter = Builders<WorkflowApprovalTaskEntity>.Filter;
        var query = filter.Ne(task => task.IsDeleted, true) & filter.Eq(task => task.Status, ApprovalTaskStatus.Pending);
        if (!string.IsNullOrWhiteSpace(clientId))
        {
            query &= filter.Or(filter.Eq(task => task.ClientId, clientId), filter.Eq(task => task.ClientId, null));
        }

        if (!everything)
        {
            var mine = new List<FilterDefinition<WorkflowApprovalTaskEntity>>();
            if (!string.IsNullOrWhiteSpace(userName))
            {
                mine.Add(filter.Regex(task => task.AssignedTo, new BsonRegularExpression($"^{System.Text.RegularExpressions.Regex.Escape(userName)}$", "i")));
            }

            foreach (var role in roles.Where(role => !string.IsNullOrWhiteSpace(role)))
            {
                mine.Add(filter.Regex(task => task.AssignedRole, new BsonRegularExpression($"^{System.Text.RegularExpressions.Regex.Escape(role)}$", "i")));
            }

            if (mine.Count == 0)
            {
                return [];
            }

            query &= filter.Or(mine);
        }

        return await Collection.Find(query).SortBy(task => task.DueDate).ThenBy(task => task.CreatedAt).ToListAsync(cancellationToken);
    }

    public async Task CreateIndexesAsync(
        CancellationToken cancellationToken = default)
    {
        var indexes = new[]
        {
            new CreateIndexModel<WorkflowApprovalTaskEntity>(
                Builders<WorkflowApprovalTaskEntity>.IndexKeys
                    .Ascending(x => x.ClientId)
                    .Ascending(x => x.WorkflowName),
                new CreateIndexOptions
                {
                    Name = "ix_workflow_approval_task_client_name"
                }),

            new CreateIndexModel<WorkflowApprovalTaskEntity>(
                Builders<WorkflowApprovalTaskEntity>.IndexKeys
                    .Ascending(x => x.SourceModule)
                    .Ascending(x => x.SourceId)
                    .Ascending(x => x.Level),
                new CreateIndexOptions<WorkflowApprovalTaskEntity>
                {
                    Name = "ux_workflow_approval_task_source_level",
                    Unique = true,
                    PartialFilterExpression = Builders<WorkflowApprovalTaskEntity>.Filter.Exists(x => x.SourceId)
                }),

            new CreateIndexModel<WorkflowApprovalTaskEntity>(
                Builders<WorkflowApprovalTaskEntity>.IndexKeys
                    .Ascending(x => x.Status)
                    .Ascending(x => x.AssignedRole),
                new CreateIndexOptions
                {
                    Name = "ix_workflow_approval_task_status_role"
                }),

            new CreateIndexModel<WorkflowApprovalTaskEntity>(
                Builders<WorkflowApprovalTaskEntity>.IndexKeys
                    .Ascending(x => x.AssignedTo),
                new CreateIndexOptions
                {
                    Name = "ix_workflow_approval_task_assigned_to"
                })
        };

        await Collection.Indexes.CreateManyAsync(
            indexes,
            cancellationToken);
    }
}
