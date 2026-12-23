using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.IntegrationEngine.ErpIntegration;

public sealed record ErpPostingQuery(
    string? ClientId, string? ConnectorId = null, string? Status = null, string? DocumentType = null, string? SourceModule = null, string? SourceRecordId = null,
    string? Search = null, DateTime? From = null, DateTime? To = null, int Limit = 200);

/// <summary>Postings of one connector in a period.</summary>
public sealed record ErpPostingStats(string ConnectorId, long Posted, long Failed, long Pending, DateTime? LastPostedAt);

public sealed class ErpPostingRepository(IMongoDatabase database)
    : MongoRepository<ErpPosting>(database.GetCollection<ErpPosting>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_integration_erp_postings";

    private static FilterDefinitionBuilder<ErpPosting> F => Builders<ErpPosting>.Filter;

    public static FilterDefinition<ErpPosting> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<ErpPosting>> SearchAsync(ErpPostingQuery q, CancellationToken cancellationToken = default)
    {
        var query = Visible(q.ClientId);
        if (!string.IsNullOrWhiteSpace(q.ConnectorId)) query &= F.Eq(x => x.ConnectorId, q.ConnectorId);
        if (!string.IsNullOrWhiteSpace(q.Status)) query &= F.Regex(x => x.Status, MongoText.Exactly(q.Status));
        if (!string.IsNullOrWhiteSpace(q.DocumentType)) query &= F.Regex(x => x.DocumentType, MongoText.Exactly(q.DocumentType));
        if (!string.IsNullOrWhiteSpace(q.SourceModule)) query &= F.Regex(x => x.SourceModule, MongoText.Exactly(q.SourceModule));
        if (!string.IsNullOrWhiteSpace(q.SourceRecordId)) query &= F.Eq(x => x.SourceRecordId, q.SourceRecordId.Trim());
        if (q.From is { } from) query &= F.Gte(x => x.CreatedAt, from);
        if (q.To is { } to) query &= F.Lt(x => x.CreatedAt, to);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var pattern = MongoText.Containing(q.Search);
            query &= F.Regex(x => x.Number, pattern) | F.Regex(x => x.SourceReference, pattern) | F.Regex(x => x.ErpDocumentNumber, pattern)
                     | F.Regex(x => x.IdempotencyKey, pattern);
        }

        return await Find(query).SortByDescending(x => x.CreatedAt).Limit(Math.Clamp(q.Limit, 1, 1000)).ToListAsync(cancellationToken);
    }

    /// <summary>Per connector: postings made from <paramref name="from"/>, and when one was last posted.</summary>
    public async Task<IReadOnlyList<ErpPostingStats>> StatsByConnectorAsync(string? clientId, DateTime from, CancellationToken cancellationToken = default)
    {
        static BsonDocument When(params string[] statuses) =>
            new("$cond", new BsonArray { new BsonDocument("$in", new BsonArray { "$status", new BsonArray(statuses) }), 1, 0 });
        var rows = await Collection.Aggregate().Match(Visible(clientId) & F.Gte(x => x.CreatedAt, from)).Group(new BsonDocument
        {
            { "_id", "$connector_id" }, { "posted", new BsonDocument("$sum", When(ErpPostingStatus.Posted)) },
            { "failed", new BsonDocument("$sum", When(ErpPostingStatus.Failed)) },
            { "pending", new BsonDocument("$sum", When(ErpPostingStatus.Pending, ErpPostingStatus.Posting)) },
            { "last", new BsonDocument("$max", "$posted_at") }
        }).ToListAsync(cancellationToken);
        return rows.Select(r => new ErpPostingStats(r["_id"].ToString()!, r["posted"].ToInt64(), r["failed"].ToInt64(), r["pending"].ToInt64(),
            r["last"].IsBsonNull ? null : r["last"].ToUniversalTime())).ToList();
    }

    /// <summary>Documents the connector posted since a moment.</summary>
    public Task<long> CountPostedSinceAsync(string connectorId, DateTime since, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ConnectorId, connectorId) & F.Eq(x => x.Status, ErpPostingStatus.Posted)
                                       & F.Gte(x => x.PostedAt, since), cancellationToken: cancellationToken);

    public async Task<ErpPosting?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<ErpPosting?> GetByIdempotencyKeyAsync(string connectorId, string key, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.ConnectorId, connectorId) & F.Eq(x => x.IdempotencyKey, key)).FirstOrDefaultAsync(cancellationToken);

    /// <summary>Takes one posting due for a try (Pending, its time come; or Posting whose holder vanished) and marks it Posting until <paramref name="leaseUntil"/>.</summary>
    public async Task<ErpPosting?> ClaimDueAsync(DateTime now, DateTime leaseUntil, CancellationToken cancellationToken = default) =>
        await Collection.FindOneAndUpdateAsync(
            F.Eq(x => x.IsDeleted, false)
            & ((F.Eq(x => x.Status, ErpPostingStatus.Pending) & (F.Eq(x => x.NextAttemptAt, null) | F.Lte(x => x.NextAttemptAt, now)))
               | (F.Eq(x => x.Status, ErpPostingStatus.Posting) & F.Lt(x => x.LeaseUntil, now))),
            Builders<ErpPosting>.Update.Set(x => x.Status, ErpPostingStatus.Posting).Set(x => x.LeaseUntil, leaseUntil),
            new FindOneAndUpdateOptions<ErpPosting> { ReturnDocument = ReturnDocument.After, Sort = Builders<ErpPosting>.Sort.Ascending(x => x.NextAttemptAt) },
            cancellationToken);

    /// <summary>Takes this posting now (Pending at any time), if nobody holds it.</summary>
    public async Task<ErpPosting?> ClaimAsync(string id, DateTime now, DateTime leaseUntil, CancellationToken cancellationToken = default) =>
        await Collection.FindOneAndUpdateAsync(
            F.Eq(x => x.Id, id) & (F.Eq(x => x.Status, ErpPostingStatus.Pending) | (F.Eq(x => x.Status, ErpPostingStatus.Posting) & F.Lt(x => x.LeaseUntil, now))),
            Builders<ErpPosting>.Update.Set(x => x.Status, ErpPostingStatus.Posting).Set(x => x.LeaseUntil, leaseUntil),
            new FindOneAndUpdateOptions<ErpPosting> { ReturnDocument = ReturnDocument.After }, cancellationToken);

    public async Task<Dictionary<string, long>> CountByStatusAsync(string? clientId, string? connectorId, CancellationToken cancellationToken = default)
    {
        var match = new BsonDocument("is_deleted", false);
        if (!string.IsNullOrWhiteSpace(clientId)) match["client_id"] = clientId;
        if (!string.IsNullOrWhiteSpace(connectorId)) match["connector_id"] = connectorId;
        var rows = await Collection.Aggregate(PipelineDefinition<ErpPosting, BsonDocument>.Create(
        [
            new BsonDocument("$match", match),
            new BsonDocument("$group", new BsonDocument { ["_id"] = "$status", ["n"] = new BsonDocument("$sum", 1) })
        ]), cancellationToken: cancellationToken).ToListAsync(cancellationToken);
        var counts = ErpPostingStatus.All.ToDictionary(s => s, _ => 0L);
        foreach (var row in rows.Where(r => r["_id"].IsString)) counts[row["_id"].AsString] = row["n"].ToInt64();
        return counts;
    }

    /// <summary>Postings not yet finished (Pending or Posting) for the connector.</summary>
    public Task<long> CountOpenAsync(string connectorId, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ConnectorId, connectorId)
                                       & F.In(x => x.Status, [ErpPostingStatus.Pending, ErpPostingStatus.Posting]), cancellationToken: cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<ErpPosting>(Builders<ErpPosting>.IndexKeys.Ascending(x => x.ConnectorId).Ascending(x => x.IdempotencyKey),
                new CreateIndexOptions { Name = "ux_platform_integration_erp_posting_idempotency", Unique = true }),
            new CreateIndexModel<ErpPosting>(Builders<ErpPosting>.IndexKeys.Ascending(x => x.Status).Ascending(x => x.NextAttemptAt),
                new CreateIndexOptions { Name = "ix_platform_integration_erp_posting_due" }),
            new CreateIndexModel<ErpPosting>(Builders<ErpPosting>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.CreatedAt),
                new CreateIndexOptions { Name = "ix_platform_integration_erp_posting_client" })
        ], cancellationToken);
}
