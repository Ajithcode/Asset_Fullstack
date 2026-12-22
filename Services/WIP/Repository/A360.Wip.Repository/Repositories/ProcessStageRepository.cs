using System.Linq.Expressions;
using System.Text.RegularExpressions;
using A360.Repository.Repositories;
using A360.Wip.Domain.Entities;
using MongoDB.Bson;
using MongoDB.Driver;
using ProcessStageEntity = A360.Wip.Domain.Entities.ProcessStage;

namespace A360.Wip.Repository.Repositories;

/// <summary>Process Stage / Routing store (collection process_stages), scoped by client and process.</summary>
public sealed class ProcessStageRepository : MongoRepository<ProcessStageEntity>, IProcessStageRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "process_stages";

    private static readonly FilterDefinitionBuilder<ProcessStageEntity> Filter = Builders<ProcessStageEntity>.Filter;

    private static readonly Collation NaturalOrder = new("en", strength: CollationStrength.Secondary, numericOrdering: true);

    private static readonly Dictionary<string, Expression<Func<ProcessStageEntity, object>>> SortFields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["sequence"] = x => x.Sequence,
        ["stageNo"] = x => x.StageNo,
        ["stageName"] = x => x.StageName,
        ["stageType"] = x => x.StageType,
        ["plannedDuration"] = x => x.PlannedDurationMinutes,
        ["status"] = x => x.Status!,
        ["createdAt"] = x => x.CreatedAt!
    };

    public ProcessStageRepository(IMongoDatabase database)
        : base(database.GetCollection<ProcessStageEntity>(CollectionName))
    {
    }

    public async Task<(IReadOnlyList<ProcessStageEntity> Items, long Total)> SearchAsync(
        ProcessStageQuery query,
        string? sortBy,
        bool descending,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var filter = BuildFilter(query);
        var total = await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);

        var field = SortFields.GetValueOrDefault(sortBy ?? string.Empty) ?? SortFields["sequence"];
        var sort = descending
            ? Builders<ProcessStageEntity>.Sort.Descending(field).Descending(x => x.Id)
            : Builders<ProcessStageEntity>.Sort.Ascending(field).Ascending(x => x.Id);

        var items = await Collection
            .Find(filter, new FindOptions { Collation = NaturalOrder })
            .Sort(sort)
            .Skip((page - 1) * pageSize)
            .Limit(pageSize)
            .ToListAsync(cancellationToken);

        return (items, total);
    }

    public async Task<ProcessStageSummary> GetSummaryAsync(ProcessStageQuery query, CancellationToken cancellationToken = default)
    {
        var rows = await Collection
            .Find(BuildFilter(query with { Status = null }))
            .Project(x => new { x.Status, x.RoutingType, x.NextStageId, RuleCount = x.RoutingRules.Count })
            .ToListAsync(cancellationToken);

        long CountOf(string status) => rows.LongCount(r => string.Equals(r.Status, status, StringComparison.OrdinalIgnoreCase));

        // A routing rule is one outgoing route: one per Auto / Approval stage with a target, one per Conditional rule.
        long rules = rows.Sum(r => r.RoutingType switch
        {
            StageRoutingTypes.Conditional => (long)r.RuleCount,
            StageRoutingTypes.Auto or StageRoutingTypes.Approval => string.IsNullOrEmpty(r.NextStageId) ? 0 : 1,
            _ => 0
        });

        return new ProcessStageSummary(
            rows.Count,
            rules,
            CountOf(JobTemplateStatuses.Active),
            CountOf(JobTemplateStatuses.Inactive),
            CountOf(JobTemplateStatuses.Draft));
    }

    public async Task<IReadOnlyList<ProcessStageEntity>> GetByProcessAsync(string processMasterId, CancellationToken cancellationToken = default) =>
        await Collection
            .Find(ProcessFilter(processMasterId))
            .SortBy(x => x.Sequence)
            .ToListAsync(cancellationToken);

    public async Task<int> CountByProcessAsync(string processMasterId, CancellationToken cancellationToken = default) =>
        (int)await Collection.CountDocumentsAsync(ProcessFilter(processMasterId), cancellationToken: cancellationToken);

    public async Task<IReadOnlyList<string>> GetOwnerRolesAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var values = await (await Collection.DistinctAsync(
                new ExpressionFieldDefinition<ProcessStageEntity, string?>(x => x.OwnerRole),
                ClientFilter(clientId) & Filter.Eq(x => x.IsDeleted, false),
                cancellationToken: cancellationToken))
            .ToListAsync(cancellationToken);

        return values
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<bool> StageNoExistsAsync(string processMasterId, string stageNo, string? excludeId, CancellationToken cancellationToken = default)
    {
        var filter = ProcessFilter(processMasterId)
            & Filter.Regex(x => x.StageNo, new BsonRegularExpression($"^{Regex.Escape(stageNo.Trim())}$", "i"));

        if (!string.IsNullOrWhiteSpace(excludeId))
        {
            filter &= Filter.Ne(x => x.Id, excludeId);
        }

        return await Collection.Find(filter).Limit(1).AnyAsync(cancellationToken);
    }

    public async Task<bool> SequenceExistsAsync(string processMasterId, int sequence, string? excludeId, CancellationToken cancellationToken = default)
    {
        var filter = ProcessFilter(processMasterId) & Filter.Eq(x => x.Sequence, sequence);

        if (!string.IsNullOrWhiteSpace(excludeId))
        {
            filter &= Filter.Ne(x => x.Id, excludeId);
        }

        return await Collection.Find(filter).Limit(1).AnyAsync(cancellationToken);
    }

    public async Task<string> GetNextStageNoAsync(string processMasterId, CancellationToken cancellationToken = default)
    {
        var prefix = ProcessStageDefaults.StagePrefix;
        var filter = Filter.Eq(x => x.ProcessMasterId, processMasterId)
            & Filter.Regex(x => x.StageNo, new BsonRegularExpression($"^{Regex.Escape(prefix)}\\d+$", "i"));

        var numbers = await Collection.Find(filter).Project(x => x.StageNo).ToListAsync(cancellationToken);

        var highest = numbers
            .Select(no => int.TryParse(no[prefix.Length..], out var n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max();

        return $"{prefix}{highest + 1:D2}";
    }

    public async Task<int> GetNextSequenceAsync(string processMasterId, CancellationToken cancellationToken = default)
    {
        var last = await Collection
            .Find(ProcessFilter(processMasterId))
            .SortByDescending(x => x.Sequence)
            .Project(x => x.Sequence)
            .FirstOrDefaultAsync(cancellationToken);

        return last + 1;
    }

    public async Task<IReadOnlyList<ProcessStageEntity>> GetRoutingToAsync(string stageId, CancellationToken cancellationToken = default) =>
        await Collection
            .Find(Filter.Eq(x => x.IsDeleted, false)
                & Filter.Ne(x => x.Id, stageId)
                & Filter.Or(
                    Filter.Eq(x => x.NextStageId, stageId),
                    Filter.ElemMatch(x => x.RoutingRules, r => r.NextStageId == stageId)))
            .ToListAsync(cancellationToken);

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
        var notDeleted = Filter.Eq(x => x.IsDeleted, false);

        var indexes = new[]
        {
            new CreateIndexModel<ProcessStageEntity>(
                Builders<ProcessStageEntity>.IndexKeys.Ascending(x => x.ProcessMasterId).Ascending(x => x.StageNo),
                new CreateIndexOptions<ProcessStageEntity> { Name = "ux_process_stages_process_stage_no", Unique = true, PartialFilterExpression = notDeleted }),

            new CreateIndexModel<ProcessStageEntity>(
                Builders<ProcessStageEntity>.IndexKeys.Ascending(x => x.ProcessMasterId).Ascending(x => x.Sequence),
                new CreateIndexOptions<ProcessStageEntity> { Name = "ux_process_stages_process_sequence", Unique = true, PartialFilterExpression = notDeleted }),

            new CreateIndexModel<ProcessStageEntity>(
                Builders<ProcessStageEntity>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.IsDeleted).Ascending(x => x.Status),
                new CreateIndexOptions { Name = "ix_process_stages_client_status" })
        };

        await Collection.Indexes.CreateManyAsync(indexes, cancellationToken);
    }

    private static FilterDefinition<ProcessStageEntity> BuildFilter(ProcessStageQuery query)
    {
        var filters = new List<FilterDefinition<ProcessStageEntity>> { ClientFilter(query.ClientId), Filter.Eq(x => x.IsDeleted, false) };

        if (!string.IsNullOrWhiteSpace(query.ProcessMasterId)) filters.Add(Filter.Eq(x => x.ProcessMasterId, query.ProcessMasterId.Trim()));

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(query.Search.Trim()), "i");

            filters.Add(Filter.Or(
                Filter.Regex(x => x.StageName, pattern),
                Filter.Regex(x => x.StageNo, pattern),
                Filter.Regex(x => x.StageType, pattern)));
        }

        if (!string.IsNullOrWhiteSpace(query.StageType)) filters.Add(ExactText(x => x.StageType, query.StageType));
        if (!string.IsNullOrWhiteSpace(query.Status)) filters.Add(ExactText(x => x.Status, query.Status));

        return Filter.And(filters);
    }

    private static FilterDefinition<ProcessStageEntity> ProcessFilter(string processMasterId) =>
        Filter.Eq(x => x.ProcessMasterId, processMasterId) & Filter.Eq(x => x.IsDeleted, false);

    private static FilterDefinition<ProcessStageEntity> ExactText(Expression<Func<ProcessStageEntity, object?>> field, string value) =>
        Filter.Regex(field, new BsonRegularExpression($"^{Regex.Escape(value.Trim())}$", "i"));

    private static FilterDefinition<ProcessStageEntity> ClientFilter(string? clientId) =>
        string.IsNullOrWhiteSpace(clientId) ? Filter.Empty : Filter.Eq(x => x.ClientId, clientId);

    private static UpdateDefinition<ProcessStageEntity> DeleteUpdate(string? deletedBy) =>
        Builders<ProcessStageEntity>.Update
            .Set(x => x.IsDeleted, true)
            .Set(x => x.DeletedAt, DateTime.UtcNow)
            .Set(x => x.UpdatedAt, DateTime.UtcNow)
            .Set(x => x.UpdatedBy, deletedBy);
}
