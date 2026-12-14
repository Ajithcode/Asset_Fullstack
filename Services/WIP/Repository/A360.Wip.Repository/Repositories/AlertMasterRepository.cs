using System.Text.RegularExpressions;
using A360.Repository.Repositories;
using A360.Wip.Domain.Entities;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Wip.Repository.Repositories;

/// <summary>Alerts store (collection alert_masters), scoped by client. Grid queries run in Mongo: alerts can be many.</summary>
public sealed class AlertMasterRepository : WipRepositoryBase<AlertMaster>,
    IAlertMasterRepository,
    IMongoIndexConfigurator
{
    public const string CollectionName = "alert_masters";

    public AlertMasterRepository(IMongoDatabase database)
        : base(database.GetCollection<AlertMaster>(CollectionName))
    {
    }

    public async Task<IReadOnlyCollection<AlertMaster>> GetByAssetIdAsync(string assetId, CancellationToken cancellationToken = default)
    {
        var filter = NotDeleted & (Filter.Eq(x => x.AssetId, assetId)
            | (Filter.Eq(x => x.RelatedType, "Asset") & Filter.Eq(x => x.RelatedId, assetId)));

        return await Collection.Find(filter).SortByDescending(x => x.CreatedAt).ToListAsync(cancellationToken);
    }

    public async Task<(IReadOnlyList<AlertMaster> Items, long Total)> SearchAsync(AlertQuery query, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var filter = Build(query);
        var total = await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);
        var items = await Collection.Find(filter).Sort(SortOf(query)).Skip((page - 1) * pageSize).Limit(pageSize).ToListAsync(cancellationToken);
        return (items, total);
    }

    public Task<long> CountAsync(AlertQuery query, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(Build(query), cancellationToken: cancellationToken);

    public async Task<IReadOnlyList<AlertMaster>> FindAllAsync(AlertQuery query, CancellationToken cancellationToken = default) =>
        await Collection.Find(Build(query)).Sort(SortOf(query)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<AlertMaster>> GetRecentOrOpenAsync(string? clientId, DateTime since, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter(clientId) & NotDeleted
            & (Filter.Gte(x => x.RaisedAt, since)
               | (Filter.Eq(x => x.RaisedAt, null) & Filter.Gte(x => x.CreatedAt, since))
               | Filter.Not(StatusIn([AlertStatuses.Resolved])));

        return await Collection.Find(filter).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<string>> GetDistinctLocationsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var values = await Collection.DistinctAsync(x => x.Location, ClientFilter(clientId) & NotDeleted, cancellationToken: cancellationToken);
        return (await values.ToListAsync(cancellationToken)).OfType<string>().Where(v => v.Trim().Length > 0).Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static FilterDefinition<AlertMaster> Build(AlertQuery q)
    {
        var filter = ClientFilter(q.ClientId) & NotDeleted;

        if (q.Statuses is { Count: > 0 })
        {
            filter &= StatusIn(q.Statuses);
        }

        if (!string.IsNullOrWhiteSpace(q.Category))
        {
            filter &= Exact("category", q.Category);
        }

        if (!string.IsNullOrWhiteSpace(q.Severity))
        {
            filter &= Exact("severity", q.Severity);
        }

        if (!string.IsNullOrWhiteSpace(q.RelatedType))
        {
            filter &= Exact("related_type", q.RelatedType);
        }

        if (!string.IsNullOrWhiteSpace(q.Location))
        {
            filter &= Exact("location", q.Location);
        }

        if (!string.IsNullOrWhiteSpace(q.Source))
        {
            filter &= Exact("source", q.Source);
        }

        if (!string.IsNullOrWhiteSpace(q.RuleId))
        {
            filter &= Filter.Eq(x => x.RuleId, q.RuleId.Trim());
        }

        if (q.From is { } from)
        {
            filter &= Filter.Gte(x => x.RaisedAt, from) | (Filter.Eq(x => x.RaisedAt, null) & Filter.Gte(x => x.CreatedAt, from));
        }

        if (q.To is { } to)
        {
            filter &= Filter.Lt(x => x.RaisedAt, to) | (Filter.Eq(x => x.RaisedAt, null) & Filter.Lt(x => x.CreatedAt, to));
        }

        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var regex = new BsonRegularExpression(Regex.Escape(q.Search.Trim()), "i");
            filter &= Filter.Or(
                Filter.Regex("alert_id", regex), Filter.Regex("title", regex), Filter.Regex("description", regex),
                Filter.Regex("related_to", regex), Filter.Regex("location", regex), Filter.Regex("rule_name", regex),
                Filter.Regex("alert_type", regex), Filter.Regex("asset_name", regex));
        }

        return filter;
    }

    /// <summary>Status match that also reads legacy / loosely written statuses (missing = Open).</summary>
    private static FilterDefinition<AlertMaster> StatusIn(IEnumerable<string> statuses)
    {
        var parts = new List<FilterDefinition<AlertMaster>>();

        foreach (var status in statuses.Select(AlertStatuses.Of).Distinct())
        {
            var spellings = status switch
            {
                AlertStatuses.Acknowledged => "^(acknowledged|ack)$",
                AlertStatuses.InProgress => "^(in[ _-]?progress|working)$",
                AlertStatuses.Resolved => "^(resolved|closed|done|inactive)$",
                _ => "^(open|active|new|raised)$"
            };

            parts.Add(Filter.Regex("status", new BsonRegularExpression(spellings, "i")));

            if (status == AlertStatuses.Open)
            {
                parts.Add(Filter.Eq(x => x.Status, null));
                parts.Add(Filter.Exists("status", false));
                parts.Add(Filter.Eq(x => x.Status, string.Empty));
            }
        }

        return Filter.Or(parts);
    }

    private static FilterDefinition<AlertMaster> Exact(string field, string value) =>
        Filter.Regex(field, new BsonRegularExpression($"^{Regex.Escape(value.Trim())}$", "i"));

    private static SortDefinition<AlertMaster> SortOf(AlertQuery q)
    {
        var sort = Builders<AlertMaster>.Sort;
        var field = q.SortField switch
        {
            "alertId" => "alert_id",
            "title" => "title",
            "category" => "category",
            "relatedTo" => "related_to",
            "location" => "location",
            "status" => "status",
            _ => "raised_at"
        };

        // Severity is sorted by rank in memory by the caller; in Mongo it falls back to time.
        var primary = q.Descending ? sort.Descending(field) : sort.Ascending(field);
        return sort.Combine(primary, sort.Descending("created_at"), sort.Descending("alert_id"));
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        var indexes = new[]
        {
            new CreateIndexModel<AlertMaster>(
                Builders<AlertMaster>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.AlertId),
                new CreateIndexOptions { Name = "ix_alert_master_client_reference" }),

            new CreateIndexModel<AlertMaster>(
                Builders<AlertMaster>.IndexKeys.Ascending(x => x.AssetId),
                new CreateIndexOptions { Name = "ix_alert_master_asset" }),

            new CreateIndexModel<AlertMaster>(
                Builders<AlertMaster>.IndexKeys.Ascending(x => x.AlertType),
                new CreateIndexOptions { Name = "ix_alert_master_type" }),

            new CreateIndexModel<AlertMaster>(
                Builders<AlertMaster>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Status).Descending(x => x.RaisedAt),
                new CreateIndexOptions { Name = "ix_alert_master_client_status_raised" }),

            new CreateIndexModel<AlertMaster>(
                Builders<AlertMaster>.IndexKeys.Ascending(x => x.RuleId),
                new CreateIndexOptions { Name = "ix_alert_master_rule" })
        };

        await Collection.Indexes.CreateManyAsync(indexes, cancellationToken);
    }
}

