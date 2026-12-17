using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.RbacSecurityEngine.AuditLog;

public sealed record RbacAuditQuery(
    string? ClientId,
    string? Category = null,
    string? Action = null,
    string? Outcome = null,
    string? Actor = null,
    string? Module = null,
    string? EntityType = null,
    string? EntityId = null,
    string? Search = null,
    DateTime? From = null,
    DateTime? To = null,
    int Limit = 200,
    int Skip = 0,
    string? Sort = null,
    bool Descending = true);

/// <summary>The Audit Logs tiles for a period.</summary>
public sealed record RbacAuditStats(long Total, long Successful, long FailedOrDenied, long UniqueUsers, long AdminActions, long SecurityEvents);

/// <summary>The audit trail: append-only (no update or delete here), one hash chain per client.</summary>
public sealed class RbacAuditRepository(IMongoDatabase database) : IMongoIndexConfigurator
{
    public const string CollectionName = "platform_rbac_audit_log";
    public const string CheckpointCollectionName = "platform_rbac_audit_checkpoints";

    /// <summary>Columns the log can be sorted by (Timestamp, User, Action, IP Address, Result).</summary>
    public static readonly string[] SortFields = ["at", "actor", "action", "ip_address", "outcome", "module", "category"];

    private IMongoCollection<RbacAuditEntry> Collection { get; } = database.GetCollection<RbacAuditEntry>(CollectionName);

    private IMongoCollection<RbacAuditCheckpoint> Checkpoints { get; } = database.GetCollection<RbacAuditCheckpoint>(CheckpointCollectionName);

    private static FilterDefinitionBuilder<RbacAuditEntry> F => Builders<RbacAuditEntry>.Filter;

    public static string ChainOf(string? clientId) => clientId ?? "";

    /// <summary>The newest entry of a chain, if any.</summary>
    public async Task<RbacAuditEntry?> LastAsync(string chain, CancellationToken cancellationToken = default) =>
        await Collection.Find(F.Eq(x => x.Chain, chain)).SortByDescending(x => x.Sequence).FirstOrDefaultAsync(cancellationToken);

