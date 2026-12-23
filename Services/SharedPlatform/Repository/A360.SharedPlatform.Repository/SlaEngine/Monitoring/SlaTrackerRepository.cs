using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.SlaEngine.Monitoring;

public sealed record SlaTrackerQuery(
    string? ClientId,
    string? Status = null,
    string? State = null,
    string? SourceModule = null,
    string? RecordType = null,
    string? RecordId = null,
    string? DefinitionCode = null,
    string? Search = null,
    bool? OpenOnly = null,
    IReadOnlyCollection<string>? AssigneeKeys = null,
    int Limit = 200,
    string? BusinessService = null,
    string? PriorityLevel = null,
    DateTime? StartedFrom = null,
    DateTime? StartedTo = null,
    IReadOnlyCollection<string>? BusinessServices = null);

/// <summary>Live counts of open clocks.</summary>
public sealed record SlaTrackerCounts(int Open, int OnTrack, int AtRisk, int Breached, int Paused);

public sealed class SlaTrackerRepository(IMongoDatabase database)
    : MongoRepository<SlaTracker>(database.GetCollection<SlaTracker>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_sla_trackers";

    private static FilterDefinitionBuilder<SlaTracker> F => Builders<SlaTracker>.Filter;

    public static FilterDefinition<SlaTracker> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<SlaTracker?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>The record's open clock, or else its latest one.</summary>
    public async Task<SlaTracker?> GetByRecordAsync(
        string? clientId, string sourceModule, string recordType, string recordId, bool openOnly, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.ClientId, clientId) & F.Eq(x => x.IsDeleted, false) & F.Regex(x => x.SourceModule, MongoText.Exactly(sourceModule))
                    & F.Regex(x => x.RecordType, MongoText.Exactly(recordType)) & F.Eq(x => x.RecordId, recordId.Trim());
        if (openOnly) query &= F.Eq(x => x.IsOpen, true);
        return await Find(query).SortByDescending(x => x.IsOpen).ThenByDescending(x => x.StartedAt).FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SlaTracker>> SearchAsync(SlaTrackerQuery query, CancellationToken cancellationToken = default) =>
        await Find(Filter(query)).SortByDescending(x => x.StartedAt).Limit(Math.Clamp(query.Limit, 1, 1000)).ToListAsync(cancellationToken);

    public async Task<SlaTrackerCounts> CountsAsync(string? clientId, IReadOnlyCollection<string>? assigneeKeys, CancellationToken cancellationToken = default)
    {
        var filter = Filter(new SlaTrackerQuery(clientId, OpenOnly: true, AssigneeKeys: assigneeKeys));
        var groups = await (Session is { } session ? Collection.Aggregate(session) : Collection.Aggregate())
            .Match(filter)
            .Group(x => new { x.Status, x.State }, g => new { g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);
        int Of(Func<string?, string?, bool> which) => groups.Where(g => which(g.Key.Status, g.Key.State)).Sum(g => g.Count);
        return new SlaTrackerCounts(
            Of((_, _) => true),
            Of((status, state) => status == SlaTrackerStatus.Running && state == SlaStates.OnTrack),
            Of((status, state) => status == SlaTrackerStatus.Running && state == SlaStates.AtRisk),
            Of((status, state) => status == SlaTrackerStatus.Running && state == SlaStates.Breached),
            Of((status, _) => status == SlaTrackerStatus.Paused));
    }

    /// <summary>Clocks for figures (monitoring charts, reports), without their history and data; at most <paramref name="limit"/>.</summary>
    public async Task<IReadOnlyList<SlaTracker>> ForStatisticsAsync(SlaTrackerQuery query, int limit, CancellationToken cancellationToken = default) =>
        await Find(Filter(query)).Project<SlaTracker>(Builders<SlaTracker>.Projection.Exclude(x => x.History).Exclude(x => x.Data))
            .SortByDescending(x => x.StartedAt).Limit(limit).ToListAsync(cancellationToken);

    /// <summary>Running clocks with a timer whose state is due to change.</summary>
    public async Task<IReadOnlyList<SlaTracker>> DueAsync(DateTime now, int limit, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.Status, SlaTrackerStatus.Running) & F.Lte(x => x.NextCheckAt, now))
            .SortBy(x => x.NextCheckAt).Limit(limit).ToListAsync(cancellationToken);

    public async Task<long> CountOpenForDefinitionAsync(string definitionId, CancellationToken cancellationToken = default) =>
        await Collection.CountDocumentsAsync(F.Eq(x => x.DefinitionId, definitionId) & F.Eq(x => x.IsOpen, true), cancellationToken: cancellationToken);

    /// <summary>Saves the clock only if nobody saved it since it was read.</summary>
    public async Task<bool> ReplaceIfRevisionAsync(SlaTracker tracker, long expectedRevision, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.Id, tracker.Id) & F.Eq(x => x.Revision, expectedRevision);
        var result = Session is { } session
            ? await Collection.ReplaceOneAsync(session, filter, tracker, cancellationToken: cancellationToken)
            : await Collection.ReplaceOneAsync(filter, tracker, cancellationToken: cancellationToken);
        return result.MatchedCount == 1;
    }

    private static FilterDefinition<SlaTracker> Filter(SlaTrackerQuery query)
    {
        var filter = Visible(query.ClientId);
        if (query.OpenOnly is { } open) filter &= F.Eq(x => x.IsOpen, open);
        if (!string.IsNullOrWhiteSpace(query.Status)) filter &= F.Regex(x => x.Status, MongoText.Exactly(query.Status));
        if (!string.IsNullOrWhiteSpace(query.State)) filter &= F.Regex(x => x.State, MongoText.Exactly(query.State));
        if (!string.IsNullOrWhiteSpace(query.SourceModule)) filter &= F.Regex(x => x.SourceModule, MongoText.Exactly(query.SourceModule));
        if (!string.IsNullOrWhiteSpace(query.RecordType)) filter &= F.Regex(x => x.RecordType, MongoText.Exactly(query.RecordType));
        if (!string.IsNullOrWhiteSpace(query.RecordId)) filter &= F.Eq(x => x.RecordId, query.RecordId.Trim());
        if (!string.IsNullOrWhiteSpace(query.DefinitionCode)) filter &= F.Regex(x => x.DefinitionCode, MongoText.Exactly(query.DefinitionCode));
        if (query.AssigneeKeys is not null) filter &= F.AnyIn(x => x.AssigneeKeys, query.AssigneeKeys);
        if (!string.IsNullOrWhiteSpace(query.BusinessService)) filter &= F.Regex(x => x.BusinessService, MongoText.Exactly(query.BusinessService));
        if (query.BusinessServices is { Count: > 0 } services) filter &= F.Or(services.Select(s => F.Regex(x => x.BusinessService, MongoText.Exactly(s))));
        if (!string.IsNullOrWhiteSpace(query.PriorityLevel)) filter &= F.Regex(x => x.PriorityLevel, MongoText.Exactly(query.PriorityLevel));
        if (query.StartedFrom is { } from) filter &= F.Gte(x => x.StartedAt, from);
        if (query.StartedTo is { } to) filter &= F.Lt(x => x.StartedAt, to);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = MongoText.Containing(query.Search);
            filter &= F.Regex(x => x.Number, pattern) | F.Regex(x => x.Reference, pattern) | F.Regex(x => x.Title, pattern) | F.Regex(x => x.RecordId, pattern);
        }

        return filter;
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            // One open clock per record.
            new CreateIndexModel<SlaTracker>(
                Builders<SlaTracker>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.SourceModule).Ascending(x => x.RecordType).Ascending(x => x.RecordId),
                new CreateIndexOptions<SlaTracker>
                {
                    Name = "ux_platform_sla_tracker_open_record",
                    Unique = true,
                    Collation = new Collation("en", strength: CollationStrength.Secondary),
                    PartialFilterExpression = new BsonDocument("is_open", true)
                }),
            new CreateIndexModel<SlaTracker>(
                Builders<SlaTracker>.IndexKeys.Ascending(x => x.Status).Ascending(x => x.NextCheckAt),
                new CreateIndexOptions { Name = "ix_platform_sla_tracker_due" }),
            new CreateIndexModel<SlaTracker>(
                Builders<SlaTracker>.IndexKeys.Ascending(x => x.AssigneeKeys).Ascending(x => x.IsOpen),
                new CreateIndexOptions { Name = "ix_platform_sla_tracker_assignee" }),
            new CreateIndexModel<SlaTracker>(
                Builders<SlaTracker>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.StartedAt),
                new CreateIndexOptions { Name = "ix_platform_sla_tracker_started" }),
            new CreateIndexModel<SlaTracker>(
                Builders<SlaTracker>.IndexKeys.Ascending(x => x.DefinitionId).Ascending(x => x.IsOpen),
                new CreateIndexOptions { Name = "ix_platform_sla_tracker_definition" })
        ], cancellationToken);
}
