using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.CalendarEngine.HolidayCalendar;

public sealed class HolidayListRepository(IMongoDatabase database)
    : MongoRepository<HolidayList>(database.GetCollection<HolidayList>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_calendar_holiday_calendars";

    private static FilterDefinitionBuilder<HolidayList> F => Builders<HolidayList>.Filter;

    /// <summary>The client's holiday calendars and the shared ones (no client).</summary>
    public static FilterDefinition<HolidayList> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & (F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null));
    }

    public async Task<IReadOnlyList<HolidayList>> SearchAsync(
        string? clientId, string? status, string? region, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(region)) query &= F.Regex(x => x.Region, MongoText.Exactly(region));
        if (!string.IsNullOrWhiteSpace(search)) query &= F.Regex(x => x.Code, MongoText.Containing(search)) | F.Regex(x => x.Name, MongoText.Containing(search));
        return await Find(query).SortBy(x => x.Code).ToListAsync(cancellationToken);
    }

    public async Task<HolidayList?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<HolidayList?> GetByCodeAsync(string code, string? clientId, CancellationToken cancellationToken = default) =>
        (await Find(Visible(clientId) & F.Regex(x => x.Code, MongoText.Exactly(code))).ToListAsync(cancellationToken))
        .OrderByDescending(c => c.ClientId is not null).FirstOrDefault();

    /// <summary>The visible holiday calendars with these codes (the client's own before shared ones with the same code).</summary>
    public async Task<IReadOnlyList<HolidayList>> GetByCodesAsync(IReadOnlyCollection<string> codes, string? clientId, CancellationToken cancellationToken = default)
    {
        if (codes.Count == 0) return [];
        var lists = await Find(Visible(clientId) & F.In(x => x.Code, codes)).ToListAsync(cancellationToken);
        return lists.GroupBy(l => l.Code.ToLowerInvariant()).Select(g => g.OrderByDescending(l => l.ClientId is not null).First()).ToList();
    }

    public async Task<bool> CodeTakenAsync(string code, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Code, MongoText.Exactly(code));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    /// <summary>Saves the list only if nobody saved it since it was read (same UpdatedAt).</summary>
    public async Task<bool> ReplaceIfUnchangedAsync(HolidayList list, DateTime? expectedUpdatedAt, CancellationToken cancellationToken = default)
    {
        var result = await Collection.ReplaceOneAsync(F.Eq(x => x.Id, list.Id) & F.Eq(x => x.UpdatedAt, expectedUpdatedAt), list, cancellationToken: cancellationToken);
        return result.MatchedCount == 1;
    }

    /// <summary>The regions the visible holiday calendars are for.</summary>
    public async Task<IReadOnlyList<string>> RegionsAsync(string? clientId, CancellationToken cancellationToken = default) =>
        (await Find(Visible(clientId)).Project(x => x.Region).ToListAsync(cancellationToken))
        .Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r!).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList();

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<HolidayList>(
                Builders<HolidayList>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
                new CreateIndexOptions<HolidayList>
                {
                    Name = "ux_platform_calendar_holiday_code",
                    Unique = true,
                    Collation = new Collation("en", strength: CollationStrength.Secondary),
                    PartialFilterExpression = new BsonDocument("is_deleted", false)
                }),
            cancellationToken: cancellationToken);
}