/// <summary>Alert rules (collection wip_alert_rules; the Tracking service has its own alert_rules).</summary>
public sealed class AlertRuleRepository : WipRepositoryBase<AlertRule>,
    IAlertRuleRepository,
    IMongoIndexConfigurator
{
    public const string CollectionName = "wip_alert_rules";

    public AlertRuleRepository(IMongoDatabase database)
        : base(database.GetCollection<AlertRule>(CollectionName))
    {
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        await Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<AlertRule>(
                Builders<AlertRule>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.RuleId),
                new CreateIndexOptions { Name = "ix_wip_alert_rule_client_rule" }),
            cancellationToken: cancellationToken);
}

/// <summary>Notification channel settings, one document per client (collection wip_alert_channel_settings).</summary>
public sealed class AlertChannelSettingsRepository : MongoRepository<AlertChannelSettings>, IAlertChannelSettingsRepository
{
    public const string CollectionName = "wip_alert_channel_settings";

    public AlertChannelSettingsRepository(IMongoDatabase database)
        : base(database.GetCollection<AlertChannelSettings>(CollectionName))
    {
    }

    public async Task<AlertChannelSettings?> GetForClientAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Collection.Find(x => x.ClientId == clientId && !x.IsDeleted).FirstOrDefaultAsync(cancellationToken);

    public async Task<AlertChannelSettings> SaveAsync(AlertChannelSettings settings, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(settings.Id))
        {
            return await CreateAsync(settings, cancellationToken);
        }

        await UpdateAsync(settings.Id, settings, cancellationToken);
        return settings;
    }
}
