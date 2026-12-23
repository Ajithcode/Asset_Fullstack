using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.IntegrationEngine.Apis;

public sealed record IntegrationCallLogQuery(
    string? ClientId, string? Direction = null, string? SystemCode = null, string? EndpointCode = null, string? Trigger = null, string? Reference = null,
    bool? Success = null, DateTime? From = null, DateTime? To = null, int Limit = 200);

public sealed record IntegrationCallFigures(string? SystemCode, string Direction, long Calls, long Failures, double AverageMs, DateTime? LastAt);

/// <summary>API calls in and out; kept <c>retentionDays</c> (TTL).</summary>
public sealed class IntegrationCallLogRepository(IMongoDatabase database, int retentionDays = 30) : IMongoIndexConfigurator
{
    public const string CollectionName = "platform_integration_call_logs";

    private IMongoCollection<IntegrationCallLog> Collection { get; } = database.GetCollection<IntegrationCallLog>(CollectionName);

    private static FilterDefinitionBuilder<IntegrationCallLog> F => Builders<IntegrationCallLog>.Filter;

    public Task AddAsync(IntegrationCallLog log, CancellationToken cancellationToken = default)
    {
        log.Id ??= MongoObjectId.Create();
        return Collection.InsertOneAsync(log, cancellationToken: cancellationToken);
    }

    private static FilterDefinition<IntegrationCallLog> Of(string? clientId) =>
        string.IsNullOrWhiteSpace(clientId) ? F.Empty : F.Eq(x => x.ClientId, clientId);

    public async Task<IReadOnlyList<IntegrationCallLog>> SearchAsync(IntegrationCallLogQuery q, CancellationToken cancellationToken = default)
    {
        var query = Of(q.ClientId);
        if (!string.IsNullOrWhiteSpace(q.Direction)) query &= F.Regex(x => x.Direction, MongoText.Exactly(q.Direction));
        if (!string.IsNullOrWhiteSpace(q.SystemCode)) query &= F.Regex(x => x.SystemCode, MongoText.Exactly(q.SystemCode));
        if (!string.IsNullOrWhiteSpace(q.EndpointCode)) query &= F.Regex(x => x.EndpointCode, MongoText.Exactly(q.EndpointCode));
        if (!string.IsNullOrWhiteSpace(q.Trigger)) query &= F.Regex(x => x.Trigger, MongoText.Exactly(q.Trigger));
        if (!string.IsNullOrWhiteSpace(q.Reference)) query &= F.Eq(x => x.Reference, q.Reference.Trim());
        if (q.Success is { } success) query &= F.Eq(x => x.Success, success);
        if (q.From is { } from) query &= F.Gte(x => x.At, from);
        if (q.To is { } to) query &= F.Lt(x => x.At, to);
        return await Collection.Find(query).SortByDescending(x => x.At).Limit(Math.Clamp(q.Limit, 1, 1000)).ToListAsync(cancellationToken);
    }

