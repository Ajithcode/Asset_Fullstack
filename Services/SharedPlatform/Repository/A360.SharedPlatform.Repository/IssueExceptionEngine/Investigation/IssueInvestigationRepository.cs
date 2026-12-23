using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.IssueExceptionEngine.Investigation;

public sealed class IssueInvestigationRepository(IMongoDatabase database)
    : MongoRepository<IssueInvestigation>(database.GetCollection<IssueInvestigation>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_issue_investigations";

    private static FilterDefinitionBuilder<IssueInvestigation> F => Builders<IssueInvestigation>.Filter;

    public static FilterDefinition<IssueInvestigation> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<(IReadOnlyList<IssueInvestigation> Items, long Total)> PageAsync(
        string? clientId, string? type, string? priority, string? status, string? owner, string? search, int page, int pageSize,
        CancellationToken cancellationToken = default)
    {
        var filter = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(type)) filter &= F.Regex("record.type", MongoText.Exactly(type));
        if (!string.IsNullOrWhiteSpace(priority)) filter &= F.Regex("record.priority", MongoText.Exactly(priority));
        if (!string.IsNullOrWhiteSpace(status)) filter &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(owner)) filter &= F.Regex("owner.key", MongoText.Exactly(owner));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            filter &= F.Regex("record.number", pattern) | F.Regex("record.title", pattern) | F.Regex("record.asset", pattern)
                      | F.Regex(x => x.Number, pattern) | F.Regex("owner.name", pattern);
        }

        var total = await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);
        var items = await Find(filter).SortByDescending(x => x.StartedAt).Skip((page - 1) * pageSize).Limit(pageSize).ToListAsync(cancellationToken);
        return (items, total);
    }

    public async Task<Dictionary<string, int>> CountByStatusAsync(string? clientId, CancellationToken cancellationToken = default) =>
        (await Find(Visible(clientId)).Project(x => x.Status).ToListAsync(cancellationToken))
        .GroupBy(s => s ?? IssueInvestigationStatus.Investigation).ToDictionary(g => g.Key, g => g.Count());

    public async Task<IssueInvestigation?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>The record's investigations, newest first.</summary>
    public async Task<IReadOnlyList<IssueInvestigation>> ForRecordAsync(string recordId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq("record.record_id", recordId)).SortByDescending(x => x.StartedAt).ToListAsync(cancellationToken);

    /// <summary>Those of these records (for the board).</summary>
    public async Task<ILookup<string, IssueInvestigation>> ForRecordsAsync(IReadOnlyCollection<string> recordIds, CancellationToken cancellationToken = default) =>
        (await Find(F.Eq(x => x.IsDeleted, false) & F.In("record.record_id", recordIds)).SortBy(x => x.CreatedAt).ToListAsync(cancellationToken))
        .ToLookup(x => x.Record.RecordId);

    /// <summary>Keeps the copied record facts in step after the record is edited.</summary>
    public Task SyncRecordAsync(IssueRecordRef record, CancellationToken cancellationToken = default) =>
        Collection.UpdateManyAsync(F.Eq("record.record_id", record.RecordId), Builders<IssueInvestigation>.Update.Set(x => x.Record, record), cancellationToken: cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            // One open investigation per record.
            new CreateIndexModel<IssueInvestigation>(
                Builders<IssueInvestigation>.IndexKeys.Ascending("record.record_id"),
                new CreateIndexOptions<IssueInvestigation>
                {
                    Name = "ux_platform_issue_investigation_open", Unique = true,
                    PartialFilterExpression = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.IsOpen, true)
                }),
            new CreateIndexModel<IssueInvestigation>(
                Builders<IssueInvestigation>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.StartedAt),
                new CreateIndexOptions { Name = "ix_platform_issue_investigation_list" })
        ], cancellationToken);
}
