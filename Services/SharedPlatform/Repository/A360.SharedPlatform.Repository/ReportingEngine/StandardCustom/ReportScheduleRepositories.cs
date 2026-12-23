using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.ReportingEngine.StandardCustom;

public sealed record ScheduleQuery(
    string? ClientId, IReadOnlyList<string>? OwnerOrRecipientKeys, string? Status, string? Frequency, string? ReportCode, string? Module, string? Search,
    int Skip = 0, int Limit = 200);

/// <summary>Scheduled reports. The worker claims a due schedule atomically, so two instances never send it twice.</summary>
public sealed class ReportScheduleRepository(IMongoDatabase database)
    : MongoRepository<ReportSchedule>(database.GetCollection<ReportSchedule>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_report_schedules";

    private static FilterDefinitionBuilder<ReportSchedule> F => Builders<ReportSchedule>.Filter;

    private static FilterDefinition<ReportSchedule> Filter(ScheduleQuery query)
    {
        var filter = F.Eq(x => x.IsDeleted, false);
        if (!string.IsNullOrWhiteSpace(query.ClientId)) filter &= F.Eq(x => x.ClientId, query.ClientId);
        if (query.OwnerOrRecipientKeys is { } keys) filter &= F.AnyIn(x => x.OwnerKeys, keys) | F.In("recipients.key", keys);
        if (!string.IsNullOrWhiteSpace(query.Status)) filter &= F.Regex(x => x.Status, MongoText.Exactly(query.Status));
        if (!string.IsNullOrWhiteSpace(query.Frequency)) filter &= F.Regex(x => x.Frequency, MongoText.Exactly(query.Frequency));
        if (!string.IsNullOrWhiteSpace(query.ReportCode)) filter &= F.Regex(x => x.ReportCode, MongoText.Exactly(query.ReportCode));
        if (!string.IsNullOrWhiteSpace(query.Module)) filter &= F.Regex(x => x.Module, MongoText.Exactly(query.Module));
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = MongoText.Containing(query.Search);
            filter &= F.Regex(x => x.Code, pattern) | F.Regex(x => x.Name, pattern) | F.Regex(x => x.ReportName, pattern) | F.Regex(x => x.ReportCode, pattern);
        }

        return filter;
    }

    public async Task<IReadOnlyList<ReportSchedule>> SearchAsync(ScheduleQuery query, CancellationToken cancellationToken = default) =>
        await Find(Filter(query)).SortBy(x => x.NextRunAt).ThenBy(x => x.Code).Skip(Math.Max(0, query.Skip)).Limit(Math.Clamp(query.Limit, 1, 1000))
            .ToListAsync(cancellationToken);

    public Task<long> CountAsync(ScheduleQuery query, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(Filter(query), cancellationToken: cancellationToken);

    public async Task<ReportSchedule?> GetAsync(string idOrCode, string? clientId, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.IsDeleted, false) & (MongoObjectId.IsValid(idOrCode) ? F.Eq(x => x.Id, idOrCode) : F.Regex(x => x.Code, MongoText.Exactly(idOrCode)));
        if (!string.IsNullOrWhiteSpace(clientId)) filter &= F.Eq(x => x.ClientId, clientId);
        return await Find(filter).FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>Active Subscriptions: recipients (people, roles, lists) of the client's active schedules.</summary>
    public async Task<long> ActiveRecipientsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var match = new BsonDocument { ["is_deleted"] = false, ["status"] = ReportScheduleStatus.Active };
        if (!string.IsNullOrWhiteSpace(clientId)) match["client_id"] = clientId;
        var result = await Collection.Aggregate<BsonDocument>(new[]
        {
            new BsonDocument("$match", match),
            new BsonDocument("$group", new BsonDocument { ["_id"] = BsonNull.Value, ["n"] = new BsonDocument("$sum", new BsonDocument("$size", "$recipients")) })
        }, cancellationToken: cancellationToken).FirstOrDefaultAsync(cancellationToken);
        return result is null ? 0 : result["n"].ToInt64();
    }

    /// <summary>Takes the next due schedule for <paramref name="lease"/> (null when none is due).</summary>
    public Task<ReportSchedule?> ClaimDueAsync(DateTime now, TimeSpan lease, CancellationToken cancellationToken = default) =>
        Collection.FindOneAndUpdateAsync<ReportSchedule?>(
            F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.Status, ReportScheduleStatus.Active) & F.Lte(x => x.NextRunAt, now)
            & (F.Eq(x => x.LockedUntil, null) | F.Lt(x => x.LockedUntil, now)),
            Builders<ReportSchedule>.Update.Set(x => x.LockedUntil, now + lease),
            new FindOneAndUpdateOptions<ReportSchedule, ReportSchedule?> { ReturnDocument = ReturnDocument.After, Sort = Builders<ReportSchedule>.Sort.Ascending(x => x.NextRunAt) },
            cancellationToken);

    /// <summary>Records a run and frees the schedule.</summary>
    public Task FinishRunAsync(string id, DateTime ranAt, string outcome, string? error, DateTime? nextRunAt, string status, CancellationToken cancellationToken = default) =>
        Collection.UpdateOneAsync(F.Eq(x => x.Id, id), Builders<ReportSchedule>.Update
            .Set(x => x.LastRunAt, ranAt).Set(x => x.LastStatus, outcome).Set(x => x.LastError, error).Set(x => x.NextRunAt, nextRunAt)
            .Set(x => x.Status, status).Set(x => x.LockedUntil, null).Inc(x => x.RunCount, 1), cancellationToken: cancellationToken);

    public async Task<IReadOnlyList<ReportSchedule>> UsingListAsync(string listCode, string? clientId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Eq("recipients.type", ReportRecipientTypes.List)
                   & F.Regex("recipients.key", MongoText.Exactly(listCode))).Limit(50).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ReportSchedule>> UsingReportAsync(string reportCode, string? clientId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.ReportCode, MongoText.Exactly(reportCode)))
            .Limit(50).ToListAsync(cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<ReportSchedule>(Builders<ReportSchedule>.IndexKeys.Ascending(x => x.Status).Ascending(x => x.NextRunAt),
                new CreateIndexOptions { Name = "ix_platform_report_schedule_due" }),
            new CreateIndexModel<ReportSchedule>(Builders<ReportSchedule>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
                new CreateIndexOptions { Name = "ix_platform_report_schedule_code" })
        ], cancellationToken);
}