    /// <summary>Calls newest first, with how many there are in all. <paramref name="failed"/>: only failed (true) or successful (false) ones; <paramref name="busy"/>: failed because the system was busy (408, 429).</summary>
    public async Task<(IReadOnlyList<IntegrationCallLog> Items, long Total)> ListAsync(
        string? clientId, DateTime? from, DateTime? to, string? search, bool? failed, bool? busy, int limit, CancellationToken cancellationToken = default)
    {
        var query = Of(clientId);
        if (from is { } f) query &= F.Gte(x => x.At, f);
        if (to is { } t) query &= F.Lt(x => x.At, t);
        if (failed is { } bad) query &= F.Eq(x => x.Success, !bad);
        if (busy is { } waiting) query &= waiting ? F.In(x => x.StatusCode, new int?[] { 408, 429 }) : F.Nin(x => x.StatusCode, new int?[] { 408, 429 });
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Url, pattern) | F.Regex(x => x.SystemCode, pattern) | F.Regex(x => x.EndpointCode, pattern) | F.Regex(x => x.Error, pattern)
                     | F.Regex(x => x.Reference, pattern);
        }

        var total = await Collection.CountDocumentsAsync(query, cancellationToken: cancellationToken);
        return (limit <= 0 ? [] : await Collection.Find(query).SortByDescending(x => x.At).Limit(limit).ToListAsync(cancellationToken), total);
    }

    public async Task<IntegrationCallLog?> GetAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Collection.Find(Of(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>Calls, failures and average time per system and direction since <paramref name="since"/>.</summary>
    public async Task<IReadOnlyList<IntegrationCallFigures>> FiguresAsync(string? clientId, DateTime since, CancellationToken cancellationToken = default)
    {
        var match = new BsonDocument("at", new BsonDocument("$gte", since));
        if (!string.IsNullOrWhiteSpace(clientId)) match["client_id"] = clientId;
        var rows = await Collection.Aggregate(PipelineDefinition<IntegrationCallLog, BsonDocument>.Create(
        [
            new BsonDocument("$match", match),
            new BsonDocument("$group", new BsonDocument
            {
                ["_id"] = new BsonDocument { ["system"] = "$system_code", ["direction"] = "$direction" },
                ["calls"] = new BsonDocument("$sum", 1),
                ["failures"] = new BsonDocument("$sum", new BsonDocument("$cond", new BsonArray { "$success", 0, 1 })),
                ["avg"] = new BsonDocument("$avg", "$duration_ms"),
                ["last"] = new BsonDocument("$max", "$at")
            }),
            new BsonDocument("$sort", new BsonDocument("calls", -1))
        ]), cancellationToken: cancellationToken).ToListAsync(cancellationToken);

        return rows.Select(r =>
        {
            var id = r["_id"].AsBsonDocument;
            return new IntegrationCallFigures(
                id.GetValue("system", BsonNull.Value).IsString ? id["system"].AsString : null, id.GetValue("direction", "").ToString()!,
                r["calls"].ToInt64(), r["failures"].ToInt64(), Math.Round(r["avg"].IsBsonNull ? 0 : r["avg"].ToDouble(), 1),
                r["last"].IsValidDateTime ? r["last"].ToUniversalTime() : null);
        }).ToList();
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        await IntegrationTtl.EnsureAsync<IntegrationCallLog>(database, CollectionName, "ttl_platform_integration_call_log", "at", retentionDays, cancellationToken);
        await Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<IntegrationCallLog>(Builders<IntegrationCallLog>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.At),
                new CreateIndexOptions { Name = "ix_platform_integration_call_log_client_at" }),
            new CreateIndexModel<IntegrationCallLog>(Builders<IntegrationCallLog>.IndexKeys.Ascending(x => x.Reference),
                new CreateIndexOptions { Name = "ix_platform_integration_call_log_reference", Sparse = true })
        ], cancellationToken);
    }
}

internal static class IntegrationTtl
{
    /// <summary>Creates the TTL index on <paramref name="field"/>, or changes its expiry when the setting changed.</summary>
    public static async Task EnsureAsync<T>(IMongoDatabase database, string collectionName, string indexName, string field, int days, CancellationToken cancellationToken)
    {
        var expireAfter = TimeSpan.FromDays(Math.Max(1, days));
        try
        {
            await database.GetCollection<T>(collectionName).Indexes.CreateOneAsync(new CreateIndexModel<T>(
                Builders<T>.IndexKeys.Ascending(field), new CreateIndexOptions { Name = indexName, ExpireAfter = expireAfter }), cancellationToken: cancellationToken);
        }
        catch (MongoCommandException exception) when (exception.Code is 85 or 86)  // IndexOptionsConflict / IndexKeySpecsConflict
        {
            await database.RunCommandAsync<BsonDocument>(new BsonDocument
            {
                ["collMod"] = collectionName,
                ["index"] = new BsonDocument { ["name"] = indexName, ["expireAfterSeconds"] = (long)expireAfter.TotalSeconds }
            }, cancellationToken: cancellationToken);
        }
    }
}
