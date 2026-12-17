using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;
using A360.SharedPlatform.Api.RbacSecurityEngine.Shared;

namespace A360.SharedPlatform.Api.IntegrationEngine.DataSync;

/// <summary>One mapping line as the screens show it: Asset360 field ⇄ the outside system's field.</summary>
public sealed record SyncMappingRow(
    string? Asset360Field, string? ExternalField, string? Transform = null, string? Value = null, bool Required = false, string? Asset360Label = null);

/// <summary>A job's mapping to save; KeyField is the Asset360 field that identifies a record.</summary>
public sealed record SaveSyncMappingRequest(List<SyncMappingRow>? Rows, string? KeyField);

/// <summary>A row of the Data Sync Jobs list (and the ERP screen's Integration Flows).</summary>
public sealed record SyncJobRow(
    string Id, string Code, string Name, string Entity, string? RecordType, string SourceSystemId, string SourceSystemCode, string SourceSystemName, string? SourceVendor,
    string? TargetModule, string SyncType, string Schedule, DateTime? LastRunAt, string LastRunStatus, string Status, bool Running, bool Ready, List<string> Missing,
    int MappedFields, string ConflictRule, string RetryPolicy, string DataScope, string Filters, DateTime? NextRunAt);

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
            SyncFilters.Describe(j.Filters), j.NextRunAt);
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
        HttpContext context, SyncJobRepository jobs, SyncRunRepository runs, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var all = await jobs.SearchAsync(caller.ClientId, null, null, null, null, cancellationToken);
            var day = await runs.StatsByJobAsync(caller.ClientId, now.AddHours(-24), null, cancellationToken);
            return Results.Ok(new
            {
                TotalSyncJobs = all.Count, ActiveJobs = all.Count(j => j.Status == SyncJobStatus.Active), RunningNow = all.Count(j => j.LeaseUntil > now),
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
        string? format, string? search, string? source, string? target, string? status, string? syncType, HttpContext context, SyncJobRepository jobs,
        IntegrationSystemRepository systems, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = await jobs.SearchAsync(caller.ClientId, null, null, null, null, cancellationToken);
            var rows = Filter(await RowsAsync(caller.ClientId, all, systems, cancellationToken), search, source, target, status, syncType);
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
        var names = jobs.ToDictionary(j => j.Id, j => j.Name);
        var recent = await runs.RecentAsync(clientId, jobIds, limit, cancellationToken);
        return recent.Select(r => (object)new
        {
            r.Id, r.Number, r.JobId, r.JobCode, JobName = names.GetValueOrDefault(r.JobId, r.JobCode), Type = IntegrationLabels.Trigger(r.Trigger, r.Retry), r.Direction,
            StartTime = r.StartedAt, EndTime = r.FinishedAt, Duration = IntegrationLabels.Duration(r.StartedAt, r.FinishedAt), DurationSeconds = r.FinishedAt is null ? (double?)null : (r.FinishedAt.Value - r.StartedAt).TotalSeconds,
            Records = r.Read + (r.Direction == IntegrationDirections.Outbound ? 0 : r.Sent), r.Created, r.Updated, r.Unchanged, r.Sent, r.Failed, r.Skipped, r.Conflicts,
            Status = IntegrationLabels.Run(r.Status), r.Message
        }).ToList();
    }

    public static object MappingView(SyncJob job)
    {
        var data = IntegrationDataObjects.Find(job.RecordType) ?? IntegrationDataObjects.Find(job.Entity);
        var outbound = job.Direction == IntegrationDirections.Outbound;
        var rows = job.Fields.Select(f =>
        {
            var asset = outbound ? f.Source : f.Target;
            var external = outbound ? f.Target : f.Source;
            return new SyncMappingRow(asset, external, f.Transform, f.Value, f.Required, asset is null ? null : IntegrationDataObjects.LabelOf(data, asset));
        }).ToList();
        var key = outbound ? job.Fields.FirstOrDefault(f => f.Target == job.KeyField)?.Source ?? job.KeyField : job.KeyField;
        return new
        {
            JobId = job.Id, job.Code, job.Name, job.Direction, DataObject = data?.Name ?? job.Entity, KeyField = string.IsNullOrEmpty(key) ? null : key, Rows = rows,
            Asset360Fields = data?.Fields ?? [], Transforms = IntegrationTransforms.All, Ready = SyncJobSetup.Ready(job), Missing = SyncJobSetup.Missing(job)
        };
    }

    private static Task<IResult> MappingAsync(
        string id, HttpContext context, SyncJobRepository jobs, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await jobs.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } job ? Results.Ok(MappingView(job)) : Results.NotFound(), A360Actions.View);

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
            var now = DateTime.UtcNow;
            if (job.LeaseUntil > now) return Results.Conflict(new { message = $"{job.Code} is running. Change it when the run has finished." });
            var outbound = job.Direction == IntegrationDirections.Outbound;
            var errors = new IntegrationErrors();
            var fields = new List<IntegrationFieldMapping>();
            foreach (var (row, i) in (request.Rows ?? []).Select((r, i) => (r, i + 1)))
            {
                var asset = IntegrationText.Clean(row.Asset360Field);
                var external = IntegrationText.Clean(row.ExternalField);
                var constant = string.Equals(row.Transform, IntegrationTransforms.Constant, StringComparison.OrdinalIgnoreCase);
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

            var keyAsset = IntegrationText.Clean(request.KeyField)
                           ?? (IntegrationDataObjects.Find(job.RecordType) ?? IntegrationDataObjects.Find(job.Entity))?.Fields.FirstOrDefault(f => f.Key360)?.Key;
            var keyField = outbound ? fields.FirstOrDefault(f => f.Source == keyAsset)?.Target : keyAsset;
            if (fields.Count > 0 && keyField is null) errors.Add("KeyField", outbound ? $"Map {keyAsset ?? "the key field"} to say which outside field identifies a record" : "Choose the key field");
            if (errors.Count > 0) throw new IntegrationValidationException(errors);

            await SyncJobEndpoints.ApplyAsync(job, SyncJobEndpoints.RequestFrom(job) with { Fields = fields, KeyField = keyField ?? "" }, jobs, systems, endpoints,
                caller.ClientId, now, cancellationToken);
            job.UpdatedAt = now;
            job.UpdatedBy = caller.Actor.Name;
            await jobs.UpdateAsync(job.Id, job, cancellationToken);
            await eventLogger.LogAsync("SyncJob", job.Id, $"{job.Code} {job.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(MappingView(job));
        }, A360Actions.Edit);
}