    /// <summary>Appends the entry; false when another writer took its sequence number first (read the last entry and try again).</summary>
    public async Task<bool> TryAppendAsync(RbacAuditEntry entry, CancellationToken cancellationToken = default)
    {
        entry.Id ??= MongoObjectId.Create();
        try
        {
            await Collection.InsertOneAsync(entry, cancellationToken: cancellationToken);
            return true;
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    private static FilterDefinition<RbacAuditEntry> Filter(RbacAuditQuery query)
    {
        var filter = string.IsNullOrWhiteSpace(query.ClientId) ? F.Empty : F.Eq(x => x.ClientId, query.ClientId);
        if (!string.IsNullOrWhiteSpace(query.Category)) filter &= F.Regex(x => x.Category, MongoText.Exactly(query.Category));
        if (!string.IsNullOrWhiteSpace(query.Action)) filter &= F.Regex(x => x.Action, MongoText.Exactly(query.Action));
        if (!string.IsNullOrWhiteSpace(query.Outcome)) filter &= F.Regex(x => x.Outcome, MongoText.Exactly(query.Outcome));
        if (!string.IsNullOrWhiteSpace(query.Actor)) filter &= F.Regex(x => x.Actor, MongoText.Exactly(query.Actor));
        if (!string.IsNullOrWhiteSpace(query.Module)) filter &= F.Regex(x => x.Module, MongoText.Exactly(query.Module));
        if (!string.IsNullOrWhiteSpace(query.EntityType)) filter &= F.Regex(x => x.EntityType, MongoText.Exactly(query.EntityType));
        if (!string.IsNullOrWhiteSpace(query.EntityId)) filter &= F.Eq(x => x.EntityId, query.EntityId.Trim());
        if (query.From is { } from) filter &= F.Gte(x => x.At, from);
        if (query.To is { } to) filter &= F.Lt(x => x.At, to);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = MongoText.Containing(query.Search);
            filter &= F.Regex(x => x.EntityName, pattern) | F.Regex(x => x.Details, pattern) | F.Regex(x => x.Actor, pattern) | F.Regex(x => x.EntityId, pattern);
        }

        return filter;
    }

    /// <summary>Newest first unless the query sorts by another column.</summary>
    public async Task<IReadOnlyList<RbacAuditEntry>> SearchAsync(RbacAuditQuery query, CancellationToken cancellationToken = default) =>
        await Collection.Find(Filter(query)).Sort(SortOf(query)).Skip(Math.Max(0, query.Skip)).Limit(Math.Clamp(query.Limit, 1, 50000)).ToListAsync(cancellationToken);

    /// <summary>A page of the log and how many entries match in all.</summary>
    public async Task<(IReadOnlyList<RbacAuditEntry> Items, long Total)> PageAsync(RbacAuditQuery query, CancellationToken cancellationToken = default) =>
        (await SearchAsync(query, cancellationToken), await Collection.CountDocumentsAsync(Filter(query), cancellationToken: cancellationToken));

    private static SortDefinition<RbacAuditEntry> SortOf(RbacAuditQuery query)
    {
        var field = SortFields.FirstOrDefault(f => f.Equals(query.Sort?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "at";
        var sort = Builders<RbacAuditEntry>.Sort;
        var first = query.Descending ? sort.Descending(field) : sort.Ascending(field);
        return field == "at" ? sort.Combine(first, query.Descending ? sort.Descending(x => x.Sequence) : sort.Ascending(x => x.Sequence))
            : sort.Combine(first, sort.Descending(x => x.At), sort.Descending(x => x.Sequence));
    }

    /// <summary>
    /// The tiles: successful, failed / denied, distinct people (services left out), changes administrators made, and
    /// security events (denied or failed access checks and sign-ins, and locks).
    /// </summary>
    public async Task<RbacAuditStats> StatsAsync(RbacAuditQuery query, CancellationToken cancellationToken = default)
    {
        var filter = Filter(query);
        Task<long> Count(FilterDefinition<RbacAuditEntry> extra) => Collection.CountDocumentsAsync(filter & extra, cancellationToken: cancellationToken);
        var total = await Count(F.Empty);
        var successful = await Count(F.Eq(x => x.Outcome, RbacAuditOutcomes.Success));
        var admin = await Count(F.In(x => x.Category, RbacAuditCategories.Administrative));
        var security = await Count(
            (F.In(x => x.Category, new[] { RbacAuditCategories.Access, RbacAuditCategories.Authentication }) & F.Ne(x => x.Outcome, RbacAuditOutcomes.Success))
            | F.In(x => x.Action, new[] { "Locked", "LockedOut" }));
        var people = await Collection.Aggregate().Match(filter & F.Eq(x => x.ActorIsService, false))
            .Group(x => x.Actor, g => new { g.Key }).Count().FirstOrDefaultAsync(cancellationToken);
        return new RbacAuditStats(total, successful, total - successful, people?.Count ?? 0, admin, security);
    }

    /// <summary>The values a column holds (for filter lists), at most 500.</summary>
    public async Task<IReadOnlyList<string>> DistinctAsync(string? clientId, string field, CancellationToken cancellationToken = default)
    {
        var filter = string.IsNullOrWhiteSpace(clientId) ? F.Empty : F.Eq(x => x.ClientId, clientId);
        var values = await (await Collection.DistinctAsync<string?>(field, filter, cancellationToken: cancellationToken)).ToListAsync(cancellationToken);
        return values.OfType<string>().Where(v => v.Length > 0).Order(StringComparer.OrdinalIgnoreCase).Take(500).ToList();
    }

    /// <summary>The oldest entry still kept in a chain.</summary>
    public async Task<RbacAuditEntry?> FirstAsync(string chain, CancellationToken cancellationToken = default) =>
        await Collection.Find(F.Eq(x => x.Chain, chain)).SortBy(x => x.Sequence).FirstOrDefaultAsync(cancellationToken);

    /// <summary>The newest entry of a chain written before <paramref name="cutoff"/>.</summary>
    public async Task<RbacAuditEntry?> LastBeforeAsync(string chain, DateTime cutoff, CancellationToken cancellationToken = default) =>
        await Collection.Find(F.Eq(x => x.Chain, chain) & F.Lt(x => x.At, cutoff)).SortByDescending(x => x.Sequence).FirstOrDefaultAsync(cancellationToken);

    public async Task<RbacAuditCheckpoint?> CheckpointAsync(string chain, CancellationToken cancellationToken = default) =>
        await Checkpoints.Find(Builders<RbacAuditCheckpoint>.Filter.Eq(x => x.Chain, chain)).FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Removes a chain's entries up to and including <paramref name="throughSequence"/>, moving the checkpoint first so the
    /// chain stays verifiable even if the removal stops half way. Returns how many were removed.
    /// </summary>
    public async Task<long> PurgeThroughAsync(string chain, long throughSequence, string anchorHash, string by, DateTime at, CancellationToken cancellationToken = default)
    {
        var count = await Collection.CountDocumentsAsync(F.Eq(x => x.Chain, chain) & F.Lte(x => x.Sequence, throughSequence), cancellationToken: cancellationToken);
        if (count == 0)
        {
            return 0;
        }

        await Checkpoints.UpdateOneAsync(Builders<RbacAuditCheckpoint>.Filter.Eq(x => x.Chain, chain),
            Builders<RbacAuditCheckpoint>.Update.Set(x => x.FirstSequence, throughSequence + 1).Set(x => x.AnchorHash, anchorHash)
                .Inc(x => x.PurgedTotal, count).Set(x => x.LastPurgedAt, at).Set(x => x.LastPurgedBy, by),
            new UpdateOptions { IsUpsert = true }, cancellationToken);
        var result = await Collection.DeleteManyAsync(F.Eq(x => x.Chain, chain) & F.Lte(x => x.Sequence, throughSequence), cancellationToken);
        return result.DeletedCount;
    }

    public async Task<RbacAuditEntry?> GetAsync(string id, string? clientId, CancellationToken cancellationToken = default)
    {
        if (!MongoObjectId.IsValid(id)) return null;
        var filter = F.Eq(x => x.Id, id);
        if (!string.IsNullOrWhiteSpace(clientId)) filter &= F.Eq(x => x.ClientId, clientId);
        return await Collection.Find(filter).FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>A chain in sequence order, a page at a time (for verification).</summary>
    public async Task<IReadOnlyList<RbacAuditEntry>> ChainPageAsync(string chain, long afterSequence, int limit, CancellationToken cancellationToken = default) =>
        await Collection.Find(F.Eq(x => x.Chain, chain) & F.Gt(x => x.Sequence, afterSequence)).SortBy(x => x.Sequence).Limit(limit).ToListAsync(cancellationToken);

    public async Task<Dictionary<string, long>> CountByAsync(string? clientId, DateTime from, string field, CancellationToken cancellationToken = default)
    {
        var filter = F.Gte(x => x.At, from);
        if (!string.IsNullOrWhiteSpace(clientId)) filter &= F.Eq(x => x.ClientId, clientId);
        var rows = await Collection.Aggregate().Match(filter)
            .Group(new MongoDB.Bson.BsonDocument { ["_id"] = "$" + field, ["count"] = new MongoDB.Bson.BsonDocument("$sum", 1) }).ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r["_id"].IsBsonNull ? "" : r["_id"].ToString()!, r => r["count"].ToInt64());
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            // The chain's sequence numbers: one entry each, so two writers can't both append as number n.
            new CreateIndexModel<RbacAuditEntry>(
                Builders<RbacAuditEntry>.IndexKeys.Ascending(x => x.Chain).Ascending(x => x.Sequence),
                new CreateIndexOptions { Name = "ux_platform_rbac_audit_chain", Unique = true }),
            new CreateIndexModel<RbacAuditEntry>(
                Builders<RbacAuditEntry>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.At),
                new CreateIndexOptions { Name = "ix_platform_rbac_audit_at" }),
            new CreateIndexModel<RbacAuditEntry>(
                Builders<RbacAuditEntry>.IndexKeys.Ascending(x => x.EntityType).Ascending(x => x.EntityId),
                new CreateIndexOptions { Name = "ix_platform_rbac_audit_entity" }),
            new CreateIndexModel<RbacAuditEntry>(
                Builders<RbacAuditEntry>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Category).Descending(x => x.At),
                new CreateIndexOptions { Name = "ix_platform_rbac_audit_category" })
        ], cancellationToken);
}
