using System.Text.Json.Nodes;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.IntegrationEngine.DataSync;

/// <summary>
/// A sync job (or integration flow) to save. The Create Sync Job form's labels are taken as they are: Schedule ("Every 15
/// min", "Hourly", "Daily (01:00)", "Manual"), DataScope ("All Records" / "Changed Records Only"), RetryPolicy ("3 Retries
/// (5 min, 15 min, 30 min)"), Enabled (the Status toggle). Entity (what is synced) defaults to the record type.
/// </summary>
public sealed record SaveSyncJobRequest(
    string? Code, string? Name, string? Description, string? SystemId, string? Direction, string? Entity, string? EndpointCode, string? KeyField,
    List<IntegrationFieldMapping>? Fields, string? Mode, string? WatermarkField, string? WatermarkParam, bool? ResetWatermark, bool? DeleteMissing, int? IntervalMinutes,
    int? MaxRecordsPerRun, string? Status, string? OutboundEndpointCode = null, string? TargetModule = null, string? RecordType = null, string? ConflictRule = null,
    List<SyncFilter>? Filters = null, string? Schedule = null, string? DailyAt = null, string? ScheduleTimeZone = null, string? DataScope = null,
    string? RetryPolicy = null, int? RetryAttempts = null, List<int>? RetryDelaysMinutes = null, bool? Enabled = null, string? FilterText = null);

public sealed record SyncJobEnabledRequest(bool Enabled);

/// <summary>Records handed to a job: kept (inbound) or queued to send (outbound); outbound may send at once.</summary>
public sealed record SyncRecordsRequest(List<JsonNode?>? Records, bool? SendNow);

public sealed record SyncRecordView(
    string Id, string Key, JsonObject Data, int Version, DateTime FirstSyncedAt, DateTime LastSyncedAt, DateTime LastChangedAt, string? LastRunNumber, bool Deleted,
    DateTime? DeletedAt, string? OutboundStatus, int OutboundAttempts, string? OutboundError, DateTime? SentAt)
{
    public static SyncRecordView From(SyncRecord r) => new(
        r.Id, r.Key, IntegrationJson.FromBson(r.Data), r.Version, r.FirstSyncedAt, r.LastSyncedAt, r.LastChangedAt, r.LastRunNumber, r.Deleted, r.DeletedAt,
        r.OutboundStatus, r.OutboundAttempts, r.OutboundError, r.SentAt);
}

/// <summary>
/// Data Sync: jobs that keep a set of records in step with an outside system (pulled on a schedule or pushed in; or sent
/// out), their synced records and their runs. Needs the Shared Platform Services permissions.
/// </summary>
public static class SyncJobEndpoints
{
    private const string Entity = "SyncJob";

    public static void MapSyncJobEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/integration-engine/sync/jobs").WithTags("Integration Engine · Data Sync");
        group.MapGet("", SearchAsync).WithName("GetSyncJobs");
        group.MapGet("/options", () => Results.Ok(new
        {
            Directions = IntegrationDirections.WithBoth, Modes = SyncModes.All, Statuses = SyncJobStatus.All, Transforms = IntegrationTransforms.All,
            OutboundStatuses = SyncOutboundStatus.All, RunStatuses = SyncRunStatus.All
        })).WithName("GetSyncJobOptions");
        group.MapGet("/{id}", GetAsync).WithName("GetSyncJob");
        group.MapPost("", CreateAsync).WithName("CreateSyncJob");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateSyncJob");
        group.MapPut("/{id}/enabled", EnableAsync).WithName("EnableSyncJob");
        group.MapPost("/{id}/run", RunAsync).WithName("RunSyncJob");
        group.MapGet("/{id}/records", RecordsAsync).WithName("GetSyncRecords");
        group.MapGet("/{id}/records/{key}", RecordAsync).WithName("GetSyncRecord");
        group.MapPost("/{id}/records", HandRecordsAsync).WithName("AddSyncRecords");
        group.MapPost("/{id}/requeue-failed", RequeueAsync).WithName("RequeueFailedSyncRecords");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteSyncJob");

