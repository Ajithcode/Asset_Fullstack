using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.SlaEngine.BreachAlerts;

public sealed record SlaBreachQuery(
    string? ClientId,
    string? Status = null,
    string? Kind = null,
    string? Severity = null,
    string? SourceModule = null,
    string? DefinitionCode = null,
    string? TrackerId = null,
    string? Search = null,
    DateTime? From = null,
    DateTime? To = null,
    IReadOnlyCollection<string>? RecipientKeys = null,
    bool UnresolvedOnly = false,
    int Limit = 200,
    string? BusinessService = null,
    string? PriorityLevel = null,
    string? RecordId = null,
    string? BoardStatus = null,
    IReadOnlyCollection<string>? BusinessServices = null);

/// <summary>How an alert shows on the Breach Alerts screen.</summary>
public static class SlaBreachBoardStatus
{
    public const string Open = "Open";
    public const string InProgress = SlaBreachStatus.InProgress;
    public const string AtRisk = "At Risk";
    public const string Acknowledged = "Acknowledged";
    public const string Resolved = "Resolved";
    public static readonly string[] All = [Open, InProgress, AtRisk, Acknowledged, Resolved];

    /// <summary>The alert's status; a warning nobody took up yet is At Risk.</summary>
    public static string Of(SlaBreach breach) =>
        breach.Status is null or SlaBreachStatus.Open ? breach.Kind == SlaBreachKinds.AtRisk ? AtRisk : Open : breach.Status;
}

