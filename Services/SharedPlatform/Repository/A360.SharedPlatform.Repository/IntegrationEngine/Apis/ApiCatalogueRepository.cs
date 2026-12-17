using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.IntegrationEngine.Apis;

public sealed record ApiCatalogueQuery(
    string? ClientId, string? Module = null, string? Method = null, string? Status = null, string? Search = null, int Skip = 0, int Limit = 10);

/// <summary>The API Catalogue: APIs Asset360 offers to others.</summary>
public sealed class ApiCatalogueRepository(IMongoDatabase database)
    : MongoRepository<ApiCatalogueEntry>(database.GetCollection<ApiCatalogueEntry>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_integration_api_catalogue";

    private static FilterDefinitionBuilder<ApiCatalogueEntry> F => Builders<ApiCatalogueEntry>.Filter;

    public static FilterDefinition<ApiCatalogueEntry> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    private static FilterDefinition<ApiCatalogueEntry> Filter(ApiCatalogueQuery q)
    {
        var query = Visible(q.ClientId);
        if (!string.IsNullOrWhiteSpace(q.Module)) query &= F.Regex(x => x.Module, MongoText.Exactly(q.Module));
        if (!string.IsNullOrWhiteSpace(q.Method)) query &= F.Regex(x => x.Method, MongoText.Exactly(q.Method));
        if (!string.IsNullOrWhiteSpace(q.Status)) query &= F.Regex(x => x.Status, MongoText.Exactly(q.Status));
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var pattern = MongoText.Containing(q.Search);
            query &= F.Regex(x => x.Name, pattern) | F.Regex(x => x.Path, pattern) | F.Regex(x => x.Module, pattern) | F.Regex(x => x.Code, pattern)
                     | F.Regex(x => x.Description, pattern);
        }

        return query;
    }

    public async Task<(IReadOnlyList<ApiCatalogueEntry> Items, long Total)> PageAsync(ApiCatalogueQuery q, CancellationToken cancellationToken = default)
    {
        var filter = Filter(q);
        var total = await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);
        var items = await Find(filter).SortBy(x => x.Module).ThenBy(x => x.Name).Skip(Math.Max(0, q.Skip)).Limit(Math.Clamp(q.Limit, 1, 5000)).ToListAsync(cancellationToken);
        return (items, total);
    }

    public async Task<IReadOnlyList<ApiCatalogueEntry>> AllAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId)).SortBy(x => x.Module).ThenBy(x => x.Name).ToListAsync(cancellationToken);

    public async Task<ApiCatalogueEntry?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<ApiCatalogueEntry?> FindAsync(string idOrCode, string? clientId, CancellationToken cancellationToken = default) =>
        await GetVisibleAsync(idOrCode, clientId, cancellationToken)
        ?? await Find(Visible(clientId) & F.Regex(x => x.Code, MongoText.Exactly(idOrCode))).FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> CodeTakenAsync(string code, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Code, MongoText.Exactly(code));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    /// <summary>Another entry with the same method, path and version.</summary>
    public async Task<ApiCatalogueEntry?> SameRouteAsync(string method, string path, string version, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId) & F.Eq(x => x.ClientId, clientId) & F.Eq(x => x.Method, method) & F.Regex(x => x.Path, MongoText.Exactly(path))
                    & F.Regex(x => x.Version, MongoText.Exactly(version));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).FirstOrDefaultAsync(cancellationToken);
    }

    public Task SetLastTestedAsync(string id, DateTime at, CancellationToken cancellationToken = default) =>
        Collection.UpdateOneAsync(F.Eq(x => x.Id, id), Builders<ApiCatalogueEntry>.Update.Set(x => x.LastTestedAt, at), cancellationToken: cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<ApiCatalogueEntry>(Builders<ApiCatalogueEntry>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
                new CreateIndexOptions<ApiCatalogueEntry>
                {
                    Name = "ux_platform_integration_api_catalogue_code", Unique = true, Collation = new Collation("en", strength: CollationStrength.Secondary),
                    PartialFilterExpression = new BsonDocument("is_deleted", false)
                }),
            new CreateIndexModel<ApiCatalogueEntry>(Builders<ApiCatalogueEntry>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Module).Ascending(x => x.Name),
                new CreateIndexOptions { Name = "ix_platform_integration_api_catalogue_module" })
        ], cancellationToken);
}

