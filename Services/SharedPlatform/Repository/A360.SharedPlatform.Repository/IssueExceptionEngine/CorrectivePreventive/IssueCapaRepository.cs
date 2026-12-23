using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.IssueExceptionEngine.CorrectivePreventive;

/// <param name="Overdue">Not done and due before <see cref="Now"/>.</param>
public sealed record IssueCapaQuery(
    string? ClientId, string? CapaType = null, string? Priority = null, string? Status = null, string? Owner = null, string? RecordId = null,
    string? Search = null, bool Overdue = false, DateTime? Now = null);

public sealed class IssueCapaRepository(IMongoDatabase database)
    : MongoRepository<IssueCapa>(database.GetCollection<IssueCapa>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_issue_capas";

    private static FilterDefinitionBuilder<IssueCapa> F => Builders<IssueCapa>.Filter;

    private static readonly string[] Done = [IssueCapaStatus.Completed, IssueCapaStatus.Verified, IssueCapaStatus.Cancelled];

    public static FilterDefinition<IssueCapa> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    private static FilterDefinition<IssueCapa> Filter(IssueCapaQuery query)
    {
        var filter = Visible(query.ClientId);
        if (!string.IsNullOrWhiteSpace(query.CapaType)) filter &= F.Regex(x => x.CapaType, MongoText.Exactly(query.CapaType));
        if (!string.IsNullOrWhiteSpace(query.Priority)) filter &= F.Regex(x => x.Priority, MongoText.Exactly(query.Priority));
        if (!string.IsNullOrWhiteSpace(query.Status)) filter &= F.Regex(x => x.Status, MongoText.Exactly(query.Status));
        if (!string.IsNullOrWhiteSpace(query.Owner)) filter &= F.Regex("owner.key", MongoText.Exactly(query.Owner));
        if (!string.IsNullOrWhiteSpace(query.RecordId)) filter &= F.Eq("record.record_id", query.RecordId);
        if (query.Overdue) filter &= F.Nin(x => x.Status, Done) & F.Lt(x => x.DueDate, query.Now ?? DateTime.UtcNow);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = MongoText.Containing(query.Search);
            filter &= F.Regex(x => x.Number, pattern) | F.Regex(x => x.Title, pattern) | F.Regex("record.number", pattern)
                      | F.Regex("record.title", pattern) | F.Regex("record.asset", pattern);
        }

        return filter;
    }

    public async Task<(IReadOnlyList<IssueCapa> Items, long Total)> PageAsync(IssueCapaQuery query, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var filter = Filter(query);
        var total = await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);
        var items = await Find(filter).SortBy(x => x.DueDate).Skip((page - 1) * pageSize).Limit(pageSize).ToListAsync(cancellationToken);
        return (items, total);
    }

    /// <summary>Status and due date of every visible CAPA (for the cards).</summary>
    public async Task<IReadOnlyList<(string Status, DateTime DueDate)>> StatusesAsync(string? clientId, CancellationToken cancellationToken = default) =>
        (await Find(Visible(clientId)).Project(x => new { x.Status, x.DueDate }).ToListAsync(cancellationToken))
        .Select(x => (x.Status ?? IssueCapaStatus.Open, x.DueDate)).ToList();

    public async Task<IssueCapa?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<IReadOnlyList<IssueCapa>> ForRecordAsync(string recordId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq("record.record_id", recordId)).SortBy(x => x.CreatedAt).ToListAsync(cancellationToken);

    /// <summary>CAPAs per record id (for the Closure list's CAPA Status).</summary>
    public async Task<Dictionary<string, List<string>>> StatusesByRecordAsync(IEnumerable<string> recordIds, CancellationToken cancellationToken = default)
    {
        var ids = recordIds.Distinct().ToList();
        if (ids.Count == 0) return [];
        return (await Find(F.Eq(x => x.IsDeleted, false) & F.In("record.record_id", ids)).Project(x => new { RecordId = x.Record.RecordId, x.Status }).ToListAsync(cancellationToken))
            .GroupBy(x => x.RecordId).ToDictionary(g => g.Key, g => g.Select(x => x.Status ?? IssueCapaStatus.Open).ToList());
    }

    /// <summary>How many CAPAs the record has had (deleted ones too), for the next number.</summary>
    public async Task<long> CountForRecordAsync(string recordId, CancellationToken cancellationToken = default) =>
        await Collection.CountDocumentsAsync(F.Eq("record.record_id", recordId), cancellationToken: cancellationToken);

    public async Task<bool> NumberTakenAsync(string number, string? clientId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.ClientId, clientId) & F.Eq(x => x.Number, number)).AnyAsync(cancellationToken);

    /// <summary>Those of these records (for the board).</summary>
    public async Task<ILookup<string, IssueCapa>> ForRecordsAsync(IReadOnlyCollection<string> recordIds, CancellationToken cancellationToken = default) =>
        (await Find(F.Eq(x => x.IsDeleted, false) & F.In("record.record_id", recordIds)).SortBy(x => x.CreatedAt).ToListAsync(cancellationToken))
        .ToLookup(x => x.Record.RecordId);

    /// <summary>Adds a task without touching what others change at the same moment.</summary>
    public async Task<bool> AddTaskAsync(string id, IssueCapaTask task, int max, DateTime now, string by, CancellationToken cancellationToken = default) =>
        (await Collection.UpdateOneAsync(F.Eq(x => x.Id, id) & F.Eq(x => x.IsDeleted, false) & F.Exists($"tasks.{max - 1}", false),
            Builders<IssueCapa>.Update.Push(x => x.Tasks, task).Set(x => x.UpdatedAt, now).Set(x => x.UpdatedBy, by), cancellationToken: cancellationToken)).ModifiedCount == 1;

    /// <summary>Ticks a task off, or on again; false when it is so already.</summary>
    public async Task<bool> SetTaskDoneAsync(string id, string taskId, bool done, DateTime now, string by, CancellationToken cancellationToken = default) =>
        (await Collection.UpdateOneAsync(
            F.Eq(x => x.Id, id) & F.ElemMatch(x => x.Tasks, t => t.Id == taskId && t.Done != done),
            Builders<IssueCapa>.Update.Set("tasks.$.done", done).Set("tasks.$.done_at", done ? now : (DateTime?)null).Set("tasks.$.done_by", done ? by : null)
                .Set(x => x.UpdatedAt, now).Set(x => x.UpdatedBy, by), cancellationToken: cancellationToken)).ModifiedCount == 1;

    public async Task<bool> RemoveTaskAsync(string id, string taskId, DateTime now, string by, CancellationToken cancellationToken = default) =>
        (await Collection.UpdateOneAsync(F.Eq(x => x.Id, id) & F.ElemMatch(x => x.Tasks, t => t.Id == taskId),
            Builders<IssueCapa>.Update.PullFilter(x => x.Tasks, t => t.Id == taskId).Set(x => x.UpdatedAt, now).Set(x => x.UpdatedBy, by), cancellationToken: cancellationToken))
        .ModifiedCount == 1;

    public Task SyncRecordAsync(IssueRecordRef record, CancellationToken cancellationToken = default) =>
        Collection.UpdateManyAsync(F.Eq("record.record_id", record.RecordId), Builders<IssueCapa>.Update.Set(x => x.Record, record), cancellationToken: cancellationToken);

    /// <summary>Drops the link to an RCA that was deleted.</summary>
    public Task UnlinkRootCauseAsync(string rootCauseId, CancellationToken cancellationToken = default) =>
        Collection.UpdateManyAsync(F.Eq(x => x.RootCauseId, rootCauseId),
            Builders<IssueCapa>.Update.Set(x => x.RootCauseId, null).Set(x => x.RootCauseNumber, null), cancellationToken: cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<IssueCapa>(
                Builders<IssueCapa>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Number),
                new CreateIndexOptions { Name = "ux_platform_issue_capa_number", Unique = true }),
            new CreateIndexModel<IssueCapa>(
                Builders<IssueCapa>.IndexKeys.Ascending("record.record_id"),
                new CreateIndexOptions { Name = "ix_platform_issue_capa_record" }),
            new CreateIndexModel<IssueCapa>(
                Builders<IssueCapa>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Status).Ascending(x => x.DueDate),
                new CreateIndexOptions { Name = "ix_platform_issue_capa_list" })
        ], cancellationToken);
}
