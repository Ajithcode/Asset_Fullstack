using System.Linq.Expressions;
using System.Text.RegularExpressions;
using A360.Repository.Repositories;
using A360.Wip.Domain.Entities;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Wip.Repository.Repositories;

/// <summary>
/// Job Order (Instance) store, in job_masters: the collection the Report Analytics production dashboards read.
/// Documents written before Job Orders existed may lack is_deleted, so "not deleted" is is_deleted != true.
/// </summary>
public sealed class JobOrderRepository : MongoRepository<JobOrder>, IJobOrderRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "job_masters";
    public const string NumberPrefix = "JO-";

    private static readonly FilterDefinitionBuilder<JobOrder> Filter = Builders<JobOrder>.Filter;

    public JobOrderRepository(IMongoDatabase database)
        : base(database.GetCollection<JobOrder>(CollectionName))
    {
    }

    public async Task<(IReadOnlyList<JobOrder> Items, long Total)> SearchAsync(
        JobOrderQuery query,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var filter = BuildFilter(query, DateTime.UtcNow);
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

    public async Task<JobOrderSummary> GetSummaryAsync(JobOrderQuery query, DateTime now, CancellationToken cancellationToken = default)
    {
        var filter = BuildFilter(query with { Status = null }, now);

        var counts = await Collection
            .Aggregate()
            .Match(filter)
            .Group(x => x.Status, group => new { Status = group.Key, Count = group.LongCount() })
            .ToListAsync(cancellationToken);

        long CountOf(string status) => counts
            .Where(c => JobOrderStatuses.Normalize(c.Status) == status
                || (status == JobOrderStatuses.NotStarted && JobOrderStatuses.Normalize(c.Status) is null))
            .Sum(c => c.Count);

        var overdue = await Collection.CountDocumentsAsync(filter & OverdueFilter(now), cancellationToken: cancellationToken);

        return new JobOrderSummary(
            counts.Sum(c => c.Count),
            CountOf(JobOrderStatuses.NotStarted),
            CountOf(JobOrderStatuses.InProgress),
            CountOf(JobOrderStatuses.OnHold),
            CountOf(JobOrderStatuses.Completed),
            CountOf(JobOrderStatuses.Cancelled),
            overdue);
    }

    public async Task<JobOrderFilterOptions> GetFilterOptionsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter(clientId) & NotDeleted;

        async Task<IReadOnlyList<string>> DistinctOf(Expression<Func<JobOrder, string?>> field)
        {
            var values = await (await Collection.DistinctAsync(new ExpressionFieldDefinition<JobOrder, string?>(field), filter, cancellationToken: cancellationToken))
                .ToListAsync(cancellationToken);

            return values
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => v!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        return new JobOrderFilterOptions(
            await DistinctOf(x => x.Category),
            await DistinctOf(x => x.OperationType),
            await DistinctOf(x => x.LocationName));
    }

    public async Task<string> GetNextJobOrderNoAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter(clientId)
            & Filter.Regex(x => x.JobOrderNo, new BsonRegularExpression($"^{Regex.Escape(NumberPrefix)}\\d+$", "i"));

        var numbers = await Collection.Find(filter).Project(x => x.JobOrderNo).ToListAsync(cancellationToken);

        var highest = numbers
            .Select(no => long.TryParse(no[NumberPrefix.Length..], out var n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max();

        return $"{NumberPrefix}{highest + 1:D6}";
    }

    public async Task<bool> JobOrderNoExistsAsync(string? clientId, string jobOrderNo, string? excludeId, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter(clientId)
            & NotDeleted
            & Filter.Regex(x => x.JobOrderNo, new BsonRegularExpression($"^{Regex.Escape(jobOrderNo.Trim())}$", "i"));

        if (!string.IsNullOrWhiteSpace(excludeId))
        {
            filter &= Filter.Ne(x => x.Id, excludeId);
        }

        return await Collection.Find(filter).Limit(1).AnyAsync(cancellationToken);
    }

    public Task<long> CountOpenByTemplateAsync(string templateId, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(
            Filter.Eq(x => x.TemplateId, templateId) & NotDeleted & Filter.Nin(x => x.Status, JobOrderStatuses.Closed),
            cancellationToken: cancellationToken);

    public async Task<IReadOnlyDictionary<string, long>> CountOpenByLocationAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var open = JobOrderStatuses.All.Except(JobOrderStatuses.Closed).ToArray();
        var filter = ClientFilter(clientId)
            & NotDeleted
            & Filter.In(x => x.Status, open)
            & Filter.Ne(x => x.LocationId, null)
            & Filter.Ne(x => x.LocationId, string.Empty);

        var locationIds = await Collection.Find(filter)
            .Project(x => x.LocationId)
            .ToListAsync(cancellationToken);

        return locationIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .GroupBy(id => id!.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => (long)group.Count(), StringComparer.OrdinalIgnoreCase);
    }

    public async Task<JobOrder?> FindByNoAsync(string? clientId, string jobOrderNo, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter(clientId)
            & NotDeleted
            & Filter.Regex(x => x.JobOrderNo, new BsonRegularExpression($"^{Regex.Escape(jobOrderNo.Trim())}$", "i"));

        return await Collection.Find(filter).FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<JobOrder>> GetByTemplateIdsAsync(
        string? clientId, IReadOnlyCollection<string> templateIds, DateTime since, CancellationToken cancellationToken = default)
    {
        if (templateIds.Count == 0)
        {
            return [];
        }

        var filter = ClientFilter(clientId)
            & NotDeleted
            & Filter.In(x => x.TemplateId, templateIds)
            & (Filter.Gte(x => x.CreatedAt, since) | Filter.Gte(x => x.ActualEndDate, since) | Filter.Nin(x => x.Status, JobOrderStatuses.Closed));

        return await Collection.Find(filter).ToListAsync(cancellationToken);
    }

    public async Task<bool> SoftDeleteAsync(string id, string? deletedBy, CancellationToken cancellationToken = default)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return false;
        }

        var result = await Collection.UpdateOneAsync(Filter.Eq(x => x.Id, id) & NotDeleted, DeleteUpdate(deletedBy), cancellationToken: cancellationToken);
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
            Filter.In(x => x.Id, validIds) & ClientFilter(clientId) & NotDeleted,
            DeleteUpdate(deletedBy),
            cancellationToken: cancellationToken);

        return result.IsAcknowledged ? result.ModifiedCount : 0;
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        // The first three keep the names and keys the earlier Job Master code created on this collection;
        // MongoDB refuses the same keys under a new name.
        var indexes = new[]
        {
            new CreateIndexModel<JobOrder>(
                Builders<JobOrder>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.JobOrderNo),
                new CreateIndexOptions { Name = "ix_job_master_client_reference" }),

            new CreateIndexModel<JobOrder>(
                Builders<JobOrder>.IndexKeys.Ascending(x => x.AssetId),
                new CreateIndexOptions { Name = "ix_job_master_asset" }),

            new CreateIndexModel<JobOrder>(
                Builders<JobOrder>.IndexKeys.Ascending(x => x.Status).Ascending(x => x.Priority),
                new CreateIndexOptions { Name = "ix_job_master_status_priority" }),

            new CreateIndexModel<JobOrder>(
                Builders<JobOrder>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.CreatedAt),
                new CreateIndexOptions { Name = "ix_job_order_client_created" }),

            new CreateIndexModel<JobOrder>(
                Builders<JobOrder>.IndexKeys.Ascending(x => x.TemplateId),
                new CreateIndexOptions { Name = "ix_job_order_template" })
        };

        await Collection.Indexes.CreateManyAsync(indexes, cancellationToken);
    }

    private static FilterDefinition<JobOrder> NotDeleted => Filter.Ne(x => x.IsDeleted, true);

    private static FilterDefinition<JobOrder> OverdueFilter(DateTime now) =>
        Filter.Lt(x => x.PlannedEndDate, now) & Filter.Nin(x => x.Status, JobOrderStatuses.Closed);

    private static FilterDefinition<JobOrder> BuildFilter(JobOrderQuery query, DateTime now)
    {
        var filters = new List<FilterDefinition<JobOrder>> { ClientFilter(query.ClientId), NotDeleted };

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(query.Search.Trim()), "i");

            filters.Add(Filter.Or(
                Filter.Regex(x => x.JobOrderNo, pattern),
                Filter.Regex(x => x.JobName, pattern),
                Filter.Regex(x => x.AssetId, pattern),
                Filter.Regex("linked_assets", pattern),
                Filter.Regex(x => x.TemplateCode, pattern),
                Filter.Regex(x => x.TemplateName, pattern),
                Filter.Regex(x => x.LocationName, pattern),
                Filter.Regex(x => x.LocationId, pattern)));
        }

        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            if (query.Status.Trim().Equals("overdue", StringComparison.OrdinalIgnoreCase))
            {
                filters.Add(OverdueFilter(now));
            }
            else
            {
                filters.Add(ExactText(x => x.Status, JobOrderStatuses.Normalize(query.Status) ?? query.Status));
            }
        }

        if (!string.IsNullOrWhiteSpace(query.OperationType)) filters.Add(ExactText(x => x.OperationType, query.OperationType));
        if (!string.IsNullOrWhiteSpace(query.Category)) filters.Add(ExactText(x => x.Category, query.Category));
        if (!string.IsNullOrWhiteSpace(query.Priority)) filters.Add(ExactText(x => x.Priority, query.Priority));
        if (!string.IsNullOrWhiteSpace(query.TemplateId)) filters.Add(Filter.Eq(x => x.TemplateId, query.TemplateId.Trim()));

        if (!string.IsNullOrWhiteSpace(query.AssetId))
        {
            filters.Add(Filter.Or(
                ExactText(x => x.AssetId, query.AssetId),
                Filter.Regex("linked_assets", new BsonRegularExpression($"^{Regex.Escape(query.AssetId.Trim())}$", "i"))));
        }

        if (query.CreatedFrom is { } from) filters.Add(Filter.Gte(x => x.CreatedAt, from.Date));
        if (query.CreatedTo is { } to) filters.Add(Filter.Lt(x => x.CreatedAt, to.Date.AddDays(1)));

        return Filter.And(filters);
    }

    private static FilterDefinition<JobOrder> ExactText(Expression<Func<JobOrder, object?>> field, string value) =>
        Filter.Regex(field, new BsonRegularExpression($"^{Regex.Escape(value.Trim())}$", "i"));

    private static FilterDefinition<JobOrder> ClientFilter(string? clientId) =>
        string.IsNullOrWhiteSpace(clientId) ? Filter.Empty : Filter.Eq(x => x.ClientId, clientId);

    private static UpdateDefinition<JobOrder> DeleteUpdate(string? deletedBy) =>
        Builders<JobOrder>.Update
            .Set(x => x.IsDeleted, true)
            .Set(x => x.DeletedAt, DateTime.UtcNow)
            .Set(x => x.UpdatedAt, DateTime.UtcNow)
            .Set(x => x.UpdatedBy, deletedBy);
}
