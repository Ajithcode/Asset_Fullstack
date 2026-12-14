using MongoDB.Bson;
using MongoDB.Driver;
using A360.MovementCustody.Domain.Entities;
using A360.Repository.Repositories;

namespace A360.MovementCustody.Repository.Repositories;

/// <summary>Movement &amp; Custody Reports: per-client schedules and generated runs.</summary>
public interface IMovementCustodyReportRepository
{
    Task<IReadOnlyList<ReportSchedule>> GetSchedulesAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<ReportSchedule?> GetScheduleAsync(string reportCode, string? clientId, CancellationToken cancellationToken = default);

    Task SaveScheduleAsync(ReportSchedule schedule, CancellationToken cancellationToken = default);

    /// <summary>Enabled schedules of every client due at or before <paramref name="now"/>.</summary>
    Task<IReadOnlyList<ReportSchedule>> GetDueSchedulesAsync(DateTime now, CancellationToken cancellationToken = default);

    /// <summary>Marks the schedule run; false when another worker took it first.</summary>
    Task<bool> TryAdvanceAsync(ReportSchedule schedule, DateTime? expectedNextRunAt, DateTime nextRunAt, DateTime ranAt, CancellationToken cancellationToken = default);

    Task InsertRunAsync(ReportRun run, CancellationToken cancellationToken = default);

    Task<ReportRun?> GetRunAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Runs without their file, newest first.</summary>
    Task<IReadOnlyList<ReportRun>> GetRunsAsync(string? reportCode, string? clientId, DateTime? since, int limit, CancellationToken cancellationToken = default);
}

public sealed class MovementCustodyReportRepository(IMongoDatabase database) : IMovementCustodyReportRepository, IMongoIndexConfigurator
{
    public const string SchedulesCollection = "movement_custody_report_schedules";
    public const string RunsCollection = "movement_custody_report_runs";

    private readonly IMongoCollection<ReportSchedule> schedules = database.GetCollection<ReportSchedule>(SchedulesCollection);
    private readonly IMongoCollection<ReportRun> runs = database.GetCollection<ReportRun>(RunsCollection);

    public async Task<IReadOnlyList<ReportSchedule>> GetSchedulesAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await schedules.Find(item => item.ClientId == clientId && !item.IsDeleted).ToListAsync(cancellationToken);

    public async Task<ReportSchedule?> GetScheduleAsync(string reportCode, string? clientId, CancellationToken cancellationToken = default) =>
        await schedules.Find(item => item.ClientId == clientId && item.ReportCode == reportCode && !item.IsDeleted).FirstOrDefaultAsync(cancellationToken);

    public async Task SaveScheduleAsync(ReportSchedule schedule, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(schedule.Id))
        {
            schedule.Id = ObjectId.GenerateNewId().ToString();
        }

        await schedules.ReplaceOneAsync(item => item.Id == schedule.Id, schedule, new ReplaceOptions { IsUpsert = true }, cancellationToken);
    }

    public async Task<IReadOnlyList<ReportSchedule>> GetDueSchedulesAsync(DateTime now, CancellationToken cancellationToken = default) =>
        await schedules.Find(item => item.Enabled && !item.IsDeleted && item.NextRunAt != null && item.NextRunAt <= now).Limit(200).ToListAsync(cancellationToken);

    public async Task<bool> TryAdvanceAsync(
        ReportSchedule schedule, DateTime? expectedNextRunAt, DateTime nextRunAt, DateTime ranAt, CancellationToken cancellationToken = default)
    {
        var result = await schedules.UpdateOneAsync(
            item => item.Id == schedule.Id && item.NextRunAt == expectedNextRunAt,
            Builders<ReportSchedule>.Update.Set(item => item.NextRunAt, nextRunAt).Set(item => item.LastRunAt, ranAt),
            cancellationToken: cancellationToken);
        return result.ModifiedCount > 0;
    }

    public Task InsertRunAsync(ReportRun run, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(run.Id))
        {
            run.Id = ObjectId.GenerateNewId().ToString();
        }

        return runs.InsertOneAsync(run, cancellationToken: cancellationToken);
    }

    public async Task<ReportRun?> GetRunAsync(string id, CancellationToken cancellationToken = default) =>
        ObjectId.TryParse(id, out _) ? await runs.Find(item => item.Id == id).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<IReadOnlyList<ReportRun>> GetRunsAsync(string? reportCode, string? clientId, DateTime? since, int limit, CancellationToken cancellationToken = default)
    {
        var builder = Builders<ReportRun>.Filter;
        var filter = builder.Eq(item => item.ClientId, clientId);
        if (!string.IsNullOrWhiteSpace(reportCode))
        {
            filter &= builder.Eq(item => item.ReportCode, reportCode);
        }

        if (since is not null)
        {
            filter &= builder.Gte(item => item.GeneratedAt, since.Value);
        }

        return await runs.Find(filter).Project<ReportRun>(Builders<ReportRun>.Projection.Exclude(item => item.Content))
            .SortByDescending(item => item.GeneratedAt).Limit(Math.Clamp(limit, 1, 1000)).ToListAsync(cancellationToken);
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        await schedules.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<ReportSchedule>(Builders<ReportSchedule>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ReportCode),
                new CreateIndexOptions { Name = "ux_report_schedule_client_code", Unique = true }),
            new CreateIndexModel<ReportSchedule>(Builders<ReportSchedule>.IndexKeys.Ascending(x => x.Enabled).Ascending(x => x.NextRunAt),
                new CreateIndexOptions { Name = "ix_report_schedule_due" })
        ], cancellationToken);
        await runs.Indexes.CreateOneAsync(new CreateIndexModel<ReportRun>(
            Builders<ReportRun>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ReportCode).Descending(x => x.GeneratedAt),
            new CreateIndexOptions { Name = "ix_report_run_client_code_generated" }), cancellationToken: cancellationToken);
    }
}
