using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.IssueExceptionEngine.RootCause;

public sealed class IssueRootCauseRepository(IMongoDatabase database)
    : MongoRepository<IssueRootCause>(database.GetCollection<IssueRootCause>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_issue_root_causes";

    private static FilterDefinitionBuilder<IssueRootCause> F => Builders<IssueRootCause>.Filter;

    public static FilterDefinition<IssueRootCause> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<(IReadOnlyList<IssueRootCause> Items, long Total)> PageAsync(
        string? clientId, string? type, string? priority, string? status, string? search, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var filter = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(type)) filter &= F.Regex("record.type", MongoText.Exactly(type));
        if (!string.IsNullOrWhiteSpace(priority)) filter &= F.Regex("record.priority", MongoText.Exactly(priority));
        if (!string.IsNullOrWhiteSpace(status)) filter &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            filter &= F.Regex(x => x.Number, pattern) | F.Regex("record.number", pattern) | F.Regex("record.title", pattern)
                      | F.Regex("record.asset", pattern) | F.Regex(x => x.RootCauseText, pattern);
        }

        var total = await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);
        var items = await Find(filter).SortByDescending(x => x.CreatedAt).Skip((page - 1) * pageSize).Limit(pageSize).ToListAsync(cancellationToken);
        return (items, total);
    }

    public async Task<Dictionary<string, int>> CountByStatusAsync(string? clientId, CancellationToken cancellationToken = default) =>
        (await Find(Visible(clientId)).Project(x => x.Status).ToListAsync(cancellationToken))
        .GroupBy(s => s ?? IssueRootCauseStatus.Open).ToDictionary(g => g.Key, g => g.Count());

    public async Task<IssueRootCause?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<IssueRootCause?> ForRecordAsync(string recordId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq("record.record_id", recordId)).FirstOrDefaultAsync(cancellationToken);

    /// <summary>Those of these records (for the board).</summary>
    public async Task<ILookup<string, IssueRootCause>> ForRecordsAsync(IReadOnlyCollection<string> recordIds, CancellationToken cancellationToken = default) =>
        (await Find(F.Eq(x => x.IsDeleted, false) & F.In("record.record_id", recordIds)).SortBy(x => x.CreatedAt).ToListAsync(cancellationToken))
        .ToLookup(x => x.Record.RecordId);

    public Task SyncRecordAsync(IssueRecordRef record, CancellationToken cancellationToken = default) =>
        Collection.UpdateManyAsync(F.Eq("record.record_id", record.RecordId), Builders<IssueRootCause>.Update.Set(x => x.Record, record), cancellationToken: cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            // One RCA per record.
            new CreateIndexModel<IssueRootCause>(
                Builders<IssueRootCause>.IndexKeys.Ascending("record.record_id"),
                new CreateIndexOptions<IssueRootCause> { Name = "ux_platform_issue_rca_record", Unique = true, PartialFilterExpression = F.Eq(x => x.IsDeleted, false) }),
            new CreateIndexModel<IssueRootCause>(
                Builders<IssueRootCause>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.CreatedAt),
                new CreateIndexOptions { Name = "ix_platform_issue_rca_list" })
        ], cancellationToken);
}