/// <summary>Who calls Asset360's APIs.</summary>
public sealed class ApiConsumerRepository(IMongoDatabase database)
    : MongoRepository<ApiConsumer>(database.GetCollection<ApiConsumer>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_integration_api_consumers";

    private static FilterDefinitionBuilder<ApiConsumer> F => Builders<ApiConsumer>.Filter;

    public static FilterDefinition<ApiConsumer> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<ApiConsumer>> SearchAsync(string? clientId, string? status, string? type, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(type)) query &= F.Regex(x => x.Type, MongoText.Exactly(type));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Name, pattern) | F.Regex(x => x.Code, pattern) | F.Regex(x => x.Organization, pattern) | F.Regex(x => x.ClientIdentifier, pattern);
        }

        return await Find(query).SortBy(x => x.Name).ToListAsync(cancellationToken);
    }

    public async Task<ApiConsumer?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<ApiConsumer?> ByIdentifierAsync(string identifier, string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId) & (F.Regex(x => x.ClientIdentifier, MongoText.Exactly(identifier)) | F.Regex(x => x.Code, MongoText.Exactly(identifier))))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> CodeTakenAsync(string code, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Code, MongoText.Exactly(code));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    public Task<long> CountActiveAsync(string? clientId, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(Visible(clientId) & F.Eq(x => x.Status, ApiConsumerStatus.Active), cancellationToken: cancellationToken);

    /// <summary>Consumers allowed to use an API (listed by code, or allowed every API).</summary>
    public Task<long> CountForApiAsync(string? clientId, string apiCode, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(Visible(clientId) & F.Eq(x => x.Status, ApiConsumerStatus.Active)
                                       & (F.Size(x => x.ApiCodes, 0) | F.AnyEq(x => x.ApiCodes, apiCode)), cancellationToken: cancellationToken);

    public Task<long> CountNamingApiAsync(string? clientId, string apiCode, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(Visible(clientId) & F.AnyEq(x => x.ApiCodes, apiCode), cancellationToken: cancellationToken);

    public Task TouchAsync(string id, DateTime at, CancellationToken cancellationToken = default) =>
        Collection.UpdateOneAsync(F.Eq(x => x.Id, id), Builders<ApiConsumer>.Update.Max(x => x.LastCallAt, at), cancellationToken: cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<ApiConsumer>(
            Builders<ApiConsumer>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
            new CreateIndexOptions<ApiConsumer>
            {
                Name = "ux_platform_integration_api_consumer_code", Unique = true, Collation = new Collation("en", strength: CollationStrength.Secondary),
                PartialFilterExpression = new BsonDocument("is_deleted", false)
            }), cancellationToken: cancellationToken);
}

/// <summary>Daily calls per catalogue API.</summary>
public sealed record ApiUsageTotals(long Calls, long Failures, long TotalDurationMs)
{
    public double? SuccessRate => Calls == 0 ? null : Math.Round(100.0 * (Calls - Failures) / Calls, 2);

    public long? AverageMs => Calls == 0 ? null : TotalDurationMs / Calls;
}

public sealed record ApiUsagePoint(DateTime Day, long Calls, long Failures, long TotalDurationMs);

public sealed class ApiUsageRepository(IMongoDatabase database) : IMongoIndexConfigurator
{
    public const string CollectionName = "platform_integration_api_usage";

    private readonly IMongoCollection<ApiUsageDay> _collection = database.GetCollection<ApiUsageDay>(CollectionName);

    private static FilterDefinitionBuilder<ApiUsageDay> F => Builders<ApiUsageDay>.Filter;

    private static FilterDefinition<ApiUsageDay> Period(string? clientId, DateTime from, DateTime to, string? apiId)
    {
        var query = F.Gte(x => x.Day, from) & F.Lt(x => x.Day, to);
        if (!string.IsNullOrWhiteSpace(clientId)) query &= F.Eq(x => x.ClientId, clientId);
        if (!string.IsNullOrWhiteSpace(apiId)) query &= F.Eq(x => x.ApiId, apiId);
        return query;
    }

    /// <summary>Adds reported calls to the API's day (one document per API, day and consumer).</summary>
    public Task AddAsync(string? clientId, string apiId, string apiCode, DateTime day, string consumer, long calls, long failures, long durationMs,
        CancellationToken cancellationToken = default) =>
        _collection.UpdateOneAsync(
            F.Eq(x => x.ClientId, clientId) & F.Eq(x => x.ApiId, apiId) & F.Eq(x => x.Day, day) & F.Eq(x => x.Consumer, consumer),
            Builders<ApiUsageDay>.Update.SetOnInsert(x => x.ApiCode, apiCode).Inc(x => x.Calls, calls).Inc(x => x.Failures, failures)
                .Inc(x => x.TotalDurationMs, durationMs),
            new UpdateOptions { IsUpsert = true }, cancellationToken);

    public async Task<ApiUsageTotals> TotalsAsync(string? clientId, DateTime from, DateTime to, string? apiId = null, CancellationToken cancellationToken = default)
    {
        var row = await _collection.Aggregate().Match(Period(clientId, from, to, apiId)).Group(new BsonDocument
        {
            { "_id", BsonNull.Value }, { "calls", new BsonDocument("$sum", "$calls") }, { "failures", new BsonDocument("$sum", "$failures") },
            { "ms", new BsonDocument("$sum", "$total_duration_ms") }
        }).FirstOrDefaultAsync(cancellationToken);
        return row is null ? new ApiUsageTotals(0, 0, 0) : new ApiUsageTotals(row["calls"].ToInt64(), row["failures"].ToInt64(), row["ms"].ToInt64());
    }

    /// <summary>Calls per day in the period (days without calls are left out).</summary>
    public async Task<IReadOnlyList<ApiUsagePoint>> DailyAsync(string? clientId, DateTime from, DateTime to, string? apiId = null, CancellationToken cancellationToken = default)
    {
        var rows = await _collection.Aggregate().Match(Period(clientId, from, to, apiId)).Group(new BsonDocument
        {
            { "_id", "$day" }, { "calls", new BsonDocument("$sum", "$calls") }, { "failures", new BsonDocument("$sum", "$failures") },
            { "ms", new BsonDocument("$sum", "$total_duration_ms") }
        }).Sort(new BsonDocument("_id", 1)).ToListAsync(cancellationToken);
        return rows.Select(r => new ApiUsagePoint(r["_id"].ToUniversalTime(), r["calls"].ToInt64(), r["failures"].ToInt64(), r["ms"].ToInt64())).ToList();
    }

    /// <summary>Distinct consumers that called in the period.</summary>
    public async Task<long> ConsumersAsync(string? clientId, DateTime from, DateTime to, CancellationToken cancellationToken = default) =>
        (await _collection.DistinctAsync(x => x.Consumer, Period(clientId, from, to, null) & F.Ne(x => x.Consumer, ""), cancellationToken: cancellationToken)).ToList().Count;

    public Task DeleteForApiAsync(string apiId, CancellationToken cancellationToken = default) => _collection.DeleteManyAsync(F.Eq(x => x.ApiId, apiId), cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        _collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<ApiUsageDay>(Builders<ApiUsageDay>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ApiId).Ascending(x => x.Day).Ascending(x => x.Consumer),
                new CreateIndexOptions { Name = "ux_platform_integration_api_usage_day", Unique = true }),
            new CreateIndexModel<ApiUsageDay>(Builders<ApiUsageDay>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Day),
                new CreateIndexOptions { Name = "ix_platform_integration_api_usage_client_day" })
        ], cancellationToken);
}

