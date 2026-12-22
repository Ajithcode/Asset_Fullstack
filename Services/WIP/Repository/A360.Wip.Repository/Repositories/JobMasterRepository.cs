using System.Text.RegularExpressions;
using JobMasterEntity = A360.Wip.Domain.Entities.JobMaster;
using A360.Wip.Domain.Entities;
using MongoDB.Bson;
using MongoDB.Driver;
using A360.Repository.Repositories;

namespace A360.Wip.Repository.Repositories;

/// <summary>
/// Job Master (Template) store. Templates live in their own collection: job_masters holds job instances,
/// which the Report Analytics production dashboards read as production orders.
/// </summary>
public sealed class JobMasterRepository : MongoRepository<JobMasterEntity>,
    IJobMasterRepository,
    IMongoIndexConfigurator
{
    public const string CollectionName = "job_templates";
    public const string CodePrefix = "JOB-TMP-";

    private static readonly FilterDefinitionBuilder<JobMasterEntity> Filter = Builders<JobMasterEntity>.Filter;

    public JobMasterRepository(IMongoDatabase database)
        : base(database.GetCollection<JobMasterEntity>(CollectionName))
    {
    }

    public async Task<(IReadOnlyList<JobMasterEntity> Items, long Total)> SearchAsync(
        JobMasterQuery query,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var filter = BuildFilter(query);

        var total = await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);

        var items = await Collection
            .Find(filter)
            .SortByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Limit(pageSize)
            .ToListAsync(cancellationToken);

        return (items, total);
    }

    public async Task<JobMasterSummary> GetSummaryAsync(JobMasterQuery query, CancellationToken cancellationToken = default)
    {
        // The cards count by status, so the status filter itself is not applied to them.
        var filter = BuildFilter(query with { Status = null });

        var counts = await Collection
            .Aggregate()
            .Match(filter)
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

    public async Task<JobMasterFilterOptions> GetFilterOptionsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var filter = BuildFilter(new JobMasterQuery(clientId, null, null, null, null, null, null));

        // Screen defaults first (in the screen's order), then any other value already in use.
        async Task<IReadOnlyList<string>> DistinctOf(FieldDefinition<JobMasterEntity, string?> field, IEnumerable<string> defaults)
        {
            var values = await (await Collection.DistinctAsync(field, filter, cancellationToken: cancellationToken))
                .ToListAsync(cancellationToken);

            var inUse = values
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => v!.Trim())
                .Order(StringComparer.OrdinalIgnoreCase);

            return defaults
                .Concat(inUse)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        return new JobMasterFilterOptions(
            await DistinctOf(new ExpressionFieldDefinition<JobMasterEntity, string?>(x => x.Category), JobMasterDefaults.Categories),
            await DistinctOf(new ExpressionFieldDefinition<JobMasterEntity, string?>(x => x.OperationType), JobMasterDefaults.OperationTypes),
            await DistinctOf(new ExpressionFieldDefinition<JobMasterEntity, string?>(x => x.LinkedAssetType), JobMasterDefaults.LinkedAssetTypes),
            await DistinctOf(new ExpressionFieldDefinition<JobMasterEntity, string?>(x => x.Recurrence), JobMasterDefaults.Recurrences));
    }

    public async Task<bool> CodeExistsAsync(
        string? clientId,
        string templateCode,
        string? excludeId,
        CancellationToken cancellationToken = default)
    {
        var filter = Filter.And(
            ClientFilter(clientId),
            Filter.Eq(x => x.IsDeleted, false),
            Filter.Regex(x => x.TemplateCode, new BsonRegularExpression($"^{Regex.Escape(templateCode.Trim())}$", "i")));

        if (!string.IsNullOrWhiteSpace(excludeId))
        {
            filter &= Filter.Ne(x => x.Id, excludeId);
        }

        return await Collection.Find(filter).Limit(1).AnyAsync(cancellationToken);
    }

    public async Task<string> GetNextTemplateCodeAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        // Deleted templates count too, so a code is never handed out twice.
        var filter = Filter.And(
            ClientFilter(clientId),
            Filter.Regex(x => x.TemplateCode, new BsonRegularExpression($"^{Regex.Escape(CodePrefix)}\\d+$", "i")));

        var codes = await Collection
            .Find(filter)
            .Project(x => x.TemplateCode)
            .ToListAsync(cancellationToken);

        var highest = codes
            .Select(code => int.TryParse(code[CodePrefix.Length..], out var number) ? number : 0)
            .DefaultIfEmpty(0)
            .Max();

        return $"{CodePrefix}{highest + 1:D3}";
    }

    public async Task<IReadOnlyCollection<JobMasterEntity>> GetActiveByAssetTypeAsync(
        string? clientId,
        string assetType,
        CancellationToken cancellationToken = default)
    {
        var filter = Filter.And(
            ClientFilter(clientId),
            Filter.Eq(x => x.IsDeleted, false),
            Filter.Eq(x => x.Status, JobTemplateStatuses.Active),
            Filter.Or(
                Filter.Eq(x => x.LinkedAssetTypeId, assetType),
                Filter.Regex(x => x.LinkedAssetType, new BsonRegularExpression($"^{Regex.Escape(assetType.Trim())}$", "i"))));

        return await Collection
            .Find(filter)
            .SortBy(x => x.TemplateName)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<JobMasterEntity>> GetByKpiMasterIdsAsync(
        string? clientId, IReadOnlyCollection<string> kpiMasterIds, CancellationToken cancellationToken = default)
    {
        if (kpiMasterIds.Count == 0)
        {
            return [];
        }

        return await Collection
            .Find(ClientFilter(clientId) & Filter.Ne(x => x.IsDeleted, true)
                & Filter.ElemMatch(x => x.Kpis, Builders<JobTemplateKpi>.Filter.In(k => k.KpiMasterId, kpiMasterIds)))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<JobMasterEntity>> GetBySlaMasterIdsAsync(
        string? clientId, IReadOnlyCollection<string> slaMasterIds, CancellationToken cancellationToken = default)
    {
        if (slaMasterIds.Count == 0)
        {
            return [];
        }

        return await Collection
            .Find(ClientFilter(clientId) & Filter.Ne(x => x.IsDeleted, true) & Filter.In(x => x.SlaMasterId, slaMasterIds))
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> SoftDeleteAsync(string id, string? deletedBy, CancellationToken cancellationToken = default)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return false;
        }

        var result = await Collection.UpdateOneAsync(
            Filter.And(Filter.Eq(x => x.Id, id), Filter.Eq(x => x.IsDeleted, false)),
            DeleteUpdate(deletedBy),
            cancellationToken: cancellationToken);

        return result.IsAcknowledged && result.ModifiedCount > 0;
    }

    public async Task<long> SoftDeleteManyAsync(
        IReadOnlyCollection<string> ids,
        string? clientId,
        string? deletedBy,
        CancellationToken cancellationToken = default)
    {
        var validIds = ids.Where(MongoObjectId.IsValid).Distinct().ToList();

        if (validIds.Count == 0)
        {
            return 0;
        }

        var result = await Collection.UpdateManyAsync(
            Filter.And(Filter.In(x => x.Id, validIds), ClientFilter(clientId), Filter.Eq(x => x.IsDeleted, false)),
            DeleteUpdate(deletedBy),
            cancellationToken: cancellationToken);

        return result.IsAcknowledged ? result.ModifiedCount : 0;
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        var indexes = new[]
        {
            new CreateIndexModel<JobMasterEntity>(
                Builders<JobMasterEntity>.IndexKeys
                    .Ascending(x => x.ClientId)
                    .Ascending(x => x.TemplateCode),
                new CreateIndexOptions<JobMasterEntity>
                {
                    Name = "ux_job_template_client_code",
                    Unique = true,
                    PartialFilterExpression = Filter.Eq(x => x.IsDeleted, false)
                }),

            new CreateIndexModel<JobMasterEntity>(
                Builders<JobMasterEntity>.IndexKeys
                    .Ascending(x => x.ClientId)
                    .Ascending(x => x.IsDeleted)
                    .Ascending(x => x.Status)
                    .Descending(x => x.CreatedAt),
                new CreateIndexOptions { Name = "ix_job_template_client_status_created" }),

            new CreateIndexModel<JobMasterEntity>(
                Builders<JobMasterEntity>.IndexKeys
                    .Ascending(x => x.ClientId)
                    .Ascending(x => x.LinkedAssetType),
                new CreateIndexOptions { Name = "ix_job_template_client_asset_type" })
        };

        await Collection.Indexes.CreateManyAsync(indexes, cancellationToken);
    }

    private static FilterDefinition<JobMasterEntity> BuildFilter(JobMasterQuery query)
    {
        var filters = new List<FilterDefinition<JobMasterEntity>>
        {
            ClientFilter(query.ClientId),
            Filter.Eq(x => x.IsDeleted, false)
        };

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(query.Search.Trim()), "i");

            filters.Add(Filter.Or(
                Filter.Regex(x => x.TemplateName, pattern),
                Filter.Regex(x => x.TemplateCode, pattern),
                Filter.Regex(x => x.Category, pattern)));
        }

        AddExact(filters, x => x.Category, query.Category);
        AddExact(filters, x => x.OperationType, query.OperationType);
        AddExact(filters, x => x.JobType, query.JobType);
        AddExact(filters, x => x.Status, query.Status);

        if (!string.IsNullOrWhiteSpace(query.LinkedAssetType))
        {
            filters.Add(Filter.Or(
                Filter.Eq(x => x.LinkedAssetTypeId, query.LinkedAssetType.Trim()),
                ExactText(x => x.LinkedAssetType, query.LinkedAssetType)));
        }

        return Filter.And(filters);
    }

    private static void AddExact(
        List<FilterDefinition<JobMasterEntity>> filters,
        System.Linq.Expressions.Expression<Func<JobMasterEntity, object?>> field,
        string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            filters.Add(ExactText(field, value));
        }
    }

    private static FilterDefinition<JobMasterEntity> ExactText(
        System.Linq.Expressions.Expression<Func<JobMasterEntity, object?>> field,
        string value) =>
        Filter.Regex(field, new BsonRegularExpression($"^{Regex.Escape(value.Trim())}$", "i"));

    private static FilterDefinition<JobMasterEntity> ClientFilter(string? clientId) =>
        string.IsNullOrWhiteSpace(clientId) ? Filter.Empty : Filter.Eq(x => x.ClientId, clientId);

    private static UpdateDefinition<JobMasterEntity> DeleteUpdate(string? deletedBy) =>
        Builders<JobMasterEntity>.Update
            .Set(x => x.IsDeleted, true)
            .Set(x => x.DeletedAt, DateTime.UtcNow)
            .Set(x => x.UpdatedAt, DateTime.UtcNow)
            .Set(x => x.UpdatedBy, deletedBy);
}
