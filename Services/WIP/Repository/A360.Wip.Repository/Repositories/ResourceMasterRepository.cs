using System.Linq.Expressions;
using System.Text.RegularExpressions;
using A360.Repository.Repositories;
using A360.Wip.Domain.Entities;
using MongoDB.Bson;
using MongoDB.Driver;
using ResourceMasterEntity = A360.Wip.Domain.Entities.ResourceMaster;

namespace A360.Wip.Repository.Repositories;

/// <summary>Resource Management store (collection resource_masters), scoped by client.</summary>
public sealed class ResourceMasterRepository : MongoRepository<ResourceMasterEntity>,
    IResourceMasterRepository,
    IMongoIndexConfigurator
{
    public const string CollectionName = "resource_masters";

    private static readonly FilterDefinitionBuilder<ResourceMasterEntity> Filter = Builders<ResourceMasterEntity>.Filter;

    private static readonly Dictionary<string, Expression<Func<ResourceMasterEntity, object>>> SortFields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["resourceId"] = x => x.ResourceId,
        ["resourceName"] = x => x.ResourceName,
        ["resourceType"] = x => x.ResourceType!,
        ["category"] = x => x.Category!,
        ["roleSkill"] = x => x.RoleSkill!,
        ["location"] = x => x.LocationName!,
        ["availability"] = x => x.AvailabilityStatus!,
        ["utilization"] = x => x.UtilizationPercent,
        ["hourlyRate"] = x => x.CostPerHour!,
        ["status"] = x => x.Status!,
        ["createdAt"] = x => x.CreatedAt!
    };

    public ResourceMasterRepository(IMongoDatabase database)
        : base(database.GetCollection<ResourceMasterEntity>(CollectionName))
    {
    }

    public async Task<IReadOnlyCollection<ResourceMasterEntity>> GetByAssetIdAsync(string assetId, CancellationToken cancellationToken = default) =>
        await Collection.Find(Filter.Eq(x => x.AssetId, assetId) & NotDeleted).ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<ResourceMasterEntity> Items, long Total)> SearchAsync(
        ResourceMasterQuery query,
        string? sortBy,
        bool descending,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var filter = BuildFilter(query);
        var total = await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);

        var field = SortFields.GetValueOrDefault(sortBy ?? string.Empty) ?? SortFields["resourceId"];
        var sort = descending
            ? Builders<ResourceMasterEntity>.Sort.Descending(field).Descending(x => x.Id)
            : Builders<ResourceMasterEntity>.Sort.Ascending(field).Ascending(x => x.Id);

        var items = await Collection
            .Find(filter, new FindOptions { Collation = new Collation("en", strength: CollationStrength.Secondary, numericOrdering: true) })
            .Sort(sort)
            .Skip((page - 1) * pageSize)
            .Limit(pageSize)
            .ToListAsync(cancellationToken);

        return (items, total);
    }

    public async Task<ResourceMasterSummary> GetSummaryAsync(ResourceMasterQuery query, CancellationToken cancellationToken = default)
    {
        var rows = await Collection
            .Find(BuildFilter(query with { Status = null, Availability = null }))
            .Project(x => new { x.Status, x.AvailabilityStatus, x.ResourceType })
            .ToListAsync(cancellationToken);

        bool Is(string? value, string expected) => string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);

        return new ResourceMasterSummary(
            rows.Count,
            rows.LongCount(r => Is(r.Status, ResourceStatuses.Active)),
            rows.LongCount(r => Is(r.Status, ResourceStatuses.Inactive)),
            rows.LongCount(r => Is(r.AvailabilityStatus, ResourceAvailability.OnLeave)),
            rows.LongCount(r => Is(r.AvailabilityStatus, ResourceAvailability.OnJob)),
            rows.LongCount(r => Is(r.AvailabilityStatus, ResourceAvailability.InMaintenance)),
            ResourceTypes.All.ToDictionary(t => t, t => rows.LongCount(r => Is(r.ResourceType, t))),
            ResourceAvailability.All.ToDictionary(a => a, a => rows.LongCount(r => Is(r.AvailabilityStatus, a))));
    }

    public async Task<ResourceMasterFilterOptions> GetFilterOptionsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var rows = await Collection
            .Find(ClientFilter(clientId) & NotDeleted)
            .Project(x => new { x.ResourceType, x.Category, x.DepartmentName, x.LocationName, x.RoleSkill })
            .ToListAsync(cancellationToken);

        static IReadOnlyList<string> Merge(IEnumerable<string> defaults, IEnumerable<string?> values) =>
            defaults
                .Concat(values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

        var byType = ResourceTypes.All.ToDictionary(
            type => type,
            type => Merge(ResourceTypes.Categories[type], rows.Where(r => string.Equals(r.ResourceType, type, StringComparison.OrdinalIgnoreCase)).Select(r => r.Category)));

        return new ResourceMasterFilterOptions(
            byType,
            Merge(byType.Values.SelectMany(v => v), rows.Select(r => r.Category)),
            Merge(ResourceDefaults.Departments, rows.Select(r => r.DepartmentName)),
            Merge([], rows.Select(r => r.LocationName)),
            Merge([], rows.Select(r => r.RoleSkill)));
    }

    public async Task<bool> ResourceIdExistsAsync(string? clientId, string resourceId, string? excludeId, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter(clientId)
            & NotDeleted
            & Filter.Regex(x => x.ResourceId, new BsonRegularExpression($"^{Regex.Escape(resourceId.Trim())}$", "i"));

        if (!string.IsNullOrWhiteSpace(excludeId))
        {
            filter &= Filter.Ne(x => x.Id, excludeId);
        }

        return await Collection.Find(filter).Limit(1).AnyAsync(cancellationToken);
    }

    public async Task<ResourceMasterEntity?> FindLinkedAsync(string? clientId, string? employeeId, string? assetId, string? excludeId, CancellationToken cancellationToken = default)
    {
        var links = new List<FilterDefinition<ResourceMasterEntity>>();

        if (!string.IsNullOrWhiteSpace(employeeId)) links.Add(Filter.Eq(x => x.EmployeeId, employeeId.Trim()));
        if (!string.IsNullOrWhiteSpace(assetId)) links.Add(Filter.Eq(x => x.AssetId, assetId.Trim()));

        if (links.Count == 0)
        {
            return null;
        }

        var filter = ClientFilter(clientId) & NotDeleted & Filter.Or(links);

        if (!string.IsNullOrWhiteSpace(excludeId))
        {
            filter &= Filter.Ne(x => x.Id, excludeId);
        }

        return await Collection.Find(filter).FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<string> GetNextResourceIdAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var prefix = ResourceDefaults.IdPrefix;
        var filter = ClientFilter(clientId)
            & Filter.Regex(x => x.ResourceId, new BsonRegularExpression($"^{Regex.Escape(prefix)}\\d+$", "i"));

        var ids = await Collection.Find(filter).Project(x => x.ResourceId).ToListAsync(cancellationToken);

        var highest = ids
            .Select(id => int.TryParse(id[prefix.Length..], out var n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max();

        return $"{prefix}{highest + 1:D3}";
    }

    public async Task<bool> SoftDeleteAsync(string id, string? deletedBy, CancellationToken cancellationToken = default)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return false;
        }

        var result = await Collection.UpdateOneAsync(
            Filter.Eq(x => x.Id, id) & NotDeleted,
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
            Filter.In(x => x.Id, validIds) & ClientFilter(clientId) & NotDeleted,
            DeleteUpdate(deletedBy),
            cancellationToken: cancellationToken);

        return result.IsAcknowledged ? result.ModifiedCount : 0;
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        // Resource ids are kept unique in code: older rows may already share one, so no unique index here.
        var indexes = new[]
        {
            new CreateIndexModel<ResourceMasterEntity>(
                Builders<ResourceMasterEntity>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ResourceId),
                new CreateIndexOptions { Name = "ix_resource_master_client_reference" }),

            new CreateIndexModel<ResourceMasterEntity>(
                Builders<ResourceMasterEntity>.IndexKeys.Ascending(x => x.AssetId),
                new CreateIndexOptions { Name = "ix_resource_master_asset" }),

            new CreateIndexModel<ResourceMasterEntity>(
                Builders<ResourceMasterEntity>.IndexKeys.Ascending(x => x.DepartmentId),
                new CreateIndexOptions { Name = "ix_resource_master_department" }),

            new CreateIndexModel<ResourceMasterEntity>(
                Builders<ResourceMasterEntity>.IndexKeys.Ascending(x => x.AvailabilityStatus),
                new CreateIndexOptions { Name = "ix_resource_master_availability" }),

            new CreateIndexModel<ResourceMasterEntity>(
                Builders<ResourceMasterEntity>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.EmployeeId),
                new CreateIndexOptions { Name = "ix_resource_master_client_employee" })
        };

        await Collection.Indexes.CreateManyAsync(indexes, cancellationToken);
    }

    private static readonly FilterDefinition<ResourceMasterEntity> NotDeleted = Filter.Ne(x => x.IsDeleted, true);

    private static FilterDefinition<ResourceMasterEntity> BuildFilter(ResourceMasterQuery query)
    {
        var filters = new List<FilterDefinition<ResourceMasterEntity>> { ClientFilter(query.ClientId), NotDeleted };

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(query.Search.Trim()), "i");

            filters.Add(Filter.Or(
                Filter.Regex(x => x.ResourceName, pattern),
                Filter.Regex(x => x.ResourceId, pattern),
                Filter.Regex(x => x.RoleSkill, pattern),
                Filter.Regex(x => x.Category, pattern),
                Filter.Regex("skill_set", pattern)));
        }

        if (!string.IsNullOrWhiteSpace(query.ResourceType)) filters.Add(ExactText(x => x.ResourceType, query.ResourceType));
        if (!string.IsNullOrWhiteSpace(query.Category)) filters.Add(ExactText(x => x.Category, query.Category));
        if (!string.IsNullOrWhiteSpace(query.Availability)) filters.Add(ExactText(x => x.AvailabilityStatus, query.Availability));
        if (!string.IsNullOrWhiteSpace(query.Status)) filters.Add(ExactText(x => x.Status, query.Status));

        if (!string.IsNullOrWhiteSpace(query.Location))
        {
            filters.Add(Filter.Or(Filter.Eq(x => x.LocationId, query.Location.Trim()), ExactText(x => x.LocationName, query.Location)));
        }

        return Filter.And(filters);
    }

    private static FilterDefinition<ResourceMasterEntity> ExactText(Expression<Func<ResourceMasterEntity, object?>> field, string value) =>
        Filter.Regex(field, new BsonRegularExpression($"^{Regex.Escape(value.Trim())}$", "i"));

    private static FilterDefinition<ResourceMasterEntity> ClientFilter(string? clientId) =>
        string.IsNullOrWhiteSpace(clientId) ? Filter.Empty : Filter.Eq(x => x.ClientId, clientId);

    private static UpdateDefinition<ResourceMasterEntity> DeleteUpdate(string? deletedBy) =>
        Builders<ResourceMasterEntity>.Update
            .Set(x => x.IsDeleted, true)
            .Set(x => x.DeletedAt, DateTime.UtcNow)
            .Set(x => x.UpdatedAt, DateTime.UtcNow)
            .Set(x => x.UpdatedBy, deletedBy);
}
