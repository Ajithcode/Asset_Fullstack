using System.Linq.Expressions;
using System.Text.RegularExpressions;
using A360.Repository.Repositories;
using A360.Wip.Domain.Entities;
using MongoDB.Bson;
using MongoDB.Driver;
using ProcessMasterEntity = A360.Wip.Domain.Entities.ProcessMaster;

namespace A360.Wip.Repository.Repositories;

/// <summary>Process Master store (collection process_masters), scoped by client.</summary>
public sealed class ProcessMasterRepository : MongoRepository<ProcessMasterEntity>, IProcessMasterRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "process_masters";
    public const string CodePrefix = "PRC-";

    private static readonly FilterDefinitionBuilder<ProcessMasterEntity> Filter = Builders<ProcessMasterEntity>.Filter;

    private static readonly Dictionary<string, Expression<Func<ProcessMasterEntity, object>>> SortFields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["processCode"] = x => x.ProcessCode,
        ["processName"] = x => x.ProcessName,
        ["category"] = x => x.Category,
        ["operationType"] = x => x.OperationType,
        ["linkedAssetType"] = x => x.LinkedAssetType,
        ["estimatedDuration"] = x => x.EstimatedDurationMinutes,
        ["stages"] = x => x.StageCount,
        ["slaTarget"] = x => x.SlaTargetMinutes,
        ["version"] = x => x.Version,
        ["status"] = x => x.Status!,
        ["createdAt"] = x => x.CreatedAt!
    };

    public ProcessMasterRepository(IMongoDatabase database)
        : base(database.GetCollection<ProcessMasterEntity>(CollectionName))
    {
    }

    public async Task<(IReadOnlyList<ProcessMasterEntity> Items, long Total)> SearchAsync(
        ProcessMasterQuery query,
        string? sortBy,
        bool descending,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var filter = BuildFilter(query);
        var total = await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);

        var field = SortFields.GetValueOrDefault(sortBy ?? string.Empty) ?? SortFields["processCode"];
        var sort = descending
            ? Builders<ProcessMasterEntity>.Sort.Descending(field).Descending(x => x.Id)
            : Builders<ProcessMasterEntity>.Sort.Ascending(field).Ascending(x => x.Id);

        // Numeric ordering keeps PRC-010 after PRC-009 and v1.10 after v1.9.
        var items = await Collection
            .Find(filter, new FindOptions { Collation = new Collation("en", strength: CollationStrength.Secondary, numericOrdering: true) })
            .Sort(sort)
            .Skip((page - 1) * pageSize)
            .Limit(pageSize)
            .ToListAsync(cancellationToken);

        return (items, total);
    }

    public async Task<JobMasterSummary> GetSummaryAsync(ProcessMasterQuery query, CancellationToken cancellationToken = default)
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

    public async Task<ProcessMasterFilterOptions> GetFilterOptionsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter(clientId) & Filter.Eq(x => x.IsDeleted, false);

        async Task<IReadOnlyList<string>> DistinctOf(Expression<Func<ProcessMasterEntity, string?>> field, IEnumerable<string> defaults)
        {
            var values = await (await Collection.DistinctAsync(new ExpressionFieldDefinition<ProcessMasterEntity, string?>(field), filter, cancellationToken: cancellationToken))
                .ToListAsync(cancellationToken);

            return defaults
                .Concat(values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        return new ProcessMasterFilterOptions(
            await DistinctOf(x => x.Category, ProcessMasterDefaults.Categories),
            await DistinctOf(x => x.OperationType, ProcessMasterDefaults.OperationTypes),
            await DistinctOf(x => x.LinkedAssetType, ProcessMasterDefaults.LinkedAssetTypes));
    }

    public async Task<bool> CodeExistsAsync(string? clientId, string processCode, string? excludeId, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter(clientId)
            & Filter.Eq(x => x.IsDeleted, false)
            & Filter.Regex(x => x.ProcessCode, new BsonRegularExpression($"^{Regex.Escape(processCode.Trim())}$", "i"));

        if (!string.IsNullOrWhiteSpace(excludeId))
        {
            filter &= Filter.Ne(x => x.Id, excludeId);
        }

        return await Collection.Find(filter).Limit(1).AnyAsync(cancellationToken);
    }

    public async Task<string> GetNextProcessCodeAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter(clientId)
            & Filter.Regex(x => x.ProcessCode, new BsonRegularExpression($"^{Regex.Escape(CodePrefix)}\\d+$", "i"));

        var codes = await Collection.Find(filter).Project(x => x.ProcessCode).ToListAsync(cancellationToken);

        var highest = codes
            .Select(code => int.TryParse(code[CodePrefix.Length..], out var n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max();

        return $"{CodePrefix}{highest + 1:D3}";
    }

    public async Task SetStageCountAsync(string id, int stageCount, CancellationToken cancellationToken = default)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return;
        }

        await Collection.UpdateOneAsync(
            Filter.Eq(x => x.Id, id),
            Builders<ProcessMasterEntity>.Update.Set(x => x.StageCount, stageCount),
            cancellationToken: cancellationToken);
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
            new CreateIndexModel<ProcessMasterEntity>(
                Builders<ProcessMasterEntity>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ProcessCode),
                new CreateIndexOptions<ProcessMasterEntity>
                {
                    Name = "ux_process_masters_client_code",
                    Unique = true,
                    PartialFilterExpression = Filter.Eq(x => x.IsDeleted, false)
                }),

            new CreateIndexModel<ProcessMasterEntity>(
                Builders<ProcessMasterEntity>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.IsDeleted).Ascending(x => x.Status),
                new CreateIndexOptions { Name = "ix_process_masters_client_status" })
        };

        await Collection.Indexes.CreateManyAsync(indexes, cancellationToken);
    }

    private static FilterDefinition<ProcessMasterEntity> BuildFilter(ProcessMasterQuery query)
    {
        var filters = new List<FilterDefinition<ProcessMasterEntity>> { ClientFilter(query.ClientId), Filter.Eq(x => x.IsDeleted, false) };

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(query.Search.Trim()), "i");

            filters.Add(Filter.Or(
                Filter.Regex(x => x.ProcessName, pattern),
                Filter.Regex(x => x.ProcessCode, pattern),
                Filter.Regex(x => x.Category, pattern)));
        }

        if (!string.IsNullOrWhiteSpace(query.Category)) filters.Add(ExactText(x => x.Category, query.Category));
        if (!string.IsNullOrWhiteSpace(query.OperationType)) filters.Add(ExactText(x => x.OperationType, query.OperationType));
        if (!string.IsNullOrWhiteSpace(query.Status)) filters.Add(ExactText(x => x.Status, query.Status));

        if (!string.IsNullOrWhiteSpace(query.LinkedAssetType))
        {
            filters.Add(Filter.Or(
                Filter.Eq(x => x.LinkedAssetTypeId, query.LinkedAssetType.Trim()),
                ExactText(x => x.LinkedAssetType, query.LinkedAssetType)));
        }

        return Filter.And(filters);
    }

    private static FilterDefinition<ProcessMasterEntity> ExactText(Expression<Func<ProcessMasterEntity, object?>> field, string value) =>
        Filter.Regex(field, new BsonRegularExpression($"^{Regex.Escape(value.Trim())}$", "i"));

    private static FilterDefinition<ProcessMasterEntity> ClientFilter(string? clientId) =>
        string.IsNullOrWhiteSpace(clientId) ? Filter.Empty : Filter.Eq(x => x.ClientId, clientId);

    private static UpdateDefinition<ProcessMasterEntity> DeleteUpdate(string? deletedBy) =>
        Builders<ProcessMasterEntity>.Update
            .Set(x => x.IsDeleted, true)
            .Set(x => x.DeletedAt, DateTime.UtcNow)
            .Set(x => x.UpdatedAt, DateTime.UtcNow)
            .Set(x => x.UpdatedBy, deletedBy);
}
