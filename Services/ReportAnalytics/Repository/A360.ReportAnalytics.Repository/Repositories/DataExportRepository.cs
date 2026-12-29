using MongoDB.Driver;
using A360.Domain.Entities;
using A360.Repository.Repositories;
using A360.ReportAnalytics.Domain.Entities;

namespace A360.ReportAnalytics.Repository.Repositories;

/// <summary>Export jobs, their runs, registered connections and the access log. Every read names the tenant and client it is for.</summary>
public sealed class DataExportRepository(IMongoDatabase database) : IMongoIndexConfigurator
{
    /// <summary>A run still marked after this long was cut off by a restart and may be started again.</summary>
    private static readonly TimeSpan RunTimeout = TimeSpan.FromMinutes(30);

    private readonly IMongoCollection<ExportJob> _jobs = database.GetCollection<ExportJob>("DataExportJob");
    private readonly IMongoCollection<ExportRun> _runs = database.GetCollection<ExportRun>("DataExportRun");
    private readonly IMongoCollection<ExportConnection> _connections = database.GetCollection<ExportConnection>("DataExportConnection");
    private readonly IMongoCollection<ExportAccessLog> _logs = database.GetCollection<ExportAccessLog>("DataExportAccessLog");

    public async Task<IReadOnlyList<ExportJob>> JobsAsync(string? tenantId, string? clientId, CancellationToken ct) =>
        await _jobs.Find(job => job.TenantId == tenantId && job.ClientId == clientId).SortByDescending(job => job.CreatedAt).ToListAsync(ct);

    public async Task<ExportJob?> JobAsync(string jobId, string? tenantId, string? clientId, CancellationToken ct) =>
        await _jobs.Find(job => job.JobId == jobId && job.TenantId == tenantId && job.ClientId == clientId).FirstOrDefaultAsync(ct);

    public Task CreateJobAsync(ExportJob job, CancellationToken ct) => _jobs.InsertOneAsync(WithId(job), cancellationToken: ct);

    /// <summary>Saves the job's settings only, so a run finishing at the same moment keeps its result.</summary>
    public async Task<ExportJob?> SaveSettingsAsync(ExportJob job, CancellationToken ct) => await _jobs.FindOneAndUpdateAsync(
        Builders<ExportJob>.Filter.Eq(row => row.Id, job.Id),
        Builders<ExportJob>.Update.Set(row => row.Name, job.Name).Set(row => row.DatasetId, job.DatasetId).Set(row => row.Format, job.Format)
            .Set(row => row.Delivery, job.Delivery).Set(row => row.Target, job.Target).Set(row => row.Frequency, job.Frequency).Set(row => row.Time, job.Time)
            .Set(row => row.Fields, job.Fields).Set(row => row.Filters, job.Filters).Set(row => row.Encrypted, job.Encrypted).Set(row => row.Status, job.Status)
            .Set(row => row.NextRunAt, job.NextRunAt).Set(row => row.UpdatedAt, job.UpdatedAt).Set(row => row.UpdatedBy, job.UpdatedBy),
        new FindOneAndUpdateOptions<ExportJob> { ReturnDocument = ReturnDocument.After }, ct);

    public async Task<bool> DeleteJobAsync(string id, CancellationToken ct) => (await _jobs.DeleteOneAsync(job => job.Id == id, ct)).DeletedCount > 0;

    public async Task<IReadOnlyList<ExportJob>> DueJobsAsync(DateTime now, int limit, CancellationToken ct) =>
        await _jobs.Find(job => job.Status == "Active" && job.NextRunAt <= now).SortBy(job => job.NextRunAt).Limit(limit).ToListAsync(ct);

    /// <summary>Marks the job as running for one caller; false when it already runs or, for a scheduled run, was taken or changed meanwhile.</summary>
    public async Task<bool> TryStartAsync(ExportJob job, DateTime now, DateTime? due, DateTime? next, CancellationToken ct)
    {
        var filter = Builders<ExportJob>.Filter;
        var free = filter.Eq(row => row.Id, job.Id) & (filter.Eq(row => row.RunningSince, null) | filter.Lt(row => row.RunningSince, now - RunTimeout));
        var update = Builders<ExportJob>.Update.Set(row => row.RunningSince, now);
        if (due is not null)
        {
            free &= filter.Eq(row => row.NextRunAt, due) & filter.Eq(row => row.Status, "Active");
            update = update.Set(row => row.NextRunAt, next);
        }

        return (await _jobs.UpdateOneAsync(free, update, cancellationToken: ct)).ModifiedCount == 1;
    }

