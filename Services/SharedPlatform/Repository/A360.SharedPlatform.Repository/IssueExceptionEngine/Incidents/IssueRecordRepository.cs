using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.IssueExceptionEngine.Incidents;

/// <param name="Statuses">Any of these statuses (empty = all).</param>
/// <param name="Stage">Records at this stage.</param>
/// <param name="ToClose">Records waiting for closure: resolved, or with closure details, and not closed.</param>
public sealed record IssueRecordQuery(
    string? ClientId, string? Type = null, string? Category = null, string? Priority = null, IReadOnlyCollection<string>? Statuses = null,
    string? Stage = null, string? AssignedTo = null, string? Search = null, bool ToClose = false, bool ActiveOnly = false,
    string? SourceModule = null, string? SourceId = null);

public sealed record IssueOccurrence(string Id, string Asset, string? AssetId, string Category, DateTime At);

public sealed class IssueRecordRepository(IMongoDatabase database)
    : MongoRepository<IssueRecord>(database.GetCollection<IssueRecord>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_issue_records";

    private static FilterDefinitionBuilder<IssueRecord> F => Builders<IssueRecord>.Filter;

    /// <summary>Not deleted, and the client's own when a client is given.</summary>
    public static FilterDefinition<IssueRecord> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public static FilterDefinition<IssueRecord> Filter(IssueRecordQuery query)
    {
        var filter = Visible(query.ClientId);
        if (!string.IsNullOrWhiteSpace(query.Type)) filter &= F.Regex(x => x.Type, MongoText.Exactly(query.Type));
        if (!string.IsNullOrWhiteSpace(query.Category)) filter &= F.Regex(x => x.Category, MongoText.Exactly(query.Category));
        if (!string.IsNullOrWhiteSpace(query.Priority)) filter &= F.Regex(x => x.Priority, MongoText.Exactly(query.Priority));
        if (query.Statuses is { Count: > 0 } statuses) filter &= F.In(x => x.Status, statuses);
        if (!string.IsNullOrWhiteSpace(query.Stage)) filter &= F.Eq(x => x.Stage, query.Stage);
        if (!string.IsNullOrWhiteSpace(query.AssignedTo)) filter &= F.Regex("assigned_to.key", MongoText.Exactly(query.AssignedTo));
        if (!string.IsNullOrWhiteSpace(query.SourceModule)) filter &= F.Regex(x => x.SourceModule, MongoText.Exactly(query.SourceModule));
        if (!string.IsNullOrWhiteSpace(query.SourceId)) filter &= F.Eq(x => x.SourceId, query.SourceId);
        if (query.ActiveOnly) filter &= F.Nin(x => x.Status, [IssueStatus.Closed, IssueStatus.Cancelled]);
        if (query.ToClose)
            filter &= F.Ne(x => x.Status, IssueStatus.Cancelled) & F.Ne(x => x.Status, IssueStatus.Closed)
                      & (F.Eq(x => x.Status, IssueStatus.Resolved) | F.Ne(x => x.Closure, null));
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = MongoText.Containing(query.Search);
            filter &= F.Regex(x => x.Number, pattern) | F.Regex(x => x.Title, pattern) | F.Regex(x => x.Asset, pattern)
                      | F.Regex(x => x.Location, pattern) | F.Regex(x => x.Category, pattern) | F.Regex("assigned_to.name", pattern);
        }

        return filter;
    }

    /// <summary>One page (1-based), newest first, and how many match.</summary>
    public async Task<(IReadOnlyList<IssueRecord> Items, long Total)> PageAsync(IssueRecordQuery query, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var filter = Filter(query);
        var total = await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);
        var items = await Find(filter).SortByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Limit(pageSize).ToListAsync(cancellationToken);
        return (items, total);
    }

    public async Task<IReadOnlyList<IssueRecord>> SearchAsync(IssueRecordQuery query, int limit = 500, CancellationToken cancellationToken = default) =>
        await Find(Filter(query)).SortByDescending(x => x.CreatedAt).Limit(Math.Clamp(limit, 1, 2000)).ToListAsync(cancellationToken);

    /// <summary>Records per status (for the cards), optionally of one type.</summary>
    public async Task<Dictionary<string, int>> CountByStatusAsync(string? clientId, string? type, CancellationToken cancellationToken = default)
    {
        var filter = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(type)) filter &= F.Regex(x => x.Type, MongoText.Exactly(type));
        return (await Find(filter).Project(x => x.Status).ToListAsync(cancellationToken))
            .GroupBy(s => s ?? IssueStatus.Open).ToDictionary(g => g.Key, g => g.Count());
    }

    /// <summary>Active records past their resolution target.</summary>
    public async Task<long> CountOverdueAsync(string? clientId, string? type, DateTime now, CancellationToken cancellationToken = default)
    {
        var filter = Visible(clientId) & F.Nin(x => x.Status, [IssueStatus.Closed, IssueStatus.Cancelled, IssueStatus.Resolved]) & F.Lt(x => x.DueAt, now);
        if (!string.IsNullOrWhiteSpace(type)) filter &= F.Regex(x => x.Type, MongoText.Exactly(type));
        return await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);
    }

    public async Task<IssueRecord?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>By id or by number (INC-100478).</summary>
    public async Task<IssueRecord?> FindAsync(string idOrNumber, string? clientId, CancellationToken cancellationToken = default)
    {
        var value = idOrNumber.Trim();
        return await GetVisibleAsync(value, clientId, cancellationToken)
               ?? await Find(Visible(clientId) & F.Regex(x => x.Number, MongoText.Exactly(value))).FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>Replaces the record only if nobody changed it since it was read (same UpdatedAt); false when someone did.</summary>
    public async Task<bool> ReplaceIfUnchangedAsync(IssueRecord record, DateTime? readUpdatedAt, CancellationToken cancellationToken = default)
    {
        var result = await Collection.ReplaceOneAsync(F.Eq(x => x.Id, record.Id) & F.Eq(x => x.UpdatedAt, readUpdatedAt), record, cancellationToken: cancellationToken);
        return result.ModifiedCount == 1;
    }

    /// <summary>A page of the records, newest first (created in [from, to), or only one, when given), and how many there are.</summary>
    public async Task<(IReadOnlyList<IssueRecord> Items, long Total)> BoardAsync(
        string? clientId, string? id, DateTime? from, DateTime? to, int skip, int limit, CancellationToken cancellationToken = default)
    {
        if (id is not null && !MongoDB.Bson.ObjectId.TryParse(id, out _)) return ([], 0);
        var filter = Visible(clientId);
        if (id is not null) filter &= F.Eq(x => x.Id, id);
        if (from is { } start) filter &= F.Gte(x => x.CreatedAt, start);
        if (to is { } end) filter &= F.Lt(x => x.CreatedAt, end);
        var total = await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);
        return (await Find(filter).SortByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Skip(skip).Limit(limit).ToListAsync(cancellationToken), total);
    }

    /// <summary>What went wrong with which asset, and when (to see whether a problem came back); cancelled records don't count.</summary>
    public async Task<IReadOnlyList<IssueOccurrence>> OccurrencesAsync(string? clientId, CancellationToken cancellationToken = default) =>
        (await Find(Visible(clientId) & F.Ne(x => x.Asset, null) & F.Ne(x => x.Status, IssueStatus.Cancelled))
            .Project(x => new { x.Id, x.Asset, x.AssetId, x.Category, x.CreatedAt }).ToListAsync(cancellationToken))
        .Where(x => x.CreatedAt is not null).Select(x => new IssueOccurrence(x.Id, x.Asset!, x.AssetId, x.Category, x.CreatedAt!.Value)).ToList();

    /// <summary>Work not resolved whose next escalation level is due: close to the target (2) or past it (3).</summary>
    public async Task<IReadOnlyList<IssueRecord>> EscalationsDueAsync(DateTime now, DateTime warnUntil, int limit, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.In(x => x.Status, [IssueStatus.Open, IssueStatus.InProgress, IssueStatus.PendingAction])
                   & ((F.Lt(x => x.DueAt, warnUntil) & F.Lt(x => x.EscalationLevel, 2)) | (F.Lte(x => x.DueAt, now) & F.Lt(x => x.EscalationLevel, 3))))
            .SortBy(x => x.DueAt).Limit(limit).ToListAsync(cancellationToken);

    /// <summary>Puts the level on the record, unless it is there already or the target moved meanwhile.</summary>
    public async Task<bool> SetEscalationAsync(string id, int level, DateTime? dueAt, IssueHistoryEntry entry, CancellationToken cancellationToken = default) =>
        (await Collection.UpdateOneAsync(F.Eq(x => x.Id, id) & F.Lt(x => x.EscalationLevel, level) & F.Eq(x => x.DueAt, dueAt),
            Builders<IssueRecord>.Update.Set(x => x.EscalationLevel, level).Push(x => x.History, entry), cancellationToken: cancellationToken)).ModifiedCount == 1;

    public Task AddHistoryAsync(string id, IssueHistoryEntry entry, CancellationToken cancellationToken = default) =>
        Collection.UpdateOneAsync(F.Eq(x => x.Id, id), Builders<IssueRecord>.Update.Push(x => x.History, entry), cancellationToken: cancellationToken);

    /// <summary>Locations already used (merged into the location options).</summary>
    public async Task<IReadOnlyList<string>> LocationsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        using var cursor = await Collection.DistinctAsync(x => x.Location, Visible(clientId) & F.Ne(x => x.Location, null), cancellationToken: cancellationToken);
        return (await cursor.ToListAsync(cancellationToken)).Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l!).ToList();
    }

    /// <summary>Distinct categories already used (merged into the category options).</summary>
    public async Task<IReadOnlyList<string>> CategoriesAsync(string? clientId, CancellationToken cancellationToken = default) =>
        (await Collection.DistinctAsync(x => x.Category, Visible(clientId), cancellationToken: cancellationToken).Result.ToListAsync(cancellationToken))
        .Where(c => !string.IsNullOrWhiteSpace(c)).ToList();

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<IssueRecord>(
                Builders<IssueRecord>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Number),
                new CreateIndexOptions<IssueRecord> { Name = "ux_platform_issue_record_number", Unique = true, PartialFilterExpression = F.Eq(x => x.IsDeleted, false) }),
            new CreateIndexModel<IssueRecord>(
                Builders<IssueRecord>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Type).Ascending(x => x.Status).Descending(x => x.CreatedAt),
                new CreateIndexOptions { Name = "ix_platform_issue_record_list" }),
            new CreateIndexModel<IssueRecord>(
                Builders<IssueRecord>.IndexKeys.Ascending(x => x.SourceModule).Ascending(x => x.SourceId),
                new CreateIndexOptions { Name = "ix_platform_issue_record_source" }),
            new CreateIndexModel<IssueRecord>(
                Builders<IssueRecord>.IndexKeys.Ascending(x => x.Status).Ascending(x => x.DueAt),
                new CreateIndexOptions { Name = "ix_platform_issue_record_due" })
        ], cancellationToken);
}
