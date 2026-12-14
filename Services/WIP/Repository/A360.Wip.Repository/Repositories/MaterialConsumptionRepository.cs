using System.Linq.Expressions;
using System.Text.RegularExpressions;
using A360.Repository.Repositories;
using A360.Wip.Domain.Entities;
using MongoDB.Bson;
using MongoDB.Driver;
using MaterialConsumptionEntity = A360.Wip.Domain.Entities.MaterialConsumption;

namespace A360.Wip.Repository.Repositories;

/// <summary>Material Consumption store (collection material_consumptions, also read by Report Analytics).</summary>
public sealed class MaterialConsumptionRepository : MongoRepository<MaterialConsumptionEntity>,
    IMaterialConsumptionRepository,
    IMongoIndexConfigurator
{
    public const string CollectionName = "material_consumptions";

    private static readonly FilterDefinitionBuilder<MaterialConsumptionEntity> Filter = Builders<MaterialConsumptionEntity>.Filter;

    private static readonly Dictionary<string, Expression<Func<MaterialConsumptionEntity, object>>> SortFields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["consumptionRef"] = x => x.ConsumptionRef!,
        ["jobOrder"] = x => x.JobOrderNo!,
        ["process"] = x => x.ProcessName!,
        ["materialCount"] = x => x.Lines.Count,
        ["totalCost"] = x => x.TotalCost,
        ["consumedBy"] = x => x.ConsumedByName!,
        ["consumedOn"] = x => x.ConsumedOn!,
        ["status"] = x => x.Status!,
        ["createdAt"] = x => x.CreatedAt!
    };

    public MaterialConsumptionRepository(IMongoDatabase database)
        : base(database.GetCollection<MaterialConsumptionEntity>(CollectionName))
    {
    }

    public async Task<IReadOnlyCollection<MaterialConsumptionEntity>> GetByAssetIdAsync(string assetId, CancellationToken cancellationToken = default) =>
        await Collection.Find(Filter.Eq(x => x.AssetId, assetId) & Filter.Ne(x => x.IsDeleted, true)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyCollection<MaterialConsumptionEntity>> GetByJobIdAsync(string jobId, CancellationToken cancellationToken = default) =>
        await Collection.Find(Filter.Eq(x => x.JobId, jobId) & Filter.Ne(x => x.IsDeleted, true)).ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<MaterialConsumptionEntity> Items, long Total)> SearchAsync(
        MaterialConsumptionQuery query,
        string? sortBy,
        bool descending,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var filter = BuildFilter(query);
        var total = await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);

        // Default: newest reference first, as the grid opens.
        var key = string.IsNullOrWhiteSpace(sortBy) ? "consumptionRef" : sortBy;
        var desc = string.IsNullOrWhiteSpace(sortBy) || descending;
        var field = SortFields.GetValueOrDefault(key) ?? SortFields["consumptionRef"];

        var sort = desc
            ? Builders<MaterialConsumptionEntity>.Sort.Descending(field).Descending(x => x.Id)
            : Builders<MaterialConsumptionEntity>.Sort.Ascending(field).Ascending(x => x.Id);

        var items = await Collection
            .Find(filter, new FindOptions { Collation = new Collation("en", strength: CollationStrength.Secondary, numericOrdering: true) })
            .Sort(sort)
            .Skip((page - 1) * pageSize)
            .Limit(pageSize)
            .ToListAsync(cancellationToken);

        return (items, total);
    }

    public async Task<MaterialConsumptionSummary> GetSummaryAsync(MaterialConsumptionQuery query, CancellationToken cancellationToken = default)
    {
        var rows = await Collection
            .Find(BuildFilter(query with { Status = null }))
            .Project(x => new { x.Status, x.TotalCost })
            .ToListAsync(cancellationToken);

        long CountOf(string status) => rows.LongCount(r => string.Equals(r.Status, status, StringComparison.OrdinalIgnoreCase));

        return new MaterialConsumptionSummary(
            rows.Count,
            CountOf(MaterialConsumptionStatuses.Posted),
            CountOf(MaterialConsumptionStatuses.Pending),
            CountOf(MaterialConsumptionStatuses.Rejected),
            Math.Round(rows.Where(r => r.Status == MaterialConsumptionStatuses.Posted).Sum(r => r.TotalCost), 2));
    }

    public async Task<MaterialConsumptionFilterOptions> GetFilterOptionsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter(clientId) & Filter.Ne(x => x.IsDeleted, true);

        async Task<IReadOnlyList<string>> DistinctOf(FieldDefinition<MaterialConsumptionEntity, string?> field, IEnumerable<string> defaults)
        {
            var values = await (await Collection.DistinctAsync(field, filter, cancellationToken: cancellationToken)).ToListAsync(cancellationToken);

            return defaults
                .Concat(values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        return new MaterialConsumptionFilterOptions(
            await DistinctOf(new ExpressionFieldDefinition<MaterialConsumptionEntity, string?>(x => x.ProcessName), MaterialConsumptionDefaults.Processes),
            await DistinctOf(new ExpressionFieldDefinition<MaterialConsumptionEntity, string?>(x => x.LocationName), []),
            await DistinctOf(new StringFieldDefinition<MaterialConsumptionEntity, string?>("lines.material_name"), []));
    }

    public async Task<string> GetNextRefAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var prefix = MaterialConsumptionDefaults.RefPrefix;
        var filter = ClientFilter(clientId)
            & Filter.Regex(x => x.ConsumptionRef, new BsonRegularExpression($"^{Regex.Escape(prefix)}\\d+$", "i"));

        var refs = await Collection.Find(filter).Project(x => x.ConsumptionRef).ToListAsync(cancellationToken);

        var highest = refs
            .Select(r => int.TryParse(r![prefix.Length..], out var n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max();

        return $"{prefix}{highest + 1:D6}";
    }

    public async Task<bool> SoftDeleteAsync(string id, string? deletedBy, CancellationToken cancellationToken = default)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return false;
        }

        var result = await Collection.UpdateOneAsync(
            Filter.Eq(x => x.Id, id) & Filter.Ne(x => x.IsDeleted, true),
            Builders<MaterialConsumptionEntity>.Update
                .Set(x => x.IsDeleted, true)
                .Set(x => x.DeletedAt, DateTime.UtcNow)
                .Set(x => x.UpdatedAt, DateTime.UtcNow)
                .Set(x => x.UpdatedBy, deletedBy),
            cancellationToken: cancellationToken);

        return result.IsAcknowledged && result.ModifiedCount > 0;
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        var indexes = new[]
        {
            new CreateIndexModel<MaterialConsumptionEntity>(
                Builders<MaterialConsumptionEntity>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.MaterialId),
                new CreateIndexOptions { Name = "ix_material_consumption_client_reference" }),

            new CreateIndexModel<MaterialConsumptionEntity>(
                Builders<MaterialConsumptionEntity>.IndexKeys.Ascending(x => x.AssetId),
                new CreateIndexOptions { Name = "ix_material_consumption_asset" }),

            new CreateIndexModel<MaterialConsumptionEntity>(
                Builders<MaterialConsumptionEntity>.IndexKeys.Ascending(x => x.JobId),
                new CreateIndexOptions { Name = "ix_material_consumption_job" }),

            new CreateIndexModel<MaterialConsumptionEntity>(
                Builders<MaterialConsumptionEntity>.IndexKeys.Ascending(x => x.TaskId),
                new CreateIndexOptions { Name = "ix_material_consumption_task" }),

            // Only records created through the consumption screen have a reference; older rows do not.
            new CreateIndexModel<MaterialConsumptionEntity>(
                Builders<MaterialConsumptionEntity>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ConsumptionRef),
                new CreateIndexOptions<MaterialConsumptionEntity>
                {
                    Name = "ux_material_consumption_client_ref",
                    Unique = true,
                    PartialFilterExpression = Filter.Type(x => x.ConsumptionRef, BsonType.String) & Filter.Eq(x => x.IsDeleted, false)
                }),

            new CreateIndexModel<MaterialConsumptionEntity>(
                Builders<MaterialConsumptionEntity>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Status).Descending(x => x.ConsumedOn),
                new CreateIndexOptions { Name = "ix_material_consumption_client_status_date" })
        };

        await Collection.Indexes.CreateManyAsync(indexes, cancellationToken);
    }

    private static FilterDefinition<MaterialConsumptionEntity> BuildFilter(MaterialConsumptionQuery query)
    {
        var filters = new List<FilterDefinition<MaterialConsumptionEntity>> { ClientFilter(query.ClientId), Filter.Ne(x => x.IsDeleted, true) };

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(query.Search.Trim()), "i");

            filters.Add(Filter.Or(
                Filter.Regex(x => x.ConsumptionRef, pattern),
                Filter.Regex(x => x.JobOrderNo, pattern),
                Filter.Regex(x => x.JobOrderName, pattern),
                Filter.Regex("lines.material_name", pattern),
                Filter.Regex("lines.material_code", pattern)));
        }

        if (!string.IsNullOrWhiteSpace(query.JobOrderId)) filters.Add(Filter.Eq(x => x.JobId, query.JobOrderId.Trim()));
        if (!string.IsNullOrWhiteSpace(query.Process)) filters.Add(Filter.Or(Filter.Eq(x => x.ProcessMasterId, query.Process.Trim()), ExactText(x => x.ProcessName, query.Process)));
        if (!string.IsNullOrWhiteSpace(query.Location)) filters.Add(Filter.Or(Filter.Eq(x => x.LocationId, query.Location.Trim()), ExactText(x => x.LocationName, query.Location)));
        if (query.From is { } from) filters.Add(Filter.Gte(x => x.ConsumedOn, from));
        if (query.To is { } to) filters.Add(Filter.Lt(x => x.ConsumedOn, to));
        if (!string.IsNullOrWhiteSpace(query.Status)) filters.Add(ExactText(x => x.Status, query.Status));

        return Filter.And(filters);
    }

    private static FilterDefinition<MaterialConsumptionEntity> ExactText(Expression<Func<MaterialConsumptionEntity, object?>> field, string value) =>
        Filter.Regex(field, new BsonRegularExpression($"^{Regex.Escape(value.Trim())}$", "i"));

    private static FilterDefinition<MaterialConsumptionEntity> ClientFilter(string? clientId) =>
        string.IsNullOrWhiteSpace(clientId) ? Filter.Empty : Filter.Eq(x => x.ClientId, clientId);
}