public sealed class SlaBreachRepository(IMongoDatabase database)
    : MongoRepository<SlaBreach>(database.GetCollection<SlaBreach>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_sla_breaches";

    private static FilterDefinitionBuilder<SlaBreach> F => Builders<SlaBreach>.Filter;

    public static FilterDefinition<SlaBreach> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<SlaBreach?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<IReadOnlyList<SlaBreach>> SearchAsync(SlaBreachQuery query, CancellationToken cancellationToken = default) =>
        await Find(Filter(query)).SortByDescending(x => x.RaisedAt).Limit(Math.Clamp(query.Limit, 1, 1000)).ToListAsync(cancellationToken);

    /// <summary>Alerts for a report, newest first, at most <paramref name="limit"/>.</summary>
    public async Task<IReadOnlyList<SlaBreach>> ForReportAsync(SlaBreachQuery query, int limit, CancellationToken cancellationToken = default) =>
        await Find(Filter(query)).Project<SlaBreach>(Builders<SlaBreach>.Projection.Exclude(x => x.History))
            .SortByDescending(x => x.RaisedAt).Limit(limit).ToListAsync(cancellationToken);

    /// <summary>One page of alerts, newest first, and how many there are.</summary>
    public async Task<(IReadOnlyList<SlaBreach> Items, long Total)> PageAsync(SlaBreachQuery query, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var filter = Filter(query);
        var total = await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);
        var items = await Find(filter).SortByDescending(x => x.RaisedAt).Skip((page - 1) * pageSize).Limit(pageSize).ToListAsync(cancellationToken);
        return (items, total);
    }

    private static FilterDefinition<SlaBreach> Filter(SlaBreachQuery query)
    {
        var filter = Visible(query.ClientId);
        if (!string.IsNullOrWhiteSpace(query.BusinessService)) filter &= F.Regex(x => x.BusinessService, MongoText.Exactly(query.BusinessService));
        if (query.BusinessServices is { Count: > 0 } services) filter &= F.Or(services.Select(s => F.Regex(x => x.BusinessService, MongoText.Exactly(s))));
        if (!string.IsNullOrWhiteSpace(query.PriorityLevel)) filter &= F.Regex(x => x.PriorityLevel, MongoText.Exactly(query.PriorityLevel));
        if (!string.IsNullOrWhiteSpace(query.RecordId)) filter &= F.Eq(x => x.RecordId, query.RecordId);
        filter &= query.BoardStatus?.Trim().ToLowerInvariant() switch
        {
            null or "" => F.Empty,
            "open" => F.Eq(x => x.Status, SlaBreachStatus.Open) & F.Eq(x => x.Kind, SlaBreachKinds.Breached),
            "acknowledged" => F.Eq(x => x.Status, SlaBreachStatus.Acknowledged),
            "in progress" => F.Eq(x => x.Status, SlaBreachStatus.InProgress),
            "at risk" => F.Eq(x => x.Status, SlaBreachStatus.Open) & F.Eq(x => x.Kind, SlaBreachKinds.AtRisk),
            "resolved" => F.Eq(x => x.Status, SlaBreachStatus.Resolved),
            _ => F.Eq(x => x.Id, "-")  // unknown status: nothing
        };
        if (!string.IsNullOrWhiteSpace(query.Status)) filter &= F.Regex(x => x.Status, MongoText.Exactly(query.Status));
        if (!string.IsNullOrWhiteSpace(query.Kind)) filter &= F.Regex(x => x.Kind, MongoText.Exactly(query.Kind));
        if (!string.IsNullOrWhiteSpace(query.Severity)) filter &= F.Regex(x => x.Severity, MongoText.Exactly(query.Severity));
        if (!string.IsNullOrWhiteSpace(query.SourceModule)) filter &= F.Regex(x => x.SourceModule, MongoText.Exactly(query.SourceModule));
        if (!string.IsNullOrWhiteSpace(query.DefinitionCode)) filter &= F.Regex(x => x.DefinitionCode, MongoText.Exactly(query.DefinitionCode));
        if (!string.IsNullOrWhiteSpace(query.TrackerId)) filter &= F.Eq(x => x.TrackerId, query.TrackerId);
        if (query.From is { } from) filter &= F.Gte(x => x.RaisedAt, from);
        if (query.To is { } to) filter &= F.Lt(x => x.RaisedAt, to);
        if (query.RecipientKeys is not null) filter &= F.AnyIn(x => x.RecipientKeys, query.RecipientKeys);
        if (query.UnresolvedOnly) filter &= F.In(x => x.Status, SlaBreachStatus.Unresolved);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = MongoText.Containing(query.Search);
            filter &= F.Regex(x => x.Number, pattern) | F.Regex(x => x.Reference, pattern) | F.Regex(x => x.Title, pattern) | F.Regex(x => x.TrackerNumber, pattern)
                      | F.Regex(x => x.BusinessService, pattern) | F.Regex(x => x.DefinitionName, pattern);
        }

        return filter;
    }

    public async Task<long> CountAsync(string? clientId, string status, IReadOnlyCollection<string>? recipientKeys, CancellationToken cancellationToken = default)
    {
        var filter = Visible(clientId) & F.Eq(x => x.Status, status);
        if (recipientKeys is not null) filter &= F.AnyIn(x => x.RecipientKeys, recipientKeys);
        return await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);
    }

    /// <summary>The unresolved alerts of a clock (of one target, or all).</summary>
    public async Task<IReadOnlyList<SlaBreach>> UnresolvedForTrackerAsync(string trackerId, string? targetKey, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.TrackerId, trackerId) & F.In(x => x.Status, SlaBreachStatus.Unresolved);
        if (targetKey is not null) filter &= F.Eq(x => x.TargetKey, targetKey);
        return await Find(filter).ToListAsync(cancellationToken);
    }

    /// <summary>Unresolved alerts whose next escalation level is due.</summary>
    public async Task<IReadOnlyList<SlaBreach>> EscalationsDueAsync(DateTime now, int limit, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.In(x => x.Status, SlaBreachStatus.Unresolved) & F.Lte(x => x.NextEscalationAt, now))
            .SortBy(x => x.NextEscalationAt).Limit(limit).ToListAsync(cancellationToken);

    /// <summary>The highest escalation level of each clock's alerts (clocks without an escalated alert are left out).</summary>
    public async Task<Dictionary<string, int>> EscalationLevelsAsync(IEnumerable<string> trackerIds, CancellationToken cancellationToken = default)
    {
        var rows = await Find(F.In(x => x.TrackerId, trackerIds) & F.Gt(x => x.EscalationLevel, 0))
            .Project(x => new { x.TrackerId, x.EscalationLevel }).ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.TrackerId).ToDictionary(g => g.Key, g => g.Max(r => r.EscalationLevel));
    }

    /// <summary>Saves the alert only if nobody saved it since it was read.</summary>
    public async Task<bool> ReplaceIfRevisionAsync(SlaBreach breach, long expectedRevision, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.Id, breach.Id) & F.Eq(x => x.Revision, expectedRevision);
        var result = Session is { } session
            ? await Collection.ReplaceOneAsync(session, filter, breach, cancellationToken: cancellationToken)
            : await Collection.ReplaceOneAsync(filter, breach, cancellationToken: cancellationToken);
        return result.MatchedCount == 1;
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            // One warning and one breach per target of a clock.
            new CreateIndexModel<SlaBreach>(
                Builders<SlaBreach>.IndexKeys.Ascending(x => x.TrackerId).Ascending(x => x.TargetKey).Ascending(x => x.Kind),
                new CreateIndexOptions { Name = "ux_platform_sla_breach_target_kind", Unique = true }),
            new CreateIndexModel<SlaBreach>(
                Builders<SlaBreach>.IndexKeys.Ascending(x => x.RecipientKeys).Ascending(x => x.Status),
                new CreateIndexOptions { Name = "ix_platform_sla_breach_recipient" }),
            new CreateIndexModel<SlaBreach>(
                Builders<SlaBreach>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.RaisedAt),
                new CreateIndexOptions { Name = "ix_platform_sla_breach_raised" }),
            new CreateIndexModel<SlaBreach>(
                Builders<SlaBreach>.IndexKeys.Ascending(x => x.Status).Ascending(x => x.NextEscalationAt),
                new CreateIndexOptions { Name = "ix_platform_sla_breach_escalation" })
        ], cancellationToken);
}
