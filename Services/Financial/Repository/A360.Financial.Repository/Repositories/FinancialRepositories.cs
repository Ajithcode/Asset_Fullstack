using A360.Domain.Entities;
using A360.Financial.Domain.Entities;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.Financial.Repository.Repositories;

internal static class ClientFilter
{
    /// <summary>Not deleted, and the client's own or shared by every client; a null client sees everything (as in the other services).</summary>
    public static FilterDefinition<T> Visible<T>(string? clientId) where T : BaseEntity
    {
        var filter = Builders<T>.Filter;
        var visible = filter.Ne(x => x.IsDeleted, true);
        return string.IsNullOrWhiteSpace(clientId) ? visible : visible & filter.In(x => x.ClientId, new[] { clientId, null });
    }
}

public interface IFinancialEntryRepository : IMongoRepository<FinancialEntry>
{
    /// <summary>The entries of the registers; where a client has its own entry for a row, the shared one is left out.</summary>
    Task<IReadOnlyList<FinancialEntry>> GetAsync(IReadOnlyCollection<string> registers, string? clientId, CancellationToken cancellationToken = default);

    /// <summary>Stores new and changed entries together. False when another request added one of the new keys first.</summary>
    Task<bool> SaveAsync(IReadOnlyCollection<FinancialEntry> entries, CancellationToken cancellationToken = default);
}

public sealed class FinancialEntryRepository(IMongoDatabase database)
    : MongoRepository<FinancialEntry>(database.GetCollection<FinancialEntry>(CollectionName)), IFinancialEntryRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "financial_entries";

    public async Task<IReadOnlyList<FinancialEntry>> GetAsync(IReadOnlyCollection<string> registers, string? clientId, CancellationToken cancellationToken = default)
    {
        var entries = await Find(ClientFilter.Visible<FinancialEntry>(clientId) & Builders<FinancialEntry>.Filter.In(x => x.Register, registers))
            .SortBy(x => x.CreatedAt).ToListAsync(cancellationToken);
        return entries.GroupBy(x => (x.Register, x.Key.ToUpperInvariant()))
            .Select(group => group.FirstOrDefault(x => x.ClientId == clientId) ?? group.First())
            .ToList();
    }

    public async Task<bool> SaveAsync(IReadOnlyCollection<FinancialEntry> entries, CancellationToken cancellationToken = default)
    {
        if (entries.Count == 0) return true;
        var writes = entries.Select(entry =>
        {
            entry.Id ??= MongoObjectId.Create();
            return new ReplaceOneModel<FinancialEntry>(Builders<FinancialEntry>.Filter.Eq(x => x.Id, entry.Id), entry) { IsUpsert = true };
        });
        try
        {
            await Collection.BulkWriteAsync(writes, new BulkWriteOptions { IsOrdered = false }, cancellationToken);
            return true;
        }
        catch (MongoBulkWriteException<FinancialEntry> exception) when (exception.WriteErrors.All(e => e.Category == ServerErrorCategory.DuplicateKey))
        {
            return false;
        }
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<FinancialEntry>(
            Builders<FinancialEntry>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Register).Ascending(x => x.Key),
            new CreateIndexOptions<FinancialEntry>
            {
                Name = "ux_financial_entry", Unique = true, Collation = new Collation("en", strength: CollationStrength.Secondary),
                PartialFilterExpression = Builders<FinancialEntry>.Filter.Eq(x => x.IsDeleted, false)
            }), cancellationToken: cancellationToken);
}

public interface IFinancialSettingsRepository
{
    /// <summary>The client's settings, else the shared ones, else null.</summary>
    Task<FinancialSettings?> GetAsync(string? clientId, CancellationToken cancellationToken = default);

    Task SaveAsync(FinancialSettings settings, CancellationToken cancellationToken = default);
}