        var runs = routes.MapGroup("/api/integration-engine/sync/runs").WithTags("Integration Engine · Data Sync");
        runs.MapGet("", SearchRunsAsync).WithName("GetSyncRuns");
        runs.MapGet("/{id}", GetRunAsync).WithName("GetSyncRun");
    }

    private static Task<IResult> SearchAsync(
        string? systemId, string? direction, string? status, string? search, HttpContext context, SyncJobRepository jobs, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await jobs.SearchAsync(caller.ClientId, systemId, direction, status, search, cancellationToken)), A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, SyncJobRepository jobs, SyncRecordRepository records, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await jobs.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } job
                ? Results.Ok(new { Job = job, Running = job.LeaseUntil > DateTime.UtcNow, Records = await records.CountAsync(job.Id, cancellationToken) })
                : Results.NotFound(), A360Actions.View);

    private static Task<IResult> CreateAsync(
        SaveSyncJobRequest request, HttpContext context, SyncJobRepository jobs, IntegrationSystemRepository systems, IntegrationEndpointRepository endpoints,
        IntegrationNumbers numbers, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var job = new SyncJob
            {
                Status = SyncJobStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            await ApplyAsync(job, request, jobs, systems, endpoints, caller.ClientId, now, cancellationToken);
            job.Code ??= await numbers.JobAsync(caller.ClientId, cancellationToken);
            job = await jobs.CreateAsync(job, cancellationToken);
            await eventLogger.LogAsync(Entity, job.Id, $"{job.Code} {job.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/integration-engine/sync/jobs/{job.Id}", job);
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveSyncJobRequest request, HttpContext context, SyncJobRepository jobs, IntegrationSystemRepository systems, IntegrationEndpointRepository endpoints,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await jobs.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } job) return Results.NotFound();
            var now = DateTime.UtcNow;
            if (job.LeaseUntil > now) return Results.Conflict(new { message = $"{job.Code} is running. Change it when the run has finished." });
            await ApplyAsync(job, request, jobs, systems, endpoints, caller.ClientId, now, cancellationToken);
            job.UpdatedAt = now;
            job.UpdatedBy = caller.Actor.Name;
            await jobs.UpdateAsync(job.Id, job, cancellationToken);
            await eventLogger.LogAsync(Entity, job.Id, $"{job.Code} {job.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(job);
        }, A360Actions.Edit);

    /// <summary>Pauses or resumes a job; its schedule starts again from now.</summary>
    private static Task<IResult> EnableAsync(
        string id, SyncJobEnabledRequest request, HttpContext context, SyncJobRepository jobs, IntegrationSystemRepository systems, IntegrationEndpointRepository endpoints,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await jobs.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } job) return Results.NotFound();
            var now = DateTime.UtcNow;
            if (job.LeaseUntil > now) return Results.Conflict(new { message = $"{job.Name} is running. Change it when the run has finished." });
            await ApplyAsync(job, RequestFrom(job) with { Enabled = request.Enabled }, jobs, systems, endpoints, caller.ClientId, now, cancellationToken);
            job.UpdatedAt = now;
            job.UpdatedBy = caller.Actor.Name;
            await jobs.UpdateAsync(job.Id, job, cancellationToken);
            await eventLogger.LogAsync(Entity, job.Id, $"{job.Code} {job.Name} {(request.Enabled ? "enabled" : "paused")}", EventAction.Updated, cancellationToken);
            return Results.Ok(new { job.Id, job.Status, job.NextRunAt });
        }, A360Actions.Edit);

    private static Task<IResult> RunAsync(
        string id, HttpContext context, SyncService sync, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await sync.RunNowAsync(id, caller.ClientId, caller.Actor.Name, cancellationToken)), A360Actions.Edit);

    private static Task<IResult> RecordsAsync(
        string id, string? search, bool? includeDeleted, string? outboundStatus, int? skip, int? limit, HttpContext context, SyncJobRepository jobs,
        SyncRecordRepository records, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await jobs.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } job) return Results.NotFound();
            var page = await records.SearchAsync(new SyncRecordQuery(job.Id, search, includeDeleted ?? false, outboundStatus, skip ?? 0, limit ?? 100), cancellationToken);
            return Results.Ok(page.Select(SyncRecordView.From));
        }, A360Actions.View);

    private static Task<IResult> RecordAsync(
        string id, string key, HttpContext context, SyncJobRepository jobs, SyncRecordRepository records, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await jobs.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } job) return Results.NotFound();
            return await records.GetAsync(job.Id, key, cancellationToken) is { } record ? Results.Ok(SyncRecordView.From(record)) : Results.NotFound();
        }, A360Actions.View);

    /// <summary>Inbound job: the records are kept as if the system had pushed them. Outbound job: they are queued to send (and sent now when asked).</summary>
    private static Task<IResult> HandRecordsAsync(
        string id, SyncRecordsRequest request, HttpContext context, SyncJobRepository jobs, SyncService sync, IntegrationEngineSettings settings,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await jobs.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } job) return Results.NotFound();
            if (job.Status != SyncJobStatus.Active) return Results.Conflict(new { message = $"{job.Code} is inactive." });
            var items = request.Records ?? [];
            if (items.Count == 0 || items.Count > settings.MaxInboundRecords)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Records"] = [$"Send 1 to {settings.MaxInboundRecords} records"] });

            if (job.Direction == IntegrationDirections.Inbound)
            {
                return Results.Ok(await sync.IngestAsync(job, items, IntegrationTriggers.Manual, caller.Actor.Name, cancellationToken));
            }

            var staged = await sync.StageAsync(job, items, cancellationToken);
            SyncRun? run = null;
            if ((request.SendNow == true || job.RealTime) && staged.Created + staged.Updated > 0)
            {
                try
                {
                    run = await sync.RunNowAsync(job.Id, caller.ClientId, caller.Actor.Name, cancellationToken);
                }
                catch (PlatformException busy) when (busy.StatusCode == StatusCodes.Status409Conflict)
                {
                    // A run is going already: the records wait for the next one.
                }
            }

            return Results.Ok(new { Staged = staged, Run = run });
        }, A360Actions.Create);

    private static Task<IResult> RequeueAsync(
        string id, HttpContext context, SyncJobRepository jobs, SyncRecordRepository records, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await jobs.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } job) return Results.NotFound();
            if (!IntegrationDirections.SendsOut(job.Direction)) return Results.Conflict(new { message = $"{job.Code} takes records in; nothing is queued to send." });
            return Results.Ok(new { Requeued = await records.RequeueFailedAsync(job.Id, cancellationToken) });
        }, A360Actions.Edit);

    /// <summary>Removes the job and the records it kept.</summary>
    internal static Task<IResult> DeleteAsync(
        string id, HttpContext context, SyncJobRepository jobs, SyncRecordRepository records, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await jobs.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } job) return Results.NotFound();
            if (job.LeaseUntil > DateTime.UtcNow) return Results.Conflict(new { message = $"{job.Code} is running. Delete it when the run has finished." });
            job.IsDeleted = true;
            job.NextRunAt = null;
            job.UpdatedAt = DateTime.UtcNow;
            job.UpdatedBy = caller.Actor.Name;
            await jobs.UpdateAsync(job.Id, job, cancellationToken);
            await records.DeleteForJobAsync(job.Id, cancellationToken);
            await eventLogger.LogAsync(Entity, job.Id, $"{job.Code} {job.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    private static Task<IResult> SearchRunsAsync(
        string? jobId, string? status, DateTime? from, DateTime? to, int? limit, HttpContext context, SyncRunRepository runs, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await runs.SearchAsync(caller.ClientId, jobId, status, from?.ToUniversalTime(), to?.ToUniversalTime(), limit ?? 200, cancellationToken)),
            A360Actions.View);

    private static Task<IResult> GetRunAsync(
        string id, HttpContext context, SyncRunRepository runs, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await runs.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } run ? Results.Ok(run) : Results.NotFound(), A360Actions.View);

    public static async Task ApplyAsync(
        SyncJob job, SaveSyncJobRequest request, SyncJobRepository jobs, IntegrationSystemRepository systems, IntegrationEndpointRepository endpoints, string? clientId,
        DateTime now, CancellationToken cancellationToken)
    {
        var errors = new IntegrationErrors();
        var code = IntegrationText.Clean(request.Code)?.ToUpperInvariant();
        if (code is not null && job.Id is not null && !code.Equals(job.Code, StringComparison.OrdinalIgnoreCase)) errors.Add("Code", "A job's code can't change: API keys and runs refer to it");
        else if (code is not null && !IntegrationText.IsCode(code)) errors.Add("Code", "Code is at most 30 letters, digits, '-' or '_'");
        else if (code is not null && job.Id is null && await jobs.CodeTakenAsync(code, clientId, null, cancellationToken)) errors.Add("Code", $"There is already a sync job {code}");
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 150) errors.Add("Name", "Name is required (at most 150 characters)");
        if (request.Description?.Length > 2000) errors.Add("Description", "Description is at most 2000 characters");

        var dataObject = IntegrationDataObjects.Find(request.RecordType) ?? IntegrationDataObjects.Find(request.Entity);
        var recordType = IntegrationText.Clean(request.RecordType) ?? (request.RecordType is null ? job.RecordType ?? dataObject?.RecordType : null);
        var entity = IntegrationText.Clean(request.Entity) ?? dataObject?.Name ?? recordType;
        if (entity is null || entity.Length > 100) errors.Add("Entity", "Say what is synced (the data object or record type, at most 100 characters)");
        if (recordType?.Length > 100) errors.Add("RecordType", "Record type is at most 100 characters");
        var targetModule = IntegrationText.Clean(request.TargetModule) ?? (request.TargetModule is null ? job.TargetModule ?? dataObject?.Module : null);
        if (targetModule?.Length > 100) errors.Add("TargetModule", "Target module is at most 100 characters");

        var system = string.IsNullOrWhiteSpace(request.SystemId) ? null : await systems.FindAsync(request.SystemId.Trim(), clientId, cancellationToken);
        if (system is null) errors.Add("SystemId", "Choose the source system");

        var direction = IntegrationText.Pick(request.Direction, IntegrationDirections.WithBoth, job.Direction);
        if (direction.Length == 0) errors.Add("Direction", "Sync type is Inbound, Outbound or Bi-directional");
        else if (job.Id is not null && direction != job.Direction) errors.Add("Direction", "A job's sync type can't change: make a new job");

        async Task<IntegrationEndpoint?> EndpointAsync(string? requested, string field)
        {
            if (string.IsNullOrWhiteSpace(requested)) return null;
            var found = await endpoints.GetByCodeAsync(requested.Trim(), clientId, cancellationToken);
            if (found is null) errors.Add(field, $"There is no API \"{requested}\"");
            else if (system is not null && found.SystemId != system.Id) errors.Add(field, $"API {found.Code} belongs to {found.SystemCode}, not {system.Code}");
            return found;
        }

        var endpoint = await EndpointAsync(request.EndpointCode, "EndpointCode");
        var sendEndpoint = direction == IntegrationDirections.BiDirectional ? await EndpointAsync(request.OutboundEndpointCode, "OutboundEndpointCode") : null;
        if (direction == IntegrationDirections.Outbound && endpoint is not null && !IntegrationMethods.HasBody(endpoint.Method))
            errors.Add("EndpointCode", $"API {endpoint.Code} is a {endpoint.Method}; records are sent with POST, PUT or PATCH");
        if (IntegrationDirections.TakesIn(direction) && endpoint is not null && endpoint.Method is not (IntegrationMethods.Get or IntegrationMethods.Post))
            errors.Add("EndpointCode", $"API {endpoint.Code} is a {endpoint.Method}; records are listed with GET (or POST)");
        if (sendEndpoint is not null && !IntegrationMethods.HasBody(sendEndpoint.Method))
            errors.Add("OutboundEndpointCode", $"API {sendEndpoint.Code} is a {sendEndpoint.Method}; records are sent with POST, PUT or PATCH");

        var fields = IntegrationMapper.Check(request.Fields ?? job.Fields, errors, "Fields", lookups: true);
        var keyField = IntegrationText.Clean(request.KeyField) ?? (request.KeyField is null && request.Fields is null ? IntegrationText.Clean(job.KeyField) : null);
        if (keyField is not null && !IntegrationText.IsTargetPath(keyField)) errors.Add("KeyField", "Choose the field that identifies a record (a mapped target)");
        else if (keyField is not null && fields.Count > 0 && !fields.Any(f => f.Target == keyField)) errors.Add("KeyField", $"{keyField} isn't one of the mapped fields");
        else if (keyField is null && fields.Count > 0) errors.Add("KeyField", "Choose which mapped field identifies a record");

        var mode = request.DataScope is not null ? SyncDataScopes.Mode(request.DataScope) ?? "" : IntegrationText.Pick(request.Mode, SyncModes.All, job.Mode);
        if (mode.Length == 0) errors.Add(request.DataScope is not null ? "DataScope" : "Mode", $"Data scope is {IntegrationText.Join(SyncDataScopes.Presets)}");
        var watermarkField = IntegrationText.Clean(request.WatermarkField) ?? (request.WatermarkField is null ? job.WatermarkField : null);
        var watermarkParam = IntegrationText.Clean(request.WatermarkParam) ?? (request.WatermarkParam is null ? job.WatermarkParam : null);
        if (mode == SyncModes.Incremental)
        {
            if (!IntegrationDirections.TakesIn(direction)) errors.Add("Mode", "Only jobs that take records in can pull just the changed ones");
            if (fields.Count > 0 && !IntegrationText.IsTargetPath(watermarkField)) errors.Add("WatermarkField", "Changed-only pulls need the mapped field that holds when a record last changed");
            if (endpoint is not null && (watermarkParam is null || watermarkParam.Length > 100)) errors.Add("WatermarkParam", "Give the query parameter the last change time is sent in");
        }

        var deleteMissing = request.DeleteMissing ?? job.DeleteMissing;
        if (deleteMissing && (direction != IntegrationDirections.Inbound || mode != SyncModes.Full || endpoint is null))
            errors.Add("DeleteMissing", "Only full inbound pulls can tell which records were removed");

        // Schedule: a label from the form, or the interval / daily time.
        var interval = request.IntervalMinutes;
        var dailyAt = IntegrationText.Clean(request.DailyAt);
        var plan = new SyncSchedule.Parts();
        if (request.Schedule is not null)
        {
            if (SyncSchedule.Parse(request.Schedule) is { } parsed) (plan, interval, dailyAt) = (parsed, parsed.IntervalMinutes, parsed.DailyAt);
            else
            {
                (interval, dailyAt) = (null, null);
                errors.Add("Schedule", $"Schedule is one of {IntegrationText.Join(SyncSchedule.Presets)}");
            }
        }
        else if (dailyAt is not null)
        {
            if (!SyncSchedule.TryClock(dailyAt, out dailyAt)) errors.Add("DailyAt", "A time of day, HH:mm");
            interval = null;
        }

        if (interval is < 5 or > 10080) errors.Add(request.Schedule is null ? "IntervalMinutes" : "Schedule", "Every 5 minutes to 7 days (10080), or Manual");
        var zone = IntegrationText.Clean(request.ScheduleTimeZone) ?? (request.ScheduleTimeZone is null ? job.ScheduleTimeZone : null);
        if (zone is not null && !TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _)) errors.Add("ScheduleTimeZone", $"Unknown time zone {zone}");

        var conflictRule = IntegrationText.Pick(request.ConflictRule is null ? null : ConflictRuleOf(request.ConflictRule), SyncConflictRules.All, job.ConflictRule);
        if (conflictRule.Length == 0) errors.Add("ConflictRule", "Conflict rule is SourceSystem (the outside system wins), Asset360 (Asset360 wins), LatestUpdate or ManualReview");
        if (watermarkField is not null && conflictRule == SyncConflictRules.LatestUpdate && !IntegrationText.IsTargetPath(watermarkField))
            errors.Add("WatermarkField", "Choose the mapped field that holds when a record last changed");
        var filters = SyncFilters.Check(request.FilterText is null ? request.Filters ?? job.Filters
            : SyncFilters.Parse(request.FilterText, IntegrationDataObjects.Find(recordType) ?? IntegrationDataObjects.Find(entity), errors, "Filters"), errors, "Filters");

        var retryAttempts = request.RetryAttempts ?? job.RetryAttempts;
        var retryDelays = request.RetryDelaysMinutes ?? job.RetryDelaysMinutes;
        if (request.RetryPolicy is not null && !SyncRetryPolicy.TryParse(request.RetryPolicy, out retryAttempts, out retryDelays))
            errors.Add("RetryPolicy", $"Retry policy is like {IntegrationText.Join(SyncRetryPolicy.Presets)}");
        if (retryAttempts is < 0 or > 5) errors.Add("RetryAttempts", "0 to 5 retries");
        if (retryDelays.Count > 5 || retryDelays.Any(d => d is < 1 or > 1440)) errors.Add("RetryDelaysMinutes", "Up to 5 waits of 1 to 1440 minutes");

        var maxRecords = request.MaxRecordsPerRun ?? job.MaxRecordsPerRun;
        if (maxRecords is < 1 or > 100000) errors.Add("MaxRecordsPerRun", "1 to 100000 records a run");
        var status = request.Enabled is { } enabled ? enabled ? SyncJobStatus.Active : SyncJobStatus.Inactive
            : IntegrationText.Pick(request.Status, SyncJobStatus.All, job.Status ?? SyncJobStatus.Active);
        if (status.Length == 0) errors.Add("Status", "Status is Active or Inactive");
        if (errors.Count > 0) throw new IntegrationValidationException(errors);

        var scheduleChanged = interval != job.IntervalMinutes || dailyAt != job.DailyAt || zone != job.ScheduleTimeZone
                              || plan.WeeklyOn != job.WeeklyOn || plan.MonthlyOn != job.MonthlyOn || plan.RealTime != job.RealTime;
        var wasRunnable = job.Id is not null && SyncJobSetup.Runnable(job) && job.Status == SyncJobStatus.Active;
        job.Code = code ?? job.Code!;
        job.Name = request.Name!.Trim();
        job.Description = IntegrationText.Clean(request.Description);
        job.Entity = entity!;
        job.RecordType = recordType;
        job.TargetModule = targetModule;
        job.SystemId = system!.Id;
        job.SystemCode = system.Code;
        job.Direction = direction;
        job.EndpointCode = endpoint?.Code;
        job.OutboundEndpointCode = sendEndpoint?.Code;
        job.Fields = fields;
        job.KeyField = keyField ?? "";
        job.Mode = mode;
        job.WatermarkField = mode == SyncModes.Incremental || conflictRule == SyncConflictRules.LatestUpdate ? watermarkField : null;
        job.WatermarkParam = mode == SyncModes.Incremental ? watermarkParam : null;
        if (request.ResetWatermark == true || mode != SyncModes.Incremental) job.Watermark = null;
        job.DeleteMissing = deleteMissing;
        job.IntervalMinutes = interval;
        job.DailyAt = dailyAt;
        job.WeeklyOn = plan.WeeklyOn;
        job.MonthlyOn = plan.MonthlyOn;
        job.RealTime = plan.RealTime;
        job.ScheduleTimeZone = zone;
        job.ConflictRule = conflictRule;
        job.Filters = filters;
        job.RetryAttempts = retryAttempts;
        job.RetryDelaysMinutes = retryAttempts == 0 ? [] : retryDelays.Take(5).ToList();
        job.MaxRecordsPerRun = maxRecords;
        job.Status = status;
        var runnable = status == SyncJobStatus.Active && SyncJobSetup.Runnable(job);
        if (!runnable || (interval is null && dailyAt is null && !plan.RealTime)) job.NextRunAt = null;
        else if (job.NextRunAt is null || scheduleChanged || !wasRunnable) job.NextRunAt = dailyAt is null ? now : SyncSchedule.Next(job, now);
    }

    /// <summary>A save request that keeps the job as it is (change what you need with <c>with</c>).</summary>
    public static SaveSyncJobRequest RequestFrom(SyncJob job) => new(
        job.Code, job.Name, job.Description, job.SystemId, job.Direction, job.Entity, job.EndpointCode, job.KeyField, job.Fields, job.Mode, job.WatermarkField,
        job.WatermarkParam, false, job.DeleteMissing, job.IntervalMinutes, job.MaxRecordsPerRun, job.Status, job.OutboundEndpointCode, job.TargetModule, job.RecordType,
        job.ConflictRule, job.Filters, job.RealTime || job.WeeklyOn is not null || job.MonthlyOn is not null ? SyncSchedule.Label(job) : null, job.DailyAt, job.ScheduleTimeZone, null, null, job.RetryAttempts, job.RetryDelaysMinutes);

    /// <summary>"Source of Truth – SAP" → SourceSystem, "Source of Truth – Asset360" → Asset360.</summary>
    public static string ConflictRuleOf(string value)
    {
        var text = value.Trim();
        if (SyncConflictRules.All.Contains(text, StringComparer.OrdinalIgnoreCase)) return text;
        if (text.Equals("Latest Update Wins", StringComparison.OrdinalIgnoreCase)) return SyncConflictRules.LatestUpdate;
        if (text.Equals("Manual Review", StringComparison.OrdinalIgnoreCase)) return SyncConflictRules.ManualReview;
        return text.EndsWith("Asset360", StringComparison.OrdinalIgnoreCase) ? SyncConflictRules.Asset360
            : text.StartsWith("Source of Truth", StringComparison.OrdinalIgnoreCase) ? SyncConflictRules.SourceSystem : text;
    }
}
