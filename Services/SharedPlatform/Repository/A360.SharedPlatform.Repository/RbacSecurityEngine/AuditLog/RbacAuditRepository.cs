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
    int Limit = 200);

/// <summary>The audit trail: append-only (no update or delete here), one hash chain per client.</summary>
public sealed class RbacAuditRepository(IMongoDatabase database) : IMongoIndexConfigurator
{
    public const string CollectionName = "platform_rbac_audit_log";

    private IMongoCollection<RbacAuditEntry> Collection { get; } = database.GetCollection<RbacAuditEntry>(CollectionName);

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

    /// <summary>Newest first.</summary>
    public async Task<IReadOnlyList<RbacAuditEntry>> SearchAsync(RbacAuditQuery query, CancellationToken cancellationToken = default) =>
        await Collection.Find(Filter(query)).SortByDescending(x => x.At).ThenByDescending(x => x.Sequence).Limit(Math.Clamp(query.Limit, 1, 50000)).ToListAsync(cancellationToken);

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
                new CreateIndexOptions { Name = "ix_platform_rbac_audit_entity" })
        ], cancellationToken);
}