public sealed class FinancialSettingsRepository(IMongoDatabase database) : IFinancialSettingsRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "financial_settings";

    private readonly IMongoCollection<FinancialSettings> _collection = database.GetCollection<FinancialSettings>(CollectionName);

    public async Task<FinancialSettings?> GetAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var found = await _collection.Find(Builders<FinancialSettings>.Filter.In(x => x.ClientId, new[] { clientId, null })).ToListAsync(cancellationToken);
        return found.FirstOrDefault(x => x.ClientId == clientId) ?? found.FirstOrDefault();
    }

    public Task SaveAsync(FinancialSettings settings, CancellationToken cancellationToken = default)
    {
        settings.Id ??= MongoObjectId.Create();
        return _collection.ReplaceOneAsync(x => x.Id == settings.Id, settings, new ReplaceOptions { IsUpsert = true }, cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        _collection.Indexes.CreateOneAsync(new CreateIndexModel<FinancialSettings>(
            Builders<FinancialSettings>.IndexKeys.Ascending(x => x.ClientId), new CreateIndexOptions { Name = "ux_financial_settings", Unique = true }),
            cancellationToken: cancellationToken);
}

public interface IFinancialReportRepository
{
    Task AddRunAsync(FinancialReportRun run, CancellationToken cancellationToken = default);

    /// <summary>Newest first, without the files.</summary>
    Task<IReadOnlyList<FinancialReportRun>> GetRunsAsync(string? clientId, DateTime? from, DateTime? before, int limit, CancellationToken cancellationToken = default);

    Task<FinancialReportRun?> GetRunAsync(string id, string? clientId, CancellationToken cancellationToken = default);

    Task AddScheduleAsync(FinancialReportSchedule schedule, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FinancialReportSchedule>> GetSchedulesAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<FinancialReportSchedule?> RemoveScheduleAsync(string id, string? clientId, string? by, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FinancialReportSchedule>> GetDueAsync(DateTime now, int limit, CancellationToken cancellationToken = default);

    /// <summary>Moves the schedule to its next run; false when another instance already took this one.</summary>
    Task<bool> TryClaimAsync(FinancialReportSchedule schedule, DateTime next, CancellationToken cancellationToken = default);
}

public sealed class FinancialReportRepository(IMongoDatabase database) : IFinancialReportRepository, IMongoIndexConfigurator
{
    public const string RunsCollection = "financial_report_runs";
    public const string SchedulesCollection = "financial_report_schedules";

    private readonly IMongoCollection<FinancialReportRun> _runs = database.GetCollection<FinancialReportRun>(RunsCollection);
    private readonly IMongoCollection<FinancialReportSchedule> _schedules = database.GetCollection<FinancialReportSchedule>(SchedulesCollection);

    public Task AddRunAsync(FinancialReportRun run, CancellationToken cancellationToken = default)
    {
        run.Id ??= MongoObjectId.Create();
        return _runs.InsertOneAsync(run, cancellationToken: cancellationToken);
    }

    public async Task<IReadOnlyList<FinancialReportRun>> GetRunsAsync(string? clientId, DateTime? from, DateTime? before, int limit, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter.Visible<FinancialReportRun>(clientId);
        if (from is not null) filter &= Builders<FinancialReportRun>.Filter.Gte(x => x.CreatedAt, from);
        if (before is not null) filter &= Builders<FinancialReportRun>.Filter.Lt(x => x.CreatedAt, before);
        return await _runs.Find(filter).SortByDescending(x => x.CreatedAt).Limit(limit)
            .Project<FinancialReportRun>(Builders<FinancialReportRun>.Projection.Exclude(x => x.Content).Exclude(x => x.PreviewColumns).Exclude(x => x.PreviewRows)).ToListAsync(cancellationToken);
    }

    public async Task<FinancialReportRun?> GetRunAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id)
            ? await _runs.Find(ClientFilter.Visible<FinancialReportRun>(clientId) & Builders<FinancialReportRun>.Filter.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken)
            : null;

    public Task AddScheduleAsync(FinancialReportSchedule schedule, CancellationToken cancellationToken = default)
    {
        schedule.Id ??= MongoObjectId.Create();
        return _schedules.InsertOneAsync(schedule, cancellationToken: cancellationToken);
    }

    public async Task<IReadOnlyList<FinancialReportSchedule>> GetSchedulesAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await _schedules.Find(ClientFilter.Visible<FinancialReportSchedule>(clientId)).SortByDescending(x => x.CreatedAt).ToListAsync(cancellationToken);

    public async Task<FinancialReportSchedule?> RemoveScheduleAsync(string id, string? clientId, string? by, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id)
            ? await _schedules.FindOneAndUpdateAsync(
                ClientFilter.Visible<FinancialReportSchedule>(clientId) & Builders<FinancialReportSchedule>.Filter.Eq(x => x.Id, id),
                Builders<FinancialReportSchedule>.Update.Set(x => x.IsDeleted, true).Set(x => x.UpdatedAt, DateTime.UtcNow).Set(x => x.UpdatedBy, by),
                cancellationToken: cancellationToken)
            : null;

    public async Task<IReadOnlyList<FinancialReportSchedule>> GetDueAsync(DateTime now, int limit, CancellationToken cancellationToken = default) =>
        await _schedules.Find(x => !x.IsDeleted && x.NextRun <= now).SortBy(x => x.NextRun).Limit(limit).ToListAsync(cancellationToken);

    public async Task<bool> TryClaimAsync(FinancialReportSchedule schedule, DateTime next, CancellationToken cancellationToken = default)
    {
        var due = schedule.NextRun;
        var result = await _schedules.UpdateOneAsync(x => x.Id == schedule.Id && x.NextRun == due && !x.IsDeleted,
            Builders<FinancialReportSchedule>.Update.Set(x => x.NextRun, next), cancellationToken: cancellationToken);
        return result.ModifiedCount == 1;
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        await _runs.Indexes.CreateOneAsync(new CreateIndexModel<FinancialReportRun>(
            Builders<FinancialReportRun>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.CreatedAt), new CreateIndexOptions { Name = "ix_financial_run_client_date" }),
            cancellationToken: cancellationToken);
        await _schedules.Indexes.CreateOneAsync(new CreateIndexModel<FinancialReportSchedule>(
            Builders<FinancialReportSchedule>.IndexKeys.Ascending(x => x.NextRun), new CreateIndexOptions { Name = "ix_financial_schedule_next" }),
            cancellationToken: cancellationToken);
    }
}