public sealed class ReportDistributionListRepository(IMongoDatabase database)
    : MongoRepository<ReportDistributionList>(database.GetCollection<ReportDistributionList>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_report_distribution_lists";

    private static FilterDefinitionBuilder<ReportDistributionList> F => Builders<ReportDistributionList>.Filter;

    private static FilterDefinition<ReportDistributionList> Client(string? clientId) =>
        F.Eq(x => x.IsDeleted, false) & (string.IsNullOrWhiteSpace(clientId) ? F.Empty : F.Eq(x => x.ClientId, clientId));

    public async Task<IReadOnlyList<ReportDistributionList>> SearchAsync(string? clientId, string? search, CancellationToken cancellationToken = default)
    {
        var filter = Client(clientId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            filter &= F.Regex(x => x.Code, pattern) | F.Regex(x => x.Name, pattern);
        }

        return await Find(filter).SortBy(x => x.Name).Limit(500).ToListAsync(cancellationToken);
    }

    public async Task<ReportDistributionList?> GetAsync(string idOrCode, string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Client(clientId) & (MongoObjectId.IsValid(idOrCode) ? F.Eq(x => x.Id, idOrCode) : F.Regex(x => x.Code, MongoText.Exactly(idOrCode))))
            .FirstOrDefaultAsync(cancellationToken);

    public Task MarkSentAsync(IReadOnlyList<string> codes, string? clientId, DateTime at, CancellationToken cancellationToken = default) =>
        Collection.UpdateManyAsync(Client(clientId) & F.In(x => x.Code, codes), Builders<ReportDistributionList>.Update.Set(x => x.LastSentAt, at), cancellationToken: cancellationToken);

    public async Task<bool> NameTakenAsync(string name, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var filter = Client(clientId) & F.Regex(x => x.Name, MongoText.Exactly(name));
        if (exceptId is not null) filter &= F.Ne(x => x.Id, exceptId);
        return await Find(filter).AnyAsync(cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<ReportDistributionList>(
            Builders<ReportDistributionList>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code), new CreateIndexOptions { Name = "ix_platform_report_list_code" }),
            cancellationToken: cancellationToken);
}

public sealed class ReportDeliveryRepository(IMongoDatabase database)
    : MongoRepository<ReportDelivery>(database.GetCollection<ReportDelivery>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_report_deliveries";

    private static FilterDefinitionBuilder<ReportDelivery> F => Builders<ReportDelivery>.Filter;

    private static FilterDefinition<ReportDelivery> Filter(string? clientId, string? schedule, string? outcome, IReadOnlyList<string>? recipientKeys)
    {
        var filter = F.Eq(x => x.IsDeleted, false);
        if (!string.IsNullOrWhiteSpace(clientId)) filter &= F.Eq(x => x.ClientId, clientId);
        if (!string.IsNullOrWhiteSpace(schedule)) filter &= F.Regex(x => x.ScheduleCode, MongoText.Exactly(schedule)) | F.Eq(x => x.ScheduleId, schedule);
        if (!string.IsNullOrWhiteSpace(outcome)) filter &= F.Regex(x => x.Outcome, MongoText.Exactly(outcome));
        if (recipientKeys is not null) filter &= F.AnyIn(x => x.Recipients, recipientKeys);
        return filter;
    }

    public async Task<IReadOnlyList<ReportDelivery>> SearchAsync(
        string? clientId, string? schedule, string? outcome, IReadOnlyList<string>? recipientKeys, int skip, int limit, CancellationToken cancellationToken = default) =>
        await Find(Filter(clientId, schedule, outcome, recipientKeys)).SortByDescending(x => x.DeliveredAt).Skip(Math.Max(0, skip)).Limit(Math.Clamp(limit, 1, 500))
            .ToListAsync(cancellationToken);

    public Task<long> CountAsync(string? clientId, string? schedule, string? outcome, IReadOnlyList<string>? recipientKeys, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(Filter(clientId, schedule, outcome, recipientKeys), cancellationToken: cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<ReportDelivery>(
            Builders<ReportDelivery>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.DeliveredAt), new CreateIndexOptions { Name = "ix_platform_report_delivery_at" }),
            cancellationToken: cancellationToken);
}
