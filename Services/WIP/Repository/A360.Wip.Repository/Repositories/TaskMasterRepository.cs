using System.Linq.Expressions;
using System.Text.RegularExpressions;
using A360.Repository.Repositories;
using A360.Wip.Domain.Entities;
using MongoDB.Bson;
using MongoDB.Driver;
using TaskMasterEntity = A360.Wip.Domain.Entities.TaskMaster;

namespace A360.Wip.Repository.Repositories;

/// <summary>
/// Task Master (task library) store. It has its own collection: task_masters holds per-job task records,
/// which the Report Analytics production dashboards read for task timings.
/// </summary>
public sealed class TaskMasterRepository : MongoRepository<TaskMasterEntity>, ITaskMasterRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "task_library";
    public const string CodePrefix = "TSK-";

    private static readonly FilterDefinitionBuilder<TaskMasterEntity> Filter = Builders<TaskMasterEntity>.Filter;

    private static readonly Dictionary<string, Expression<Func<TaskMasterEntity, object>>> SortFields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["taskCode"] = x => x.TaskCode,
        ["taskName"] = x => x.TaskName,
        ["category"] = x => x.Category,
        ["taskType"] = x => x.TaskType,
        ["linkedAssetType"] = x => x.LinkedAssetType,
        ["estimatedTime"] = x => x.EstimatedMinutes,
        ["skillRole"] = x => x.SkillRole!,
        ["criticality"] = x => x.CriticalityRank,
        ["status"] = x => x.Status!,
        ["createdAt"] = x => x.CreatedAt!
    };

    public TaskMasterRepository(IMongoDatabase database)
        : base(database.GetCollection<TaskMasterEntity>(CollectionName))
    {
    }

    public async Task<(IReadOnlyList<TaskMasterEntity> Items, long Total)> SearchAsync(
        TaskMasterQuery query,
        string? sortBy,
        bool descending,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var filter = BuildFilter(query);
        var total = await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);

        var field = SortFields.GetValueOrDefault(sortBy ?? string.Empty) ?? SortFields["taskCode"];
        var sort = descending
            ? Builders<TaskMasterEntity>.Sort.Descending(field).Descending(x => x.Id)
            : Builders<TaskMasterEntity>.Sort.Ascending(field).Ascending(x => x.Id);

        // Codes sort as text, so TSK-010 follows TSK-009 thanks to the zero padding.
        var items = await Collection
            .Find(filter, new FindOptions { Collation = new Collation("en", strength: CollationStrength.Secondary, numericOrdering: true) })
            .Sort(sort)
            .Skip((page - 1) * pageSize)
            .Limit(pageSize)
            .ToListAsync(cancellationToken);

        return (items, total);
    }

    public async Task<JobMasterSummary> GetSummaryAsync(TaskMasterQuery query, CancellationToken cancellationToken = default)
    {
        var counts = await Collection
            .Aggregate()
            .Match(BuildFilter(query with { Status = null }))
            .Group(x => x.Status, group => new { Status = group.Key, Count = group.LongCount() })
            .ToListAsync(cancellationToken);

        long CountOf(string status) => counts
            .Where(c => string.Equals(c.Status, status, StringComparison.OrdinalIgnoreCase))
            .Sum(c => c.Count);

        return new JobMasterSummary(
            counts.Sum(c => c.Count),
            CountOf(JobTemplateStatuses.Active),
            CountOf(JobTemplateStatuses.Draft),
            CountOf(JobTemplateStatuses.Inactive));
    }

    public async Task<TaskMasterFilterOptions> GetFilterOptionsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter(clientId) & Filter.Eq(x => x.IsDeleted, false);

        async Task<IReadOnlyList<string>> DistinctOf(Expression<Func<TaskMasterEntity, string?>> field, IEnumerable<string> defaults)
        {
            var values = await (await Collection.DistinctAsync(new ExpressionFieldDefinition<TaskMasterEntity, string?>(field), filter, cancellationToken: cancellationToken))
                .ToListAsync(cancellationToken);

            return defaults
                .Concat(values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        return new TaskMasterFilterOptions(
            await DistinctOf(x => x.Category, TaskMasterDefaults.Categories),
            await DistinctOf(x => x.TaskType, TaskMasterDefaults.TaskTypes),
            await DistinctOf(x => x.LinkedAssetType, TaskMasterDefaults.LinkedAssetTypes),
            await DistinctOf(x => x.SkillRole, []));
    }

    public async Task<bool> CodeExistsAsync(string? clientId, string taskCode, string? excludeId, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter(clientId)
            & Filter.Eq(x => x.IsDeleted, false)
            & Filter.Regex(x => x.TaskCode, new BsonRegularExpression($"^{Regex.Escape(taskCode.Trim())}$", "i"));

        if (!string.IsNullOrWhiteSpace(excludeId))
        {
            filter &= Filter.Ne(x => x.Id, excludeId);
        }

        return await Collection.Find(filter).Limit(1).AnyAsync(cancellationToken);
    }

    public async Task<string> GetNextTaskCodeAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter(clientId)
            & Filter.Regex(x => x.TaskCode, new BsonRegularExpression($"^{Regex.Escape(CodePrefix)}\\d+$", "i"));

        var codes = await Collection.Find(filter).Project(x => x.TaskCode).ToListAsync(cancellationToken);

        var highest = codes
            .Select(code => int.TryParse(code[CodePrefix.Length..], out var n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max();

        return $"{CodePrefix}{highest + 1:D3}";
    }

    public async Task<bool> SoftDeleteAsync(string id, string? deletedBy, CancellationToken cancellationToken = default)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return false;
        }

        var result = await Collection.UpdateOneAsync(
            Filter.Eq(x => x.Id, id) & Filter.Eq(x => x.IsDeleted, false),
            DeleteUpdate(deletedBy),
            cancellationToken: cancellationToken);

        return result.IsAcknowledged && result.ModifiedCount > 0;
    }

    public async Task<long> SoftDeleteManyAsync(IReadOnlyCollection<string> ids, string? clientId, string? deletedBy, CancellationToken cancellationToken = default)
    {
        var validIds = ids.Where(MongoObjectId.IsValid).Distinct().ToList();

        if (validIds.Count == 0)
        {
            return 0;
        }

        var result = await Collection.UpdateManyAsync(
            Filter.In(x => x.Id, validIds) & ClientFilter(clientId) & Filter.Eq(x => x.IsDeleted, false),
            DeleteUpdate(deletedBy),
            cancellationToken: cancellationToken);

        return result.IsAcknowledged ? result.ModifiedCount : 0;
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        var indexes = new[]
        {
            new CreateIndexModel<TaskMasterEntity>(
                Builders<TaskMasterEntity>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.TaskCode),
                new CreateIndexOptions<TaskMasterEntity>
                {
                    Name = "ux_task_library_client_code",
                    Unique = true,
                    PartialFilterExpression = Filter.Eq(x => x.IsDeleted, false)
                }),

            new CreateIndexModel<TaskMasterEntity>(
                Builders<TaskMasterEntity>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.IsDeleted).Ascending(x => x.Status),
                new CreateIndexOptions { Name = "ix_task_library_client_status" })
        };

        await Collection.Indexes.CreateManyAsync(indexes, cancellationToken);
    }

    private static FilterDefinition<TaskMasterEntity> BuildFilter(TaskMasterQuery query)
    {
        var filters = new List<FilterDefinition<TaskMasterEntity>> { ClientFilter(query.ClientId), Filter.Eq(x => x.IsDeleted, false) };

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(query.Search.Trim()), "i");

            filters.Add(Filter.Or(
                Filter.Regex(x => x.TaskName, pattern),
                Filter.Regex(x => x.TaskCode, pattern),
                Filter.Regex(x => x.Category, pattern)));
        }

        if (!string.IsNullOrWhiteSpace(query.Category)) filters.Add(ExactText(x => x.Category, query.Category));
        if (!string.IsNullOrWhiteSpace(query.TaskType)) filters.Add(ExactText(x => x.TaskType, query.TaskType));
        if (!string.IsNullOrWhiteSpace(query.Criticality)) filters.Add(ExactText(x => x.Criticality, query.Criticality));
        if (!string.IsNullOrWhiteSpace(query.Status)) filters.Add(ExactText(x => x.Status, query.Status));

        if (!string.IsNullOrWhiteSpace(query.LinkedAssetType))
        {
            filters.Add(Filter.Or(
                Filter.Eq(x => x.LinkedAssetTypeId, query.LinkedAssetType.Trim()),
                ExactText(x => x.LinkedAssetType, query.LinkedAssetType)));
        }

        return Filter.And(filters);
    }

    private static FilterDefinition<TaskMasterEntity> ExactText(Expression<Func<TaskMasterEntity, object?>> field, string value) =>
        Filter.Regex(field, new BsonRegularExpression($"^{Regex.Escape(value.Trim())}$", "i"));

    private static FilterDefinition<TaskMasterEntity> ClientFilter(string? clientId) =>
        string.IsNullOrWhiteSpace(clientId) ? Filter.Empty : Filter.Eq(x => x.ClientId, clientId);

    private static UpdateDefinition<TaskMasterEntity> DeleteUpdate(string? deletedBy) =>
        Builders<TaskMasterEntity>.Update
            .Set(x => x.IsDeleted, true)
            .Set(x => x.DeletedAt, DateTime.UtcNow)
            .Set(x => x.UpdatedAt, DateTime.UtcNow)
            .Set(x => x.UpdatedBy, deletedBy);
}
