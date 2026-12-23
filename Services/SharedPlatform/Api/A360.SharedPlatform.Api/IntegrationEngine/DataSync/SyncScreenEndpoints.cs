using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;
using A360.SharedPlatform.Api.RbacSecurityEngine.Shared;

namespace A360.SharedPlatform.Api.IntegrationEngine.DataSync;

/// <summary>One mapping line as the screens show it: Asset360 field ⇄ the outside system's field.</summary>
public sealed record SyncMappingRow(
    string? Asset360Field, string? ExternalField, string? Transform = null, string? Value = null, bool Required = false, string? Asset360Label = null);

/// <summary>A job's mapping to save; KeyField is the Asset360 field that identifies a record.</summary>
/// <remarks>
/// Also, saved together with the rows: Calls (none: as they are), and which mapped field holds when a record last changed
/// with the query parameter it is asked by (for Changed Records Only and Latest Update Wins).
/// </remarks>
public sealed record SaveSyncMappingRequest(
    List<SyncMappingRow>? Rows, string? KeyField, SaveSyncCallsRequest? Calls = null, string? WatermarkField = null, string? WatermarkParam = null);

/// <summary>
/// The outside system's calls a job uses, as paths on the system's address: where records are read (and where the list is in
/// the answer), and where changed ones are sent ({field} is filled from the record). Empty: none.
/// </summary>
public sealed record SaveSyncCallsRequest(string? ReadMethod, string? ReadPath, string? ListAt, string? SendMethod, string? SendPath);

/// <summary>Keep: Asset360, or Source (the outside system's version).</summary>
public sealed record ResolveSyncConflictRequest(string? Keep);

/// <summary>A row of the Data Sync Jobs list (and the ERP screen's Integration Flows).</summary>
public sealed record SyncJobRow(
    string Id, string Code, string Name, string Entity, string? RecordType, string SourceSystemId, string SourceSystemCode, string SourceSystemName, string? SourceVendor,
    string? TargetModule, string SyncType, string Schedule, DateTime? LastRunAt, string LastRunStatus, string Status, bool Running, bool Ready, List<string> Missing,
    int MappedFields, string ConflictRule, string RetryPolicy, string DataScope, string Filters, DateTime? NextRunAt)
{
    /// <summary>Real-time, Scheduled or Event-based.</summary>
    public string Trigger { get; init; } = "";

    /// <summary>What a run does, in order.</summary>
    public List<string> Steps { get; init; } = [];
}

/// <summary>
/// Data Sync screen: the tiles, the jobs list (search, source, target, status, paging), export, everything the Create Sync
/// Job form offers, recent runs, and each job's field mapping as Asset360 ⇄ outside rows. Jobs are created, changed, run
/// and deleted through /sync/jobs.
/// </summary>
public static class SyncScreenEndpoints
{
    public static void MapSyncScreenEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/integration-engine/sync").WithTags("Integration Engine · Data Sync");
        group.MapGet("/board", BoardAsync).WithName("GetSyncJobBoard");
        group.MapGet("/summary", SummaryAsync).WithName("GetSyncSummary");
        group.MapGet("/form-options", FormOptionsAsync).WithName("GetSyncJobFormOptions");
        group.MapGet("/export", ExportAsync).WithName("ExportSyncJobs");
        group.MapGet("/runs/recent", RecentRunsAsync).WithName("GetRecentSyncRuns");
        group.MapGet("/runs/list", RunListAsync).WithName("ListSyncRuns");
        group.MapGet("/monitoring", MonitoringAsync).WithName("GetSyncMonitoring");
        group.MapGet("/conflicts", ConflictsAsync).WithName("GetSyncConflicts");
        group.MapPost("/jobs/{id}/conflicts/{recordId}", ResolveAsync).WithName("ResolveSyncConflict");
        group.MapGet("/mappings", MappingsAsync).WithName("GetSyncMappings");
        group.MapPost("/jobs/{id}/mapping/rows", AddRowAsync).WithName("AddSyncMappingRow");
        group.MapDelete("/jobs/{id}/mapping/rows", RemoveRowAsync).WithName("RemoveSyncMappingRow");
        group.MapGet("/jobs/{id}/mapping", MappingAsync).WithName("GetSyncJobMapping");
        group.MapPut("/jobs/{id}/mapping", SaveMappingAsync).WithName("SaveSyncJobMapping");

