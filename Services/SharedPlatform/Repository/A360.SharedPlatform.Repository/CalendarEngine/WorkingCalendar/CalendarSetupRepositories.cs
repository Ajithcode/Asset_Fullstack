using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.CalendarEngine.WorkingCalendar;

public sealed class CalendarShiftRepository(IMongoDatabase database)
    : MongoRepository<CalendarShift>(database.GetCollection<CalendarShift>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_calendar_shifts";

    private static FilterDefinitionBuilder<CalendarShift> F => Builders<CalendarShift>.Filter;

    private static FilterDefinition<CalendarShift> Of(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<CalendarShift>> ListAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Of(clientId)).SortBy(x => x.Code).ToListAsync(cancellationToken);

    public async Task<CalendarShift?> GetAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Of(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<CalendarShift>(Builders<CalendarShift>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
                new CreateIndexOptions { Name = "ix_platform_calendar_shift_client" }),
            cancellationToken: cancellationToken);
}

public sealed class CalendarAssignmentRepository(IMongoDatabase database)
    : MongoRepository<CalendarAssignment>(database.GetCollection<CalendarAssignment>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_calendar_assignments";

    private static FilterDefinitionBuilder<CalendarAssignment> F => Builders<CalendarAssignment>.Filter;

    private static FilterDefinition<CalendarAssignment> Of(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<CalendarAssignment>> ListAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Of(clientId)).SortBy(x => x.EffectiveFrom).ThenBy(x => x.AssignedTo).ToListAsync(cancellationToken);

    public async Task<CalendarAssignment?> GetAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Of(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<CalendarAssignment>(Builders<CalendarAssignment>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.EffectiveFrom),
                new CreateIndexOptions { Name = "ix_platform_calendar_assignment_client" }),
            cancellationToken: cancellationToken);
}

public sealed class CalendarSettingsRepository(IMongoDatabase database)
    : MongoRepository<CalendarSettings>(database.GetCollection<CalendarSettings>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_calendar_settings";

    /// <summary>The client's saved settings; null until they are first saved.</summary>
    public async Task<CalendarSettings?> GetForAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Builders<CalendarSettings>.Filter.Eq(x => x.ClientId, clientId)).FirstOrDefaultAsync(cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<CalendarSettings>(Builders<CalendarSettings>.IndexKeys.Ascending(x => x.ClientId),
                new CreateIndexOptions { Name = "ux_platform_calendar_settings_client", Unique = true }),
            cancellationToken: cancellationToken);
}