    public async Task FinishAsync(ExportJob job, ExportRun run, CancellationToken ct)
    {
        await _runs.InsertOneAsync(WithId(run), cancellationToken: ct);
        await _jobs.UpdateOneAsync(row => row.Id == job.Id,
            Builders<ExportJob>.Update.Set(row => row.RunningSince, null).Set(row => row.LastRunAt, run.StartedAt).Set(row => row.LastResult, run.Result)
                .Set(row => row.LastError, run.Error).Set(row => row.LastSizeBytes, run.SizeBytes), cancellationToken: ct);
    }

    public async Task<IReadOnlyList<ExportRun>> RunsAsync(string? tenantId, string? clientId, string? jobId, DateTime? since, int limit, CancellationToken ct) =>
        await _runs.Find(run => run.TenantId == tenantId && run.ClientId == clientId && (jobId == null || run.JobId == jobId) && (since == null || run.StartedAt >= since))
            .SortByDescending(run => run.StartedAt).Limit(limit).ToListAsync(ct);

    public async Task<long> DeliveredBytesAsync(string? tenantId, string? clientId, CancellationToken ct) =>
        (await _runs.Aggregate().Match(run => run.TenantId == tenantId && run.ClientId == clientId && run.Result == "Success")
            .Group(run => 1, group => new { Bytes = group.Sum(run => run.SizeBytes) }).FirstOrDefaultAsync(ct))?.Bytes ?? 0;

    public async Task<IReadOnlyList<ExportConnection>> ConnectionsAsync(string? tenantId, string? clientId, CancellationToken ct) =>
        await _connections.Find(row => row.TenantId == tenantId && row.ClientId == clientId).SortBy(row => row.Name).ToListAsync(ct);

    public Task CreateConnectionAsync(ExportConnection connection, CancellationToken ct) => _connections.InsertOneAsync(WithId(connection), cancellationToken: ct);

    public Task SaveConnectionAsync(ExportConnection connection, CancellationToken ct) => _connections.ReplaceOneAsync(row => row.Id == connection.Id, connection, cancellationToken: ct);

    public async Task<bool> DeleteConnectionAsync(string id, CancellationToken ct) => (await _connections.DeleteOneAsync(row => row.Id == id, ct)).DeletedCount > 0;

    public Task LogAsync(ExportAccessLog log, CancellationToken ct) => _logs.InsertOneAsync(WithId(log), cancellationToken: ct);

    public async Task<IReadOnlyList<ExportAccessLog>> LogsAsync(string? tenantId, string? clientId, DateTime? since, int limit, CancellationToken ct) =>
        await _logs.Find(log => log.TenantId == tenantId && log.ClientId == clientId && (since == null || log.At >= since)).SortByDescending(log => log.At).Limit(limit).ToListAsync(ct);

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        await _jobs.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<ExportJob>(Builders<ExportJob>.IndexKeys.Ascending(job => job.JobId), new CreateIndexOptions { Name = "ux_data_export_job_id", Unique = true }),
            new CreateIndexModel<ExportJob>(Builders<ExportJob>.IndexKeys.Ascending(job => job.Status).Ascending(job => job.NextRunAt), new CreateIndexOptions { Name = "ix_data_export_job_due" })
        ], cancellationToken);
        await _runs.Indexes.CreateOneAsync(new CreateIndexModel<ExportRun>(
            Builders<ExportRun>.IndexKeys.Ascending(run => run.TenantId).Ascending(run => run.ClientId).Descending(run => run.StartedAt),
            new CreateIndexOptions { Name = "ix_data_export_run_tenant_started" }), cancellationToken: cancellationToken);
        await _logs.Indexes.CreateOneAsync(new CreateIndexModel<ExportAccessLog>(
            Builders<ExportAccessLog>.IndexKeys.Ascending(log => log.TenantId).Ascending(log => log.ClientId).Descending(log => log.At),
            new CreateIndexOptions { Name = "ix_data_export_log_tenant_at" }), cancellationToken: cancellationToken);
    }

    private static T WithId<T>(T entity) where T : BaseEntity
    {
        if (string.IsNullOrWhiteSpace(entity.Id))
        {
            entity.Id = MongoObjectId.Create();
        }

        return entity;
    }
}
