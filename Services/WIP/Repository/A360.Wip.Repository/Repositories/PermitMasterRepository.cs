using System.Linq.Expressions;
using System.Text.RegularExpressions;
using A360.Repository.Repositories;
using A360.Wip.Domain.Entities;
using MongoDB.Bson;
using MongoDB.Driver;
using PermitMasterEntity = A360.Wip.Domain.Entities.PermitMaster;

namespace A360.Wip.Repository.Repositories;

/// <summary>Permit / Compliance store (collection permit_masters), scoped by client.</summary>
public sealed class PermitMasterRepository : MongoRepository<PermitMasterEntity>,
    IPermitMasterRepository,
    IMongoIndexConfigurator
{
    public const string CollectionName = "permit_masters";

    private static readonly FilterDefinitionBuilder<PermitMasterEntity> Filter = Builders<PermitMasterEntity>.Filter;

    public PermitMasterRepository(IMongoDatabase database)
        : base(database.GetCollection<PermitMasterEntity>(CollectionName))
    {
    }

    public async Task<IReadOnlyCollection<PermitMasterEntity>> GetByAssetIdAsync(
        string assetId,
        CancellationToken cancellationToken = default)
    {
        return await Collection
            .Find((Filter.Eq(x => x.AssetId, assetId) | Filter.ElemMatch(x => x.Assets, a => a.AssetId == assetId || a.Code == assetId)) & NotDeleted)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<PermitMasterEntity>> GetByJobIdAsync(
        string jobId,
        CancellationToken cancellationToken = default)
    {
        return await Collection
            .Find((Filter.Eq(x => x.JobId, jobId) | Filter.Eq(x => x.JobOrderNo, jobId)) & NotDeleted)
            .ToListAsync(cancellationToken);
    }

    public async Task<(IReadOnlyList<PermitMasterEntity> Items, long Total)> SearchAsync(
        PermitQuery query, string? sortBy, bool? descending, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var filter = BuildFilter(query, includeStatus: true);
        var total = await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);

        var (field, defaultDescending) = SortField(sortBy);
        var desc = descending ?? defaultDescending;
        var sort = desc
            ? Builders<PermitMasterEntity>.Sort.Descending(field).Descending(x => x.PermitId)
            : Builders<PermitMasterEntity>.Sort.Ascending(field).Ascending(x => x.PermitId);

        var find = Collection.Find(filter, new FindOptions { Collation = new Collation("en", strength: CollationStrength.Secondary, numericOrdering: true) })
            .Sort(sort);

        if (pageSize < int.MaxValue)
        {
            find = find.Skip((page - 1) * pageSize).Limit(pageSize);
        }

        return (await find.ToListAsync(cancellationToken), total);
    }

    public async Task<PermitSummary> GetSummaryAsync(PermitQuery query, CancellationToken cancellationToken = default)
    {
        var baseFilter = BuildFilter(query with { Status = null }, includeStatus: false);

        Task<long> Count(FilterDefinition<PermitMasterEntity> extra) =>
            Collection.CountDocumentsAsync(baseFilter & extra, cancellationToken: cancellationToken);

        var now = query.Now;
        var total = await Count(Filter.Empty);
        var active = await Count(StatusFilter(PermitStatuses.Active, now));
        var expiring = await Count(StatusFilter(PermitStatuses.Active, now) & Filter.Lte(x => x.ValidTo, now.AddDays(7)));
        var expired = await Count(StatusFilter(PermitStatuses.Expired, now));
        var pending = await Count(StatusFilter(PermitStatuses.Pending, now));
        var inProgress = await Count(StatusFilter(PermitStatuses.InProgress, now));
        var closed = await Count(StatusFilter(PermitStatuses.Closed, now));

        var compliances = await Collection
            .Find(baseFilter & Filter.Ne(x => x.Status, PermitStatuses.Cancelled))
            .Project(x => x.CompliancePercent)
            .ToListAsync(cancellationToken);

        return new PermitSummary(
            total, active, expiring, expired, pending, inProgress, closed,
            compliances.Count == 0 ? null : Math.Round(compliances.Average(), 1));
    }

    public async Task<PermitFilterOptions> GetFilterOptionsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter(clientId) & NotDeleted;

        async Task<List<string>> Distinct(Expression<Func<PermitMasterEntity, string?>> field) =>
            (await Collection.Distinct(field, filter, cancellationToken: cancellationToken).ToListAsync(cancellationToken))
                .OfType<string>()
                .Where(v => v.Trim().Length > 0)
                .ToList();

        return new PermitFilterOptions(
            await Distinct(x => x.PermitType),
            await Distinct(x => x.ComplianceCategory),
            await Distinct(x => x.LocationName));
    }

    public async Task<string> GetNextPermitNoAsync(string? clientId, int year, CancellationToken cancellationToken = default)
    {
        var prefix = $"{PermitDefaults.NumberPrefix}{year}-";
        var filter = ClientFilter(clientId)
            & Filter.Regex(x => x.PermitId, new BsonRegularExpression($"^{Regex.Escape(prefix)}\\d+$", "i"));

        var numbers = await Collection.Find(filter).Project(x => x.PermitId).ToListAsync(cancellationToken);

        var highest = numbers
            .Select(n => int.TryParse(n[prefix.Length..], out var v) ? v : 0)
            .DefaultIfEmpty(0)
            .Max();

        return $"{prefix}{highest + 1:D4}";
    }

    public async Task<bool> PermitNoExistsAsync(string? clientId, string permitNo, string? excludeId, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter(clientId)
            & NotDeleted
            & Filter.Regex(x => x.PermitId, new BsonRegularExpression($"^{Regex.Escape(permitNo.Trim())}$", "i"));

        if (!string.IsNullOrWhiteSpace(excludeId))
        {
            filter &= Filter.Ne(x => x.Id, excludeId);
        }

        return await Collection.Find(filter).Limit(1).AnyAsync(cancellationToken);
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

    public async Task CreateIndexesAsync(
        CancellationToken cancellationToken = default)
    {
        var indexes = new[]
        {
            new CreateIndexModel<PermitMasterEntity>(
                Builders<PermitMasterEntity>.IndexKeys
                    .Ascending(x => x.ClientId)
                    .Ascending(x => x.PermitId),
                new CreateIndexOptions
                {
                    Name = "ix_permit_master_client_reference"
                }),

            new CreateIndexModel<PermitMasterEntity>(
                Builders<PermitMasterEntity>.IndexKeys
                    .Ascending(x => x.AssetId),
                new CreateIndexOptions
                {
                    Name = "ix_permit_master_asset"
                }),

            new CreateIndexModel<PermitMasterEntity>(
                Builders<PermitMasterEntity>.IndexKeys
                    .Ascending(x => x.JobId),
                new CreateIndexOptions
                {
                    Name = "ix_permit_master_job"
                }),

            new CreateIndexModel<PermitMasterEntity>(
                Builders<PermitMasterEntity>.IndexKeys
                    .Ascending(x => x.ClientId)
                    .Ascending(x => x.Status)
                    .Ascending(x => x.ValidTo),
                new CreateIndexOptions
                {
                    Name = "ix_permit_master_client_status_valid_to"
                })
        };

        await Collection.Indexes.CreateManyAsync(
            indexes,
            cancellationToken);
    }

    // ------------------------------------------------------------------ helpers

    private static FilterDefinition<PermitMasterEntity> NotDeleted => Filter.Ne(x => x.IsDeleted, true);

    private static FilterDefinition<PermitMasterEntity> ClientFilter(string? clientId) =>
        string.IsNullOrWhiteSpace(clientId) ? Filter.Empty : Filter.Eq(x => x.ClientId, clientId);

    private static UpdateDefinition<PermitMasterEntity> DeleteUpdate(string? deletedBy) =>
        Builders<PermitMasterEntity>.Update
            .Set(x => x.IsDeleted, true)
            .Set(x => x.DeletedAt, DateTime.UtcNow)
            .Set(x => x.UpdatedAt, DateTime.UtcNow)
            .Set(x => x.UpdatedBy, deletedBy);

    /// <summary>The shown status. Records with no status count as Pending.</summary>
    private static FilterDefinition<PermitMasterEntity> StatusFilter(string status, DateTime now)
    {
        var stored = status == PermitStatuses.Pending
            ? Filter.In(x => x.Status, [PermitStatuses.Pending, null, string.Empty])
            : Filter.Eq(x => x.Status, status);

        var lapsed = Filter.Lt(x => x.ValidTo, now);
        var open = Filter.In(x => x.Status, PermitStatuses.Open.Cast<string?>().Append(null).Append(string.Empty));

        return status switch
        {
            PermitStatuses.Expired => open & lapsed,
            _ when PermitStatuses.Open.Contains(status) => stored & Filter.Not(lapsed),
            _ => stored
        };
    }

    private static FilterDefinition<PermitMasterEntity> BuildFilter(PermitQuery query, bool includeStatus)
    {
        var filters = new List<FilterDefinition<PermitMasterEntity>> { ClientFilter(query.ClientId), NotDeleted };

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(query.Search.Trim()), "i");

            filters.Add(Filter.Or(
                Filter.Regex(x => x.PermitId, pattern),
                Filter.Regex(x => x.PermitTitle, pattern),
                Filter.Regex(x => x.JobOrderNo, pattern),
                Filter.Regex(x => x.JobName, pattern),
                Filter.Regex(x => x.LocationName, pattern),
                Filter.Regex(x => x.PermitType, pattern),
                Filter.Regex(x => x.PermitOwnerName, pattern)));
        }

        if (!string.IsNullOrWhiteSpace(query.PermitType))
        {
            filters.Add(Filter.Regex(x => x.PermitType, Exact(query.PermitType)));
        }

        if (!string.IsNullOrWhiteSpace(query.Category))
        {
            filters.Add(Filter.Regex(x => x.ComplianceCategory, Exact(query.Category)));
        }

        if (!string.IsNullOrWhiteSpace(query.Location))
        {
            filters.Add(Filter.Eq(x => x.LocationId, query.Location.Trim()) | Filter.Regex(x => x.LocationName, Exact(query.Location)));
        }

        if (!string.IsNullOrWhiteSpace(query.JobId))
        {
            filters.Add(Filter.Eq(x => x.JobId, query.JobId.Trim()) | Filter.Regex(x => x.JobOrderNo, Exact(query.JobId)));
        }

        if (query.From is { } from)
        {
            filters.Add(Filter.Gte(x => x.ValidFrom, from));
        }

        if (query.To is { } to)
        {
            filters.Add(to.TimeOfDay == TimeSpan.Zero ? Filter.Lt(x => x.ValidFrom, to.AddDays(1)) : Filter.Lte(x => x.ValidFrom, to));
        }

        if (includeStatus && !string.IsNullOrWhiteSpace(query.Status))
        {
            filters.Add(PermitStatuses.NormalizeFilter(query.Status) switch
            {
                PermitStatuses.Expiring => StatusFilter(PermitStatuses.Active, query.Now) & Filter.Lte(x => x.ValidTo, query.Now.AddDays(7)),
                { } status => StatusFilter(status, query.Now),
                // Not a known status: match nothing rather than ignore the filter.
                null => Filter.In(x => x.Id, Array.Empty<string>())
            });
        }

        return Filter.And(filters);
    }

    private static BsonRegularExpression Exact(string value) => new($"^{Regex.Escape(value.Trim())}$", "i");

    private static (FieldDefinition<PermitMasterEntity> Field, bool DefaultDescending) SortField(string? sortBy) =>
        sortBy?.Trim().ToLowerInvariant() switch
        {
            "permittitle" or "title" => ("permit_title", false),
            "permittype" or "type" => ("permit_type", false),
            "category" or "compliancecategory" => ("compliance_category", false),
            "joborderno" or "job" or "relatedjob" => ("job_order_no", false),
            "location" or "locationname" => ("location_name", false),
            "validfrom" => ("valid_from", false),
            "validto" or "validity" => ("valid_to", false),
            "status" => ("status", false),
            "compliance" => ("compliance_percent", false),
            "createdat" => ("created_at", true),
            _ => ("permit_id", true)
        };
}