        routes.MapGet("/api/integration-engine/data-objects", (string? module) => Results.Ok(
                IntegrationDataObjects.All.Where(o => module is null || o.Module.Equals(module, StringComparison.OrdinalIgnoreCase))))
            .WithTags("Integration Engine · Data Sync").WithName("GetIntegrationDataObjects");
    }

    public static async Task<List<SyncJobRow>> RowsAsync(
        string? clientId, IReadOnlyList<SyncJob> jobs, IntegrationSystemRepository systems, CancellationToken cancellationToken)
    {
        var bySystem = (await systems.SearchAsync(clientId, null, null, null, cancellationToken)).ToDictionary(s => s.Id);
        var now = DateTime.UtcNow;
        return jobs.Select(j => Row(j, bySystem.GetValueOrDefault(j.SystemId), now)).ToList();
    }

    public static SyncJobRow Row(SyncJob j, IntegrationSystem? system, DateTime now)
    {
        var running = j.LeaseUntil > now;
        var missing = SyncJobSetup.Missing(j);
        return new SyncJobRow(
            j.Id, j.Code, j.Name, j.Entity, j.RecordType, j.SystemId, j.SystemCode, system?.Name ?? j.SystemCode, system?.Vendor, j.TargetModule, j.Direction,
            SyncSchedule.Label(j), j.LastRunAt, running ? "Running" : IntegrationLabels.Run(j.LastRunStatus),
            j.Status == SyncJobStatus.Active ? missing.Count > 0 ? "Setup Needed" : "Active" : "Disabled", running, missing.Count == 0, missing, j.Fields.Count,
            SyncConflictRules.Label(j.ConflictRule, system?.Name), SyncRetryPolicy.Label(j.RetryAttempts, j.RetryDelaysMinutes), SyncDataScopes.Of(j.Mode),
            SyncFilters.Readable(j.Filters, DataOf(j)), j.NextRunAt) { Trigger = SyncSchedule.Trigger(j), Steps = StepsOf(j) };
    }

    private static IntegrationDataObject? DataOf(SyncJob job) => IntegrationDataObjects.Find(job.RecordType) ?? IntegrationDataObjects.Find(job.Entity);

    private static List<string> StepsOf(SyncJob j)
    {
        var steps = new List<string>();
        var takesIn = IntegrationDirections.TakesIn(j.Direction);
        if (takesIn) steps.Add(j.EndpointCode is null ? "Receive pushed records" : "Read records");
        if (IntegrationDirections.SendsOut(j.Direction)) steps.Add("Collect changed Asset360 records");
        if (j.Fields.Count > 0) steps.Add($"Map {j.Fields.Count} field(s)");
        if (j.Filters.Count > 0) steps.Add($"Apply {j.Filters.Count} filter(s)");
        if (j.Direction == IntegrationDirections.BiDirectional) steps.Add("Settle conflicts");
        if (takesIn) steps.Add("Keep new and changed records");
        if (IntegrationDirections.SendsOut(j.Direction)) steps.Add("Send to the system");
        if (j.RetryAttempts > 0) steps.Add($"Retry up to {j.RetryAttempts} time(s)");
        return steps;
    }

    private static IEnumerable<SyncJobRow> Filter(IEnumerable<SyncJobRow> rows, string? search, string? source, string? target, string? status, string? syncType) =>
        rows.Where(r =>
            (string.IsNullOrWhiteSpace(source) || r.SourceSystemId == source.Trim() || r.SourceSystemCode.Equals(source.Trim(), StringComparison.OrdinalIgnoreCase)
             || r.SourceSystemName.Equals(source.Trim(), StringComparison.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(target) || string.Equals(r.TargetModule, target.Trim(), StringComparison.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(syncType) || r.SyncType.Equals(syncType.Trim(), StringComparison.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(status) || r.LastRunStatus.Equals(status.Trim(), StringComparison.OrdinalIgnoreCase) || r.Status.Equals(status.Trim(), StringComparison.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(search) || new[] { r.Name, r.Code, r.SourceSystemName, r.TargetModule, r.Entity, r.RecordType }
                .Any(v => v?.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) == true)));

    /// <summary>status: Success, Partial, Failed, Running, Never Run (last run), or Active, Disabled, Setup Needed (the job).</summary>
    private static Task<IResult> BoardAsync(
        string? search, string? source, string? target, string? status, string? syncType, int? page, int? pageSize, HttpContext context, SyncJobRepository jobs,
        IntegrationSystemRepository systems, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = await jobs.SearchAsync(caller.ClientId, null, null, null, null, cancellationToken);
            var rows = Filter(await RowsAsync(caller.ClientId, all, systems, cancellationToken), search, source, target, status, syncType)
                .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
            return Results.Ok(IntegrationPage<SyncJobRow>.Slice(rows, page, pageSize, 5));
        }, A360Actions.View);

    /// <summary>Tiles: Total Sync Jobs, Active Jobs, Running Now, Completed (24 hrs), Failed (24 hrs), plus records moved in 24 hours.</summary>
    private static Task<IResult> SummaryAsync(
        HttpContext context, SyncJobRepository jobs, SyncRunRepository runs, SyncRecordRepository records, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var all = await jobs.SearchAsync(caller.ClientId, null, null, null, null, cancellationToken);
            var day = await runs.StatsByJobAsync(caller.ClientId, now.AddHours(-24), null, cancellationToken);
            return Results.Ok(new
            {
                TotalSyncJobs = all.Count, ActiveJobs = all.Count(j => j.Status == SyncJobStatus.Active), RunningNow = all.Count(j => j.LeaseUntil > now),
                ConflictsToReview = (await records.ConflictsAsync(all.Select(j => j.Id).ToList(), 0, cancellationToken)).Total,
                SetupNeeded = all.Count(j => j.Status == SyncJobStatus.Active && !SyncJobSetup.Ready(j)),
                Completed24Hours = day.Sum(d => d.Succeeded + d.WithErrors), Failed24Hours = day.Sum(d => d.Failed), Records24Hours = day.Sum(d => d.Records),
                SuccessRate24Hours = IntegrationLabels.Percent(day.Sum(d => d.Succeeded), day.Sum(d => d.Runs - d.Running))
            });
        }, A360Actions.View);

    /// <summary>Everything the Create Sync Job form lists; conflict rules are worded per source system.</summary>
    private static Task<IResult> FormOptionsAsync(
        string? sourceSystemId, HttpContext context, IntegrationSystemRepository systems, IntegrationEndpointRepository endpoints, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var sources = (await systems.SearchAsync(caller.ClientId, null, null, null, cancellationToken)).Where(s => s.Status != IntegrationSystemStatus.Inactive).ToList();
            var source = sourceSystemId is null ? null : sources.FirstOrDefault(s => s.Id == sourceSystemId || s.Code.Equals(sourceSystemId, StringComparison.OrdinalIgnoreCase));
            var apis = source is null ? [] : await endpoints.SearchAsync(caller.ClientId, source.Id, IntegrationEndpointStatus.Active, null, null, cancellationToken);
            return Results.Ok(new
            {
                SourceSystems = sources.Select(s => new { s.Id, s.Code, s.Name, s.Vendor, s.Category, s.SystemType }),
                TargetModules = IntegrationDataObjects.Modules, SyncTypes = IntegrationDirections.WithBoth, Schedules = SyncSchedule.Presets,
                RecordTypes = IntegrationDataObjects.RecordTypes, DataObjects = IntegrationDataObjects.All.Select(o => new { o.Name, o.Module, o.RecordType }),
                ConflictRules = SyncConflictRules.All.Select(r => new { Value = r, Label = SyncConflictRules.Label(r, source?.Name) }),
                DataScopes = SyncDataScopes.Presets, RetryPolicies = SyncRetryPolicy.Presets, FilterOperators = SyncFilterOperators.All, Transforms = IntegrationTransforms.All,
                Apis = apis.Select(a => new { a.Code, a.Name, a.Method, a.Path })
            });
        }, A360Actions.View);

    private static Task<IResult> ExportAsync(
        string? format, string? ids, string? search, string? source, string? target, string? status, string? syncType, HttpContext context, SyncJobRepository jobs,
        IntegrationSystemRepository systems, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = await jobs.SearchAsync(caller.ClientId, null, null, null, null, cancellationToken);
            var chosen = IntegrationText.List(ids?.Split(','));
            var rows = Filter(await RowsAsync(caller.ClientId, all, systems, cancellationToken), search, source, target, status, syncType)
                .Where(r => chosen.Count == 0 || chosen.Contains(r.Id));
            return RbacExport.File(format, "data-sync-jobs",
                ["Code", "Sync Job Name", "Source System", "Target Module", "Record Type", "Sync Type", "Schedule", "Last Run (UTC)", "Last Run Status", "Status",
                 "Mapped Fields", "Conflict Rule", "Retry Policy"],
                rows.Select(r => new[]
                {
                    r.Code, r.Name, r.SourceSystemName, r.TargetModule, r.RecordType, r.SyncType, r.Schedule, r.LastRunAt?.ToString("yyyy-MM-dd HH:mm"), r.LastRunStatus,
                    r.Status, r.MappedFields.ToString(), r.ConflictRule, r.RetryPolicy
                }));
        }, A360Actions.View);

    /// <summary>Recent Sync Runs (and the ERP screen's Sync Jobs): job name, type, start, duration, records, status.</summary>
    private static Task<IResult> RecentRunsAsync(
        string? jobId, int? limit, HttpContext context, SyncJobRepository jobs, SyncRunRepository runs, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = await jobs.SearchAsync(caller.ClientId, null, null, null, null, cancellationToken);
            return Results.Ok(await RunRowsAsync(caller.ClientId, all, jobId is null ? null : [jobId], limit ?? 10, runs, cancellationToken));
        }, A360Actions.View);

    public static async Task<List<object>> RunRowsAsync(
        string? clientId, IReadOnlyList<SyncJob> jobs, IReadOnlyCollection<string>? jobIds, int limit, SyncRunRepository runs, CancellationToken cancellationToken)
    {
        return RunRows(await runs.RecentAsync(clientId, jobIds, limit, cancellationToken), jobs);
    }

    /// <summary>Recent Sync Runs of a period, newest first, with how many there are (jobId, or systemId for a system's jobs).</summary>
    private static Task<IResult> RunListAsync(
        string? jobId, string? systemId, DateTime? from, DateTime? to, int? limit, HttpContext context, SyncJobRepository jobs, SyncRunRepository runs,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = await jobs.SearchAsync(caller.ClientId, null, null, null, null, cancellationToken);
            var ids = jobId is not null ? new List<string> { jobId } : systemId is not null ? all.Where(j => j.SystemId == systemId).Select(j => j.Id).ToList() : null;
            var (items, total) = await runs.ListAsync(new SyncRunQuery(caller.ClientId, ids, from?.ToUniversalTime(), to?.ToUniversalTime()), Math.Clamp(limit ?? 5, 1, 200), cancellationToken);
            return Results.Ok(new { Items = RunRows(items, all), Total = total });
        }, A360Actions.View);

    /// <summary>Sync Monitoring and Sync Summary: records and success per day (UTC, every day listed), and the totals of the period.</summary>
    private static Task<IResult> MonitoringAsync(
        int? days, HttpContext context, SyncRunRepository runs, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(Monitoring(await runs.DailyAsync(caller.ClientId, DateTime.UtcNow.Date.AddDays(1 - Math.Clamp(days ?? 7, 1, 90)), cancellationToken),
                DateTime.UtcNow.Date, Math.Clamp(days ?? 7, 1, 90))), A360Actions.View);

    public sealed record SyncMonitorPoint(DateTime Day, long Runs, long Records, long FailedRecords, double? SuccessRate);

    public sealed record SyncMonitor(
        int Days, long Runs, long Records, long Successful, long Failed, double? SuccessfulPercent, double? FailedPercent, long Retries, double? AverageSeconds,
        List<SyncMonitorPoint> Points);

    public static SyncMonitor Monitoring(IReadOnlyList<SyncRunDay> found, DateTime today, int days)
    {
        static long Ok(long records, long failed) => Math.Max(0, records - failed);
        var byDay = found.ToDictionary(d => d.Day.Date);
        var points = Enumerable.Range(0, days).Select(i => today.AddDays(i + 1 - days)).Select(day => byDay.TryGetValue(day, out var d)
            ? new SyncMonitorPoint(day, d.Runs, d.Records, d.FailedRecords, d.Records > 0 ? IntegrationLabels.Percent(Ok(d.Records, d.FailedRecords), d.Records)
                : IntegrationLabels.Percent(d.Succeeded, d.Runs))
            : new SyncMonitorPoint(day, 0, 0, 0, null)).ToList();
        var (runs, records, failed) = (found.Sum(d => d.Runs), found.Sum(d => d.Records), found.Sum(d => d.FailedRecords));
        return new SyncMonitor(days, runs, records, Ok(records, failed), failed, IntegrationLabels.Percent(Ok(records, failed), records),
            IntegrationLabels.Percent(Math.Min(failed, records), records), found.Sum(d => d.Retries), runs == 0 ? null : Math.Round(found.Sum(d => d.DurationSeconds) / runs, 1), points);
    }

    /// <summary>Records changed on both sides whose job leaves the choice to people (conflict rule Manual Review).</summary>
    private static Task<IResult> ConflictsAsync(
        string? jobId, int? limit, HttpContext context, SyncJobRepository jobs, SyncRecordRepository records, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = (await jobs.SearchAsync(caller.ClientId, null, null, null, null, cancellationToken)).Where(j => jobId is null || j.Id == jobId).ToDictionary(j => j.Id);
            var (items, total) = await records.ConflictsAsync(all.Keys.ToList(), Math.Clamp(limit ?? 20, 1, 200), cancellationToken);
            return Results.Ok(new
            {
                Total = total,
                Items = items.Select(r =>
                {
                    var job = all[r.JobId];
                    var (asset, outside) = (IntegrationJson.FromBson(r.Data), IntegrationJson.FromBson(r.ConflictData ?? []));
                    var data = DataOf(job);
                    return new
                    {
                        r.Id, r.JobId, JobName = job.Name, SystemCode = job.SystemCode, r.Key, Since = r.ConflictAt,
                        Differences = job.Fields.Select(f => f.Target).Distinct()
                            .Select(t => new { Field = IntegrationDataObjects.LabelOf(data, t) ?? t, Asset360 = IntegrationJson.Text(IntegrationJson.Get(asset, t)), Source = IntegrationJson.Text(IntegrationJson.Get(outside, t)) })
                            .Where(d => d.Asset360 != d.Source).ToList()
                    };
                }).ToList()
            });
        }, A360Actions.View);

    private static Task<IResult> ResolveAsync(
        string id, string recordId, ResolveSyncConflictRequest request, HttpContext context, SyncJobRepository jobs, SyncService sync, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await jobs.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } job) return Results.NotFound();
            var keep = IntegrationText.Pick(request.Keep, ["Asset360", "Source"], "");
            if (keep.Length == 0) throw new IntegrationValidationException(new IntegrationErrors { { "Keep", "Keep Asset360 or Source" } });
            if (job.LeaseUntil > DateTime.UtcNow) return Results.Conflict(new { message = $"{job.Name} is running. Choose when the run has finished." });
            var record = await sync.ResolveAsync(job, recordId, keep == "Asset360", cancellationToken);
            await eventLogger.LogAsync("SyncJob", job.Id, $"{job.Code} {record.Key}: kept {(keep == "Asset360" ? "Asset360's version" : $"{job.SystemCode}'s version")}", EventAction.Updated, cancellationToken);
            return Results.Ok(SyncRecordView.From(record));
        }, A360Actions.Edit);

    /// <summary>The Data Mapping tab: every job's mapped fields in one list.</summary>
    private static Task<IResult> MappingsAsync(
        string? search, string? system, string? jobId, HttpContext context, SyncJobRepository jobs, IntegrationSystemRepository systems, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var names = (await systems.SearchAsync(caller.ClientId, null, null, null, cancellationToken)).ToDictionary(s => s.Id, s => s.Name);
            var rows = (await jobs.SearchAsync(caller.ClientId, null, null, null, null, cancellationToken))
                .Where(j => jobId is null || j.Id == jobId).OrderBy(j => j.Name, StringComparer.OrdinalIgnoreCase)
                .SelectMany(j => RowsOf(j).Select(r => new
                {
                    JobId = j.Id, JobName = j.Name, SystemId = j.SystemId, SystemName = names.GetValueOrDefault(j.SystemId, j.SystemCode), j.Direction, r.Asset360Field, r.Asset360Label,
                    r.ExternalField, r.Transform, r.Value, r.Required, IsKey = r.Asset360Field is not null && r.Asset360Field == KeyOf(j)
                }))
                .Where(r => (string.IsNullOrWhiteSpace(system) || r.SystemId == system)
                            && (string.IsNullOrWhiteSpace(search) || new[] { r.Asset360Field, r.Asset360Label, r.ExternalField, r.JobName }
                                .Any(v => v?.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) == true))).ToList();
            return Results.Ok(rows);
        }, A360Actions.View);

    private static Task<IResult> AddRowAsync(
        string id, SyncMappingRow row, HttpContext context, SyncJobRepository jobs, IntegrationSystemRepository systems, IntegrationEndpointRepository endpoints,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await jobs.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } job) return Results.NotFound();
            await SaveRowsAsync(job, [.. RowsOf(job), row], KeyOf(job) ?? (DataOf(job) is null ? row.Asset360Field : null), jobs, systems, endpoints, caller, eventLogger, cancellationToken);
            return Results.Ok(MappingView(job));
        }, A360Actions.Edit);

    private static Task<IResult> RemoveRowAsync(
        string id, string? asset360Field, string? externalField, HttpContext context, SyncJobRepository jobs, IntegrationSystemRepository systems,
        IntegrationEndpointRepository endpoints, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await jobs.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } job) return Results.NotFound();
            var rows = RowsOf(job);
            var left = rows.Where(r => !(r.Asset360Field == IntegrationText.Clean(asset360Field) && r.ExternalField == IntegrationText.Clean(externalField))).ToList();
            if (left.Count == rows.Count) return Results.NotFound();
            if (left.Count > 0 && KeyOf(job) is { } key && !left.Any(r => r.Asset360Field == key))
                return Results.Conflict(new { message = $"{asset360Field} identifies the records of {job.Name}: remove the other fields first, or choose another key in the job's setup." });
            await SaveRowsAsync(job, left, KeyOf(job), jobs, systems, endpoints, caller, eventLogger, cancellationToken);
            return Results.Ok(MappingView(job));
        }, A360Actions.Edit);

    /// <summary>
    /// The system's calls a job uses. A call the system already has (same method and path) is used again; others are added to
    /// its APIs.
    /// </summary>
    public static async Task<(IntegrationEndpoint? Read, IntegrationEndpoint? Send)> CallsAsync(
        SyncJob job, SaveSyncCallsRequest request, IntegrationSystemRepository systems, IntegrationEndpointRepository endpoints, string actor, DateTime now,
        CancellationToken cancellationToken)
    {
        var errors = new IntegrationErrors();
        var readMethod = IntegrationText.Pick(IntegrationText.Clean(request.ReadMethod), [IntegrationMethods.Get, IntegrationMethods.Post], IntegrationMethods.Get);
        if (readMethod.Length == 0) errors.Add("ReadMethod", "Records are read with GET (or POST)");
        var sendMethod = IntegrationText.Pick(IntegrationText.Clean(request.SendMethod), IntegrationMethods.All.Where(IntegrationMethods.HasBody).ToArray(), IntegrationMethods.Post);
        if (sendMethod.Length == 0) errors.Add("SendMethod", "Records are sent with POST, PUT or PATCH");
        if (errors.Count > 0) throw new IntegrationValidationException(errors);

        async Task<IntegrationEndpoint?> FindOrAddAsync(string? given, string method, string? listAt, bool reads, string field)
        {
            if (IntegrationText.Clean(given) is not { } text) return null;
            var path = "/" + text.TrimStart('/');
            var found = await endpoints.ByRouteAsync(job.SystemId, method, path, cancellationToken);
            var endpoint = found ?? new IntegrationEndpoint
            {
                ClientId = job.ClientId, TenantId = job.TenantId, Status = IntegrationEndpointStatus.Active, CreatedAt = now, CreatedBy = actor
            };
            if (found is not null && (!reads || found.ItemsPath == IntegrationText.Clean(listAt))) return found;
            string? code = null;
            if (found is null)
                for (var n = 1; code is null || await endpoints.CodeTakenAsync(code, job.ClientId, null, cancellationToken); n++)
                    code = $"{job.Code[..Math.Min(20, job.Code.Length)]}-{(reads ? "READ" : "SEND")}{(n == 1 ? "" : $"-{n}")}".ToUpperInvariant();
            try
            {
                await IntegrationEndpointEndpoints.ApplyAsync(endpoint, new SaveIntegrationEndpointRequest(code ?? found!.Code, found?.Name ?? $"{(reads ? "Read" : "Send")} {job.Entity}",
                    found?.Description, job.SystemId, method, path, found?.Query, found?.Headers, reads ? listAt : null, null, null, found?.Status), endpoints, systems, job.ClientId, cancellationToken);
            }
            catch (IntegrationValidationException invalid)
            {
                var said = new IntegrationErrors();
                foreach (var (name, messages) in invalid.Errors) foreach (var message in messages) said.Add(name == "ItemsPath" ? "ListAt" : field, message);
                throw new IntegrationValidationException(said);
            }

            endpoint.UpdatedAt = now;
            endpoint.UpdatedBy = actor;
            if (found is null) return await endpoints.CreateAsync(endpoint, cancellationToken);
            await endpoints.UpdateAsync(endpoint.Id, endpoint, cancellationToken);
            return endpoint;
        }

        var read = IntegrationDirections.TakesIn(job.Direction) ? await FindOrAddAsync(request.ReadPath, readMethod, request.ListAt, true, "ReadPath") : null;
        var send = IntegrationDirections.SendsOut(job.Direction) ? await FindOrAddAsync(request.SendPath, sendMethod, null, false, "SendPath") : null;
        return (read, send);
    }

    public static List<object> RunRows(IReadOnlyList<SyncRun> recent, IReadOnlyList<SyncJob> jobs)
    {
        var names = jobs.ToDictionary(j => j.Id, j => j.Name);
        var systems = jobs.ToDictionary(j => j.Id, j => j.SystemCode);
        return recent.Select(r => (object)new
        {
            r.Id, r.Number, r.JobId, r.JobCode, JobName = names.GetValueOrDefault(r.JobId, r.JobCode), SystemCode = systems.GetValueOrDefault(r.JobId), Type = IntegrationLabels.Trigger(r.Trigger, r.Retry), r.Direction,
            StartTime = r.StartedAt, EndTime = r.FinishedAt, Duration = IntegrationLabels.Duration(r.StartedAt, r.FinishedAt), DurationSeconds = r.FinishedAt is null ? (double?)null : (r.FinishedAt.Value - r.StartedAt).TotalSeconds,
            Records = r.Read + (r.Direction == IntegrationDirections.Outbound ? 0 : r.Sent), r.Created, r.Updated, r.Unchanged, r.Sent, r.Failed, r.Skipped, r.Conflicts,
            Status = IntegrationLabels.Run(r.Status), r.Message
        }).ToList();
    }

    /// <summary>What Sync Now did for a system.</summary>
    public static object SystemSync(SyncSystemResult done) => new
    {
        Runs = done.Runs.Count, Failed = done.Runs.Count(r => r.Status == SyncRunStatus.Failed), Records = done.Runs.Sum(r => (long)r.Read + (r.Direction == IntegrationDirections.Outbound ? 0 : r.Sent)),
        FailedRecords = done.Runs.Sum(r => r.Failed), Problems = done.Runs.Where(r => r.Message is not null).Select(r => $"{r.JobCode}: {r.Message}"), done.NotRun
    };

    /// <summary>The Asset360 field that identifies a job's records.</summary>
    private static string? KeyOf(SyncJob job)
    {
        var key = job.Direction == IntegrationDirections.Outbound ? job.Fields.FirstOrDefault(f => f.Target == job.KeyField)?.Source ?? job.KeyField : job.KeyField;
        return string.IsNullOrEmpty(key) ? null : key;
    }

    public static List<SyncMappingRow> RowsOf(SyncJob job)
    {
        var data = DataOf(job);
        var outbound = job.Direction == IntegrationDirections.Outbound;
        return job.Fields.Select(f =>
        {
            var asset = outbound ? f.Source : f.Target;
            var external = outbound ? f.Target : f.Source;
            return new SyncMappingRow(asset, external, f.Transform, f.Value, f.Required, asset is null ? null : IntegrationDataObjects.LabelOf(data, asset));
        }).ToList();
    }

    public static object MappingView(SyncJob job, IntegrationEndpoint? read = null, IntegrationEndpoint? send = null)
    {
        var data = DataOf(job);
        return new
        {
            JobId = job.Id, job.Code, job.Name, job.Direction, DataObject = data?.Name ?? job.Entity, KeyField = KeyOf(job), Rows = RowsOf(job),
            Read = read is null ? null : new { read.Code, read.Method, read.Path, ListAt = read.ItemsPath }, Send = send is null ? null : new { send.Code, send.Method, send.Path },
            Entity = job.Entity, SystemId = job.SystemId, SystemCode = job.SystemCode, DataScope = SyncDataScopes.Of(job.Mode), job.ConflictRule, job.WatermarkField, job.WatermarkParam,
            Asset360Fields = data?.Fields ?? [], Transforms = IntegrationTransforms.All, Ready = SyncJobSetup.Ready(job), Missing = SyncJobSetup.Missing(job)
        };
    }

    private static Task<IResult> MappingAsync(
        string id, HttpContext context, SyncJobRepository jobs, IntegrationEndpointRepository endpoints, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await jobs.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } job) return Results.NotFound();
            return Results.Ok(await ViewAsync(job, endpoints, cancellationToken));
        }, A360Actions.View);

    private static async Task<object> ViewAsync(SyncJob job, IntegrationEndpointRepository endpoints, CancellationToken cancellationToken)
    {
        async Task<IntegrationEndpoint?> Of(string? code) => code is null ? null : await endpoints.GetByCodeAsync(code, job.ClientId, cancellationToken);
        var (first, second) = (await Of(job.EndpointCode), await Of(job.OutboundEndpointCode));
        return job.Direction == IntegrationDirections.Outbound ? MappingView(job, null, first) : MappingView(job, first, second);
    }

    /// <summary>
    /// Saves the rows as the job's mapping. Inbound and bi-directional: outside field → Asset360 field; outbound: Asset360
    /// field → outside field. A Constant row needs only the side it writes to.
    /// </summary>
    private static Task<IResult> SaveMappingAsync(
        string id, SaveSyncMappingRequest request, HttpContext context, SyncJobRepository jobs, IntegrationSystemRepository systems, IntegrationEndpointRepository endpoints,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await jobs.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } job) return Results.NotFound();
            await SaveRowsAsync(job, request.Rows ?? [], request.KeyField, jobs, systems, endpoints, caller, eventLogger, cancellationToken, request);
            return Results.Ok(await ViewAsync(job, endpoints, cancellationToken));
        }, A360Actions.Edit);

    internal static async Task SaveRowsAsync(
        SyncJob job, IReadOnlyList<SyncMappingRow> rows, string? key, SyncJobRepository jobs, IntegrationSystemRepository systems, IntegrationEndpointRepository endpoints,
        PlatformCaller caller, IEventLogger eventLogger, CancellationToken cancellationToken, SaveSyncMappingRequest? more = null)
    {
            var now = DateTime.UtcNow;
            if (job.LeaseUntil > now) throw PlatformException.Conflict($"{job.Code} is running. Change it when the run has finished.");
            var outbound = job.Direction == IntegrationDirections.Outbound;
            var errors = new IntegrationErrors();
            var fields = new List<IntegrationFieldMapping>();
            foreach (var (row, i) in rows.Select((r, i) => (r, i + 1)))
            {
                var asset = IntegrationText.Clean(row.Asset360Field);
                var external = IntegrationText.Clean(row.ExternalField);
                var constant = string.Equals(row.Transform, IntegrationTransforms.Constant, StringComparison.OrdinalIgnoreCase)
                               || (string.Equals(row.Transform, IntegrationTransforms.Formula, StringComparison.OrdinalIgnoreCase) && (outbound ? asset : external) is null);
                if ((asset is null && !(constant && outbound)) || (external is null && !(constant && !outbound)))
                {
                    errors.Add("Rows", $"Row {i}: give both the Asset360 field and the outside system's field");
                    continue;
                }

                fields.Add(new IntegrationFieldMapping
                {
                    Source = constant ? null : outbound ? asset : external, Target = (outbound ? external : asset)!, Transform = row.Transform ?? IntegrationTransforms.None,
                    Value = row.Value, Required = row.Required
                });
            }

            var keyAsset = IntegrationText.Clean(key) ?? DataOf(job)?.Fields.FirstOrDefault(f => f.Key360)?.Key;
            var keyField = outbound ? fields.FirstOrDefault(f => f.Source == keyAsset)?.Target : keyAsset;
            if (fields.Count > 0 && keyField is null) errors.Add("KeyField", outbound ? $"Map {keyAsset ?? "the key field"} to say which outside field identifies a record" : "Choose the key field");
            else if (fields.Count > 0 && !outbound && !fields.Any(f => f.Target == keyField))
                errors.Add("KeyField", $"Map {IntegrationDataObjects.LabelOf(DataOf(job), keyField!) ?? keyField} first: it identifies a record");
            if (errors.Count > 0) throw new IntegrationValidationException(errors);

            var save = SyncJobEndpoints.RequestFrom(job) with
            {
                Fields = fields, KeyField = keyField ?? "", WatermarkField = more?.WatermarkField ?? job.WatermarkField, WatermarkParam = more?.WatermarkParam ?? job.WatermarkParam
            };
            if (more?.Calls is { } calls)
            {
                var (read, send) = await CallsAsync(job, calls, systems, endpoints, caller.Actor.Name, now, cancellationToken);
                save = save with { EndpointCode = (outbound ? send : read)?.Code, OutboundEndpointCode = job.Direction == IntegrationDirections.BiDirectional ? send?.Code : null };
            }

            await SyncJobEndpoints.ApplyAsync(job, save, jobs, systems, endpoints, caller.ClientId, now, cancellationToken);
            job.UpdatedAt = now;
            job.UpdatedBy = caller.Actor.Name;
            await jobs.UpdateAsync(job.Id, job, cancellationToken);
            await eventLogger.LogAsync("SyncJob", job.Id, $"{job.Code} {job.Name}", EventAction.Updated, cancellationToken);
    }
}