/// <summary>Test calls made from the catalogue; kept 90 days.</summary>
public sealed class ApiTestCallRepository(IMongoDatabase database) : IMongoIndexConfigurator
{
    public const string CollectionName = "platform_integration_api_test_calls";

    private readonly IMongoCollection<ApiTestCall> _collection = database.GetCollection<ApiTestCall>(CollectionName);

    public Task AddAsync(ApiTestCall call, CancellationToken cancellationToken = default) => _collection.InsertOneAsync(call, cancellationToken: cancellationToken);

    public async Task<IReadOnlyList<ApiTestCall>> RecentAsync(string? clientId, string? apiId, int limit, CancellationToken cancellationToken = default)
    {
        var f = Builders<ApiTestCall>.Filter;
        var query = f.Empty;
        if (!string.IsNullOrWhiteSpace(clientId)) query &= f.Eq(x => x.ClientId, clientId);
        if (!string.IsNullOrWhiteSpace(apiId)) query &= f.Eq(x => x.ApiId, apiId);
        return await _collection.Find(query).SortByDescending(x => x.At).Limit(Math.Clamp(limit, 1, 200)).ToListAsync(cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        _collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<ApiTestCall>(Builders<ApiTestCall>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ApiId).Descending(x => x.At),
                new CreateIndexOptions { Name = "ix_platform_integration_api_test_api" }),
            new CreateIndexModel<ApiTestCall>(Builders<ApiTestCall>.IndexKeys.Ascending(x => x.At),
                new CreateIndexOptions { Name = "ttl_platform_integration_api_test", ExpireAfter = TimeSpan.FromDays(90) })
        ], cancellationToken);
}
