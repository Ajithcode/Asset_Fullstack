using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.CalendarEngine.WorkingCalendar;

public sealed class WorkCalendarRepository(IMongoDatabase database)
    : MongoRepository<WorkCalendar>(database.GetCollection<WorkCalendar>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_calendar_working_calendars";

    private static FilterDefinitionBuilder<WorkCalendar> F => Builders<WorkCalendar>.Filter;

    /// <summary>The client's calendars and the shared ones (no client).</summary>
    public static FilterDefinition<WorkCalendar> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & (F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null));
    }

    public async Task<IReadOnlyList<WorkCalendar>> SearchAsync(string? clientId, string? status, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(search)) query &= F.Regex(x => x.Code, MongoText.Containing(search)) | F.Regex(x => x.Name, MongoText.Containing(search));
        return await Find(query).SortByDescending(x => x.IsDefault).ThenBy(x => x.Code).ToListAsync(cancellationToken);
    }

    public async Task<WorkCalendar?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>The calendar with this code; the client's own before a shared one.</summary>
    public async Task<WorkCalendar?> GetByCodeAsync(string code, string? clientId, CancellationToken cancellationToken = default) =>
        (await Find(Visible(clientId) & F.Regex(x => x.Code, MongoText.Exactly(code))).ToListAsync(cancellationToken))
        .OrderByDescending(c => c.ClientId is not null).FirstOrDefault();

    /// <summary>The client's active default calendar, else a shared active default.</summary>
    public async Task<WorkCalendar?> GetDefaultAsync(string? clientId, CancellationToken cancellationToken = default) =>
        (await Find(Visible(clientId) & F.Eq(x => x.IsDefault, true) & F.Eq(x => x.Status, WorkCalendarStatus.Active)).ToListAsync(cancellationToken))
        .OrderByDescending(c => c.ClientId is not null).FirstOrDefault();

    public async Task<bool> CodeTakenAsync(string code, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Code, MongoText.Exactly(code));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    /// <summary>Codes of the calendars that take their days off from this holiday calendar.</summary>
    public async Task<IReadOnlyList<string>> CodesUsingHolidaysAsync(string holidayCode, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Regex(x => x.HolidayCalendarCodes, MongoText.Exactly(holidayCode)))
            .Project(x => x.Code).ToListAsync(cancellationToken);

    /// <summary>Codes of the calendars that take this one holiday (<see cref="WorkCalendar.HolidayRef"/>) of the holiday calendar as a day off.</summary>
    public async Task<IReadOnlyList<string>> CodesTakingHolidayAsync(string holidayCode, string holidayRef, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Regex(x => x.HolidayCalendarCodes, MongoText.Exactly(holidayCode))
                   & F.Not(F.AnyEq(x => x.ExcludedHolidays, holidayRef)))
            .Project(x => x.Code).ToListAsync(cancellationToken);

    /// <summary>Makes the calendar the client's only default.</summary>
    public async Task SetDefaultAsync(WorkCalendar calendar, CancellationToken cancellationToken = default)
    {
        var others = F.Eq(x => x.ClientId, calendar.ClientId) & F.Ne(x => x.Id, calendar.Id) & F.Eq(x => x.IsDefault, true);
        var clear = Builders<WorkCalendar>.Update.Set(x => x.IsDefault, false);
        var set = Builders<WorkCalendar>.Update.Set(x => x.IsDefault, true);
        if (Session is { } session)
        {
            await Collection.UpdateManyAsync(session, others, clear, cancellationToken: cancellationToken);
            await Collection.UpdateOneAsync(session, F.Eq(x => x.Id, calendar.Id), set, cancellationToken: cancellationToken);
        }
        else
        {
            await Collection.UpdateManyAsync(others, clear, cancellationToken: cancellationToken);
            await Collection.UpdateOneAsync(F.Eq(x => x.Id, calendar.Id), set, cancellationToken: cancellationToken);
        }

        calendar.IsDefault = true;
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<WorkCalendar>(
                Builders<WorkCalendar>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
                new CreateIndexOptions<WorkCalendar>
                {
                    Name = "ux_platform_calendar_working_code",
                    Unique = true,
                    Collation = new Collation("en", strength: CollationStrength.Secondary),
                    PartialFilterExpression = new BsonDocument("is_deleted", false)
                }),
            cancellationToken: cancellationToken);
}
