using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Security;
using A360.Wip.Api.Contracts;
using A360.Wip.Api.Operations;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using A360.Wip.Repository.Repositories.Operations;
using static A360.Wip.Api.Endpoints.WipEndpointHelpers;
using ProgressLogEntity = A360.Wip.Domain.Entities.ProgressLog;

namespace A360.Wip.Api.Endpoints;

/// <summary>
/// Progress Log API of the WIP / Operations module. The grid is one row per job order with its latest progress
/// update; updates are kept as a history per job. Updates are records only: they do not change the job order.
/// </summary>
public static class ProgressLogEndpoints
{
    private const string EntityName = "ProgressLog";

    public static RouteGroupBuilder MapProgressLogEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/progress-logs")
            .WithTags("ProgressLogs");

        group.MapGet("", GetJobsAsync).WithName("GetProgressLogs");
        group.MapGet("/summary", GetSummaryAsync).WithName("GetProgressLogSummary");
        group.MapGet("/filter-options", GetFilterOptionsAsync).WithName("GetProgressLogFilterOptions");
        group.MapGet("/updates", GetUpdatesAsync).WithName("GetProgressLogUpdates");
        group.MapGet("/export", ExportAsync).WithName("ExportProgressLogs");
        group.MapGet("/job/{jobId}", GetByJobAsync).WithName("GetProgressLogsByJobId");
        group.MapGet("/asset/{assetId}", GetByAssetAsync).WithName("GetProgressLogsByAssetId");
        group.MapGet("/task/{taskId}", GetByTaskAsync).WithName("GetProgressLogsByTaskId");
        group.MapGet("/{id}", GetByIdAsync).WithName("GetProgressLogById");

        group.MapPost("", CreateAsync).WithName("CreateProgressLog");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateProgressLog");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteProgressLog");
        group.MapPost("/bulk-delete", BulkDeleteAsync).WithName("BulkDeleteProgressLogs");

        group.MapGet("/jobs/{jobId}/detail", GetJobDetailAsync).WithName("GetProgressJobDetail");
        group.MapPatch("/jobs/{jobId}/status", SetJobStatusAsync).WithName("SetProgressJobStatus");
        group.MapPost("/jobs/{jobId}/stages/complete", CompleteStageAsync).WithName("CompleteProgressJobStage");
        group.MapGet("/jobs/{jobId}/attachments", GetAttachmentsAsync).WithName("GetProgressJobAttachments");
        group.MapPost("/jobs/{jobId}/attachments", AddAttachmentAsync).WithName("AddProgressJobAttachment");
        group.MapDelete("/jobs/{jobId}/attachments/{attachmentId}", DeleteAttachmentAsync).WithName("DeleteProgressJobAttachment");

        return group;
    }

    // ------------------------------------------------------------------ queries

    /// <summary>
    /// The grid: job orders (cancelled left out) with their latest update. jobOrderId, process, stage, status (a row
    /// status), from / to (last update, to inclusive). sortBy: jobOrderNo (default, newest first), jobName, process,
    /// stage, plannedStart, plannedEnd, progress, status, lastUpdate.
    /// </summary>
    private static async Task<IResult> GetJobsAsync(
        IProgressLogRepository repository,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? jobOrderId = null,
        string? process = null,
        string? stage = null,
        string? status = null,
        DateTime? from = null,
        DateTime? to = null,
        string? sortBy = null,
        string? sortDir = null,
        int page = 1,
        int pageSize = 10)
    {
        (page, pageSize) = Paging(page, pageSize);
        var rows = Sort(Filter(await LoadRowsAsync(repository, jobOrders, currentUser, cancellationToken), search, jobOrderId, process, stage, status, from, to), sortBy, sortDir);
        return Results.Ok(new ProgressPageResponse(PageOf(rows, page, pageSize), rows.Count, page, pageSize));
    }

    /// <summary>The cards: Total Jobs, On Track, At Risk, Delayed, Overall Progress (average); every filter but status applies.</summary>
    private static async Task<IResult> GetSummaryAsync(
        IProgressLogRepository repository,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? jobOrderId = null,
        string? process = null,
        string? stage = null,
        DateTime? from = null,
        DateTime? to = null)
    {
        var rows = Filter(await LoadRowsAsync(repository, jobOrders, currentUser, cancellationToken), search, jobOrderId, process, stage, null, from, to);
        long Count(string s) => rows.LongCount(r => r.Status == s);

        return Results.Ok(new ProgressSummaryResponse(
            rows.Count,
            Count(ProgressStatuses.OnTrack),
            Count(ProgressStatuses.InProgress),
            Count(ProgressStatuses.AtRisk),
            Count(ProgressStatuses.Delayed),
            Count(ProgressStatuses.OnHold),
            Count(ProgressStatuses.Completed),
            Count(ProgressStatuses.NotStarted),
            rows.Count == 0 ? 0 : Math.Round(rows.Average(r => r.Progress), 1)));
    }

    private static async Task<IResult> GetFilterOptionsAsync(
        IProgressLogRepository repository,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var rows = await LoadRowsAsync(repository, jobOrders, currentUser, cancellationToken);
        var logs = await repository.GetAllForClientAsync(ClientOf(currentUser), null, cancellationToken);

        return Results.Ok(new
        {
            JobOrders = rows
                .OrderByDescending(r => r.JobOrderNo, StringComparer.OrdinalIgnoreCase)
                .Select(r => new { Id = r.JobOrderId, r.JobOrderNo, r.JobName, Label = $"{r.JobOrderNo} – {r.JobName}", r.JobStatus, r.Progress }),
            Processes = Merge([], rows.Select(r => r.Process)),
            Stages = Merge(ProgressDefaults.Stages, logs.Select(l => l.Stage)),
            DefaultStage = ProgressDefaults.DefaultStage,
            UpdateStatuses = ProgressStatuses.Reportable,
            Statuses = ProgressStatuses.All
        });
    }

    /// <summary>The updates themselves, newest first; jobOrderId, from / to (to inclusive).</summary>
    private static async Task<IResult> GetUpdatesAsync(
        IProgressLogRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? jobOrderId = null,
        DateTime? from = null,
        DateTime? to = null,
        int page = 1,
        int pageSize = 20)
    {
        (page, pageSize) = Paging(page, pageSize, 20);
        var window = Window(null, from, to, DateTime.UtcNow);

        var rows = (await repository.GetAllForClientAsync(ClientOf(currentUser), null, cancellationToken))
            .Where(l => string.IsNullOrWhiteSpace(jobOrderId) || l.JobId == jobOrderId || Same(l.JobOrderNo, jobOrderId))
            .Where(l => InWindow(l.Timestamp ?? l.CreatedAt, window))
            .OrderByDescending(l => l.Timestamp ?? l.CreatedAt)
            .Select(ProgressUpdateResponse.From)
            .ToList();

        return Results.Ok(new { Items = PageOf(rows, page, pageSize), Total = rows.Count, Page = page, PageSize = pageSize });
    }

    private static async Task<IResult> ExportAsync(
        IProgressLogRepository repository,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? jobOrderId = null,
        string? process = null,
        string? stage = null,
        string? status = null,
        DateTime? from = null,
        DateTime? to = null,
        string? sortBy = null,
        string? sortDir = null)
    {
        var rows = Sort(Filter(await LoadRowsAsync(repository, jobOrders, currentUser, cancellationToken), search, jobOrderId, process, stage, status, from, to), sortBy, sortDir);

        return CsvFile(
            "progress-log",
            "Job Order No.,Job Title / Work Order,Process,Stage / Routing,Task,Planned Start,Planned End,Progress (%),Expected (%),Status,Last Update,Updated By,Remarks",
            rows.Select(r => new[]
            {
                Csv(r.JobOrderNo), Csv(r.JobName), Csv(r.Process), Csv(r.Stage), Csv(r.Task),
                Date(r.PlannedStart, "yyyy-MM-dd"), Date(r.PlannedEnd, "yyyy-MM-dd"), Num(r.Progress, "0.#"), Num(r.ExpectedProgress, "0.#"),
                Csv(r.Status), Date(r.LastUpdate), Csv(r.LastUpdatedBy), Csv(r.LastRemarks)
            }));
    }

    private static async Task<IResult> GetByJobAsync(string jobId, IProgressLogRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken) =>
        Results.Ok((await repository.GetByJobIdAsync(jobId, cancellationToken)).Where(l => Visible(l, currentUser)).Select(ProgressUpdateResponse.From));

    private static async Task<IResult> GetByAssetAsync(string assetId, IProgressLogRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken) =>
        Results.Ok((await repository.GetByAssetIdAsync(assetId, cancellationToken)).Where(l => Visible(l, currentUser)).Select(ProgressUpdateResponse.From));

    private static async Task<IResult> GetByTaskAsync(string taskId, IProgressLogRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken) =>
        Results.Ok((await repository.GetByTaskIdAsync(taskId, cancellationToken)).Where(l => Visible(l, currentUser)).Select(ProgressUpdateResponse.From));

    private static async Task<IResult> GetByIdAsync(string id, IProgressLogRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var (log, error) = await LoadAsync(id, repository, currentUser, cancellationToken);
        return log is null ? error! : Results.Ok(ProgressUpdateResponse.From(log));
    }

    // ------------------------------------------------------------------ commands

    /// <summary>Add Progress Update. Refused (409) for a cancelled job order.</summary>
    private static async Task<IResult> CreateAsync(
        SaveProgressRequest request,
        IProgressLogRepository repository,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var errors = request.Validate(isCreate: true);

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var user = currentUser.GetCurrentUser();
        var clientId = user?.ClientId;
        var job = await FindJobOrderAsync(request.RequestedJob!, jobOrders, clientId, cancellationToken);

        if (job is null)
        {
            return Invalid("JobOrderId", $"Job Order '{request.RequestedJob}' not found.");
        }

        if (job.Status == JobOrderStatuses.Cancelled)
        {
            return Results.Conflict(new { message = $"{job.JobOrderNo} is cancelled; progress cannot be logged." });
        }

        // Released through the execution engine: progress is calculated from stages / tasks / quantities and the
        // engine writes the log itself, so this screen is read-only history for the job.
        if (IsEngineRun(job))
        {
            return Results.Conflict(new
            {
                message = $"{job.JobOrderNo} runs on process {job.ProcessCode ?? job.ProcessMasterId}; its progress is calculated ({job.ProgressMethod}). " +
                          $"Use PATCH /api/job-orders/{job.Id}/execution-progress to override it."
            });
        }

        var log = new ProgressLogEntity
        {
            LogId = await repository.NextNumberAsync(clientId, "log_id", ProgressDefaults.Prefix, 6, cancellationToken),
            JobId = job.Id,
            JobOrderNo = job.JobOrderNo,
            JobName = job.JobName,
            Process = job.Category,
            AssetId = job.AssetId,
            Stage = ProgressDefaults.DefaultStage,
            UpdateSource = "Manual",
            Timestamp = DateTime.UtcNow,
            ClientId = clientId,
            TenantId = user?.TenantId,
            CreatedBy = user?.UserName ?? request.UserName,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        if (Apply(request, log) is { } invalid)
        {
            return invalid;
        }

        log = await repository.CreateAsync(log, cancellationToken);

        await eventLogger.LogAsync(EntityName, log.Id, log.LogId, EventAction.Created, cancellationToken);

        return Results.Created($"/api/progress-logs/{log.Id}", ProgressUpdateResponse.From(log));
    }

    /// <summary>Edit an update. A field left null keeps its value; the job cannot change.</summary>
    private static async Task<IResult> UpdateAsync(
        string id,
        SaveProgressRequest request,
        IProgressLogRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (log, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (log is null)
        {
            return error!;
        }

        if (IsEngineRow(log))
        {
            return Results.Conflict(new { message = $"{log.LogId} was written by the execution engine ({log.UpdateSource}) and is read-only history." });
        }

        var errors = request.Validate(isCreate: false);

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        if (request.RequestedJob is { } job && job != log.JobId && !Same(job, log.JobOrderNo))
        {
            return Invalid("JobOrderId", "An update's job order cannot be changed; add a new update instead.");
        }

        if (Apply(request, log) is { } invalid)
        {
            return invalid;
        }

        log.UpdatedBy = UserOf(currentUser, request.UserName);
        log.UpdatedAt = DateTime.UtcNow;

        if (!await repository.UpdateAsync(log.Id, log, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, log.Id, log.LogId, EventAction.Updated, cancellationToken);

        return Results.Ok(ProgressUpdateResponse.From(log));
    }

    private static async Task<IResult> DeleteAsync(
        string id,
        IProgressLogRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (log, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (log is null)
        {
            return error!;
        }

        if (IsEngineRow(log))
        {
            return Results.Conflict(new { message = $"{log.LogId} was written by the execution engine ({log.UpdateSource}) and is read-only history." });
        }

        if (!await repository.SoftDeleteAsync(log.Id, UserOf(currentUser), cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, log.Id, log.LogId, EventAction.Deleted, cancellationToken);

        return Results.NoContent();
    }

    private static async Task<IResult> BulkDeleteAsync(
        BulkDeleteProgressRequest request,
        IProgressLogRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (request.Ids is null || request.Ids.Count == 0)
        {
            return Invalid("Ids", "Select at least one update.");
        }

        // Rows the execution engine wrote are history and are kept.
        var ids = new List<string>();
        var skipped = 0;

        foreach (var id in request.Ids.Where(MongoObjectId.IsValid).Distinct())
        {
            if (await repository.GetByIdAsync(id, cancellationToken) is { } log && IsEngineRow(log)) skipped++;
            else ids.Add(id);
        }

        var deleted = ids.Count == 0 ? 0 : await repository.SoftDeleteManyAsync(ids, ClientOf(currentUser), UserOf(currentUser, request.UserName), cancellationToken);
        return Results.Ok(new { deleted, skippedEngineRows = skipped });
    }

    // ------------------------------------------------------------------ job detail, status menu, stages, evidence

    private sealed record StageView(string Name, double Percent, string State);

    /// <summary>
    /// The job's detail panel: owner, asset, location, the stage strip (done / now / todo with %), task counts,
    /// the progress trend, the updates and the evidence.
    /// </summary>
    private static async Task<IResult> GetJobDetailAsync(
        string jobId, IProgressLogRepository repository, IJobOrderRepository jobOrders, JobExecutionService engine, IWipStore<ProgressAttachment> attachments,
        ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var job = await FindJobOrderAsync(jobId, jobOrders, ClientOf(currentUser), cancellationToken);
        if (job is null) return Results.NotFound(new { message = "Job order not found." });

        var logs = await LogsOfAsync(job, repository, currentUser, cancellationToken);
        var latest = logs.LastOrDefault();
        var row = ProgressHealth.Row(job, latest, logs.Count, DateTime.UtcNow);
        var engineStages = await engine.StagesOfAsync(job.Id, cancellationToken);
        var (stages, current) = StagesOf(job, engineStages, logs, row.Progress);

        int done, inProgress, total;
        var instances = engineStages.Count > 0 ? await engine.TasksOfAsync(job.Id, cancellationToken) : [];
        if (instances.Count > 0)
        {
            total = instances.Count;
            done = instances.Count(t => t.CompletedAt is not null);
            inProgress = instances.Count(t => t.CompletedAt is null && t.StartedAt is not null);
        }
        else
        {
            total = job.Tasks.Count;
            done = job.Tasks.Count(t => t.IsCompleted);
            // A task named on an update since its last completion is being worked on.
            inProgress = job.Tasks.Count(t => !t.IsCompleted && logs.Any(l =>
                (Clean(l.TaskId) is not null && Same(l.TaskId, t.TaskMasterId)) || (Clean(l.TaskName) is not null && Same(l.TaskName, t.TaskName))));
        }

        var files = await attachments.FindAsync(attachments.Scope(job.ClientId) & attachments.Filter.Eq(x => x.JobId, job.Id), cancellationToken: cancellationToken);

        return Results.Ok(new
        {
            jobOrderId = job.Id,
            job.JobOrderNo,
            job.JobName,
            process = row.Process,
            owner = job.AssignedTo,
            assetId = job.AssetId,
            assetName = logs.LastOrDefault(l => l.AssetName is not null)?.AssetName ?? job.AssetId,
            location = job.LocationName,
            plannedStart = job.PlannedStartDate,
            plannedEnd = job.PlannedEndDate,
            progress = row.Progress,
            expectedProgress = row.ExpectedProgress,
            status = row.Status,
            lastUpdate = row.LastUpdate,
            stages = stages.Select(s => new { name = s.Name, percent = s.Percent, state = s.State }),
            currentStage = current,
            tasks = new { done, inProgress, pending = Math.Max(0, total - done - inProgress), total },
            trend = logs.Select(l => new { at = l.Timestamp ?? l.CreatedAt, progress = l.ProgressPercentage ?? 0 }),
            entries = logs.AsEnumerable().Reverse().Select(ProgressUpdateResponse.From),
            attachments = files.OrderByDescending(f => f.UploadedAt).Select(AttachmentView)
        });
    }

    /// <summary>
    /// Status menu: writes an update at the job's current % (100 for Completed) with the remarks, or a generated one.
    /// MarkStageComplete completes a stage instead (as POST /jobs/{jobId}/stages/complete).
    /// </summary>
    private static async Task<IResult> SetJobStatusAsync(
        string jobId, ProgressJobStatusRequest request, IProgressLogRepository repository, IJobOrderRepository jobOrders, JobExecutionService engine,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        if (request.MarkStageComplete == true)
        {
            return await CompleteStageAsync(jobId, new ProgressStageCompleteRequest(request.Stage, request.Remarks), repository, jobOrders, engine, currentUser, eventLogger, cancellationToken);
        }

        var status = ProgressStatuses.Normalize(request.Status);
        if (status is null || !ProgressStatuses.Reportable.Contains(status))
        {
            return Invalid("Status", $"Status must be one of: {string.Join(", ", ProgressStatuses.Reportable)}.");
        }

        var (job, error) = await WritableJobAsync(jobId, jobOrders, currentUser, cancellationToken);
        if (job is null) return error!;

        var logs = await LogsOfAsync(job, repository, currentUser, cancellationToken);
        var latest = logs.LastOrDefault();
        var progress = status == ProgressStatuses.Completed ? 100 : latest?.ProgressPercentage ?? job.ProgressPercentage;
        var (_, current) = StagesOf(job, [], logs, progress);

        var log = await NewLogAsync(job, repository, currentUser, cancellationToken);
        log.Stage = Clean(request.Stage) ?? latest?.Stage ?? current;
        log.ProgressPercentage = Math.Round(progress, 1);
        log.UpdateStatus = status;
        log.Remarks = Clean(request.Remarks) ?? $"Status set to {status}.";
        if (status == ProgressStatuses.Completed) log.StagePercent = 100;

        log = await repository.CreateAsync(log, cancellationToken);
        await eventLogger.LogAsync(EntityName, log.Id, log.LogId, EventAction.Created, cancellationToken);
        return Results.Ok(ProgressUpdateResponse.From(log));
    }

    /// <summary>Mark a stage (default: the current one) complete: an update with the stage at 100% and the job % moved up to match.</summary>
    private static async Task<IResult> CompleteStageAsync(
        string jobId, ProgressStageCompleteRequest request, IProgressLogRepository repository, IJobOrderRepository jobOrders, JobExecutionService engine,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var (job, error) = await WritableJobAsync(jobId, jobOrders, currentUser, cancellationToken);
        if (job is null) return error!;

        var logs = await LogsOfAsync(job, repository, currentUser, cancellationToken);
        var latest = logs.LastOrDefault();
        var progress = latest?.ProgressPercentage ?? job.ProgressPercentage;
        var (stages, current) = StagesOf(job, [], logs, progress);

        var stage = Clean(request.Stage) is { } asked ? stages.FirstOrDefault(s => Same(s.Name, asked))?.Name ?? asked : current;
        if (stage is null) return Invalid("Stage", "There is no stage to complete.");
        if (stages.FirstOrDefault(s => Same(s.Name, stage)) is { State: "done" })
        {
            return Results.Conflict(new { message = $"{stage} is already complete on {job.JobOrderNo}." });
        }

        var index = Math.Max(0, stages.FindIndex(s => Same(s.Name, stage)));
        var last = index >= stages.Count - 1;
        var newProgress = last ? 100 : Math.Max(progress, Math.Round((index + 1) * 100.0 / Math.Max(1, stages.Count), 1));

        var log = await NewLogAsync(job, repository, currentUser, cancellationToken);
        log.Stage = stage;
        log.StagePercent = 100;
        log.ProgressPercentage = newProgress;
        log.UpdateStatus = newProgress >= 100 ? ProgressStatuses.Completed
            : ProgressStatuses.Normalize(latest?.UpdateStatus) is { } s && s != ProgressStatuses.Completed ? s : ProgressStatuses.InProgress;
        log.Remarks = Clean(request.Remarks) ?? $"{stage} stage completed.";

        log = await repository.CreateAsync(log, cancellationToken);
        await eventLogger.LogAsync(EntityName, log.Id, log.LogId, EventAction.Created, cancellationToken);

        var after = StagesOf(job, [], [.. logs, log], newProgress);
        return Results.Ok(new
        {
            update = ProgressUpdateResponse.From(log),
            stages = after.Stages.Select(s => new { name = s.Name, percent = s.Percent, state = s.State }),
            currentStage = after.Current
        });
    }

    private static async Task<IResult> GetAttachmentsAsync(
        string jobId, IJobOrderRepository jobOrders, IWipStore<ProgressAttachment> attachments, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var job = await FindJobOrderAsync(jobId, jobOrders, ClientOf(currentUser), cancellationToken);
        if (job is null) return Results.NotFound(new { message = "Job order not found." });

        var files = await attachments.FindAsync(attachments.Scope(job.ClientId) & attachments.Filter.Eq(x => x.JobId, job.Id), cancellationToken: cancellationToken);
        return Results.Ok(files.OrderByDescending(f => f.UploadedAt).Select(AttachmentView));
    }

    /// <summary>Add evidence (metadata; the file is stored by the Media service).</summary>
    private static async Task<IResult> AddAttachmentAsync(
        string jobId, ProgressAttachmentRequest request, IJobOrderRepository jobOrders, IWipStore<ProgressAttachment> attachments, ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var name = Clean(request.FileName) ?? Clean(request.Name);
        if (name is null) return Invalid("FileName", "File name is required.");
        var kind = KindOf(request.Kind, name);
        if (kind is null) return Invalid("Kind", $"Kind must be one of: {string.Join(", ", ProgressDefaults.AttachmentKinds)}.");

        var job = await FindJobOrderAsync(jobId, jobOrders, ClientOf(currentUser), cancellationToken);
        if (job is null) return Results.NotFound(new { message = "Job order not found." });

        var user = currentUser.GetCurrentUser();
        var file = await attachments.CreateAsync(new ProgressAttachment
        {
            JobId = job.Id, JobOrderNo = job.JobOrderNo, LogId = Clean(request.LogId), FileName = name, Url = Clean(request.Url), Size = request.Size,
            Kind = kind, Label = Clean(request.Label) ?? name, UploadedBy = user?.UserName, UploadedAt = DateTime.UtcNow,
            ClientId = job.ClientId, TenantId = job.TenantId, CreatedBy = user?.UserName, CreatedAt = DateTime.UtcNow, Status = "Active", IsDeleted = false
        }, cancellationToken);

        return Results.Created($"/api/progress-logs/jobs/{job.Id}/attachments/{file.Id}", AttachmentView(file));
    }

    private static async Task<IResult> DeleteAttachmentAsync(
        string jobId, string attachmentId, IJobOrderRepository jobOrders, IWipStore<ProgressAttachment> attachments, ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var job = await FindJobOrderAsync(jobId, jobOrders, ClientOf(currentUser), cancellationToken);
        if (job is null) return Results.NotFound(new { message = "Job order not found." });
        if (!MongoObjectId.IsValid(attachmentId)) return Results.NotFound(new { message = "Attachment not found." });

        var file = await attachments.GetScopedAsync(attachmentId, job.ClientId, cancellationToken);
        if (file is null || file.JobId != job.Id) return Results.NotFound(new { message = "Attachment not found." });

        file.IsDeleted = true;
        file.UpdatedBy = UserOf(currentUser);
        file.UpdatedAt = DateTime.UtcNow;
        await attachments.UpdateAsync(file.Id, file, cancellationToken);
        return Results.NoContent();
    }

    private static object AttachmentView(ProgressAttachment f) => new
    {
        id = f.Id, fileName = f.FileName, url = f.Url, kind = f.Kind, label = f.Label, size = f.Size, logId = f.LogId, uploadedBy = f.UploadedBy, uploadedAt = f.UploadedAt
    };

    private static string? KindOf(string? kind, string fileName)
    {
        if (Clean(kind) is { } k)
        {
            var lower = k.ToLowerInvariant();
            return lower switch
            {
                "image" or "picture" => "photo",
                "doc" or "file" => "document",
                _ => ProgressDefaults.AttachmentKinds.FirstOrDefault(x => x == lower)
            };
        }

        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".heic" or ".bmp" => "photo",
            ".mp4" or ".mov" or ".avi" or ".webm" or ".mkv" => "video",
            _ => "document"
        };
    }

    private static async Task<List<ProgressLogEntity>> LogsOfAsync(JobOrder job, IProgressLogRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken) =>
        (await repository.GetByJobIdAsync(job.Id, cancellationToken)).Where(l => Visible(l, currentUser)).OrderBy(l => l.Timestamp ?? l.CreatedAt).ToList();

    /// <summary>A job whose progress this screen may write (not cancelled, not calculated by the execution engine).</summary>
    private static async Task<(JobOrder? Job, IResult? Error)> WritableJobAsync(string jobId, IJobOrderRepository jobOrders, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var job = await FindJobOrderAsync(jobId, jobOrders, ClientOf(currentUser), cancellationToken);
        if (job is null) return (null, Results.NotFound(new { message = "Job order not found." }));
        if (job.Status == JobOrderStatuses.Cancelled) return (null, Results.Conflict(new { message = $"{job.JobOrderNo} is cancelled; progress cannot be logged." }));
        if (IsEngineRun(job))
        {
            return (null, Results.Conflict(new
            {
                message = $"{job.JobOrderNo} runs on process {job.ProcessCode ?? job.ProcessMasterId}; its progress is calculated ({job.ProgressMethod}). " +
                          $"Use PATCH /api/job-orders/{job.Id}/execution-progress to override it."
            }));
        }

        return (job, null);
    }

    private static async Task<ProgressLogEntity> NewLogAsync(JobOrder job, IProgressLogRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var user = currentUser.GetCurrentUser();
        return new ProgressLogEntity
        {
            LogId = await repository.NextNumberAsync(job.ClientId, "log_id", ProgressDefaults.Prefix, 6, cancellationToken),
            JobId = job.Id, JobOrderNo = job.JobOrderNo, JobName = job.JobName, Process = job.Category, AssetId = job.AssetId,
            UpdateSource = "Manual", Timestamp = DateTime.UtcNow, ClientId = job.ClientId, TenantId = user?.TenantId ?? job.TenantId,
            CreatedBy = user?.UserName, CreatedAt = DateTime.UtcNow, IsDeleted = false
        };
    }

    /// <summary>
    /// The stage strip. Engine-run jobs: their stage instances. Otherwise the screen's stages (plus any other stage
    /// logged): the overall % spread evenly across them (as the screen does), a stage marked complete at 100, and every
    /// stage before the last one logged counted done.
    /// </summary>
    private static (List<StageView> Stages, string? Current) StagesOf(JobOrder job, List<JobStageInstance> engineStages, List<ProgressLogEntity> logs, double progress)
    {
        if (engineStages.Count > 0)
        {
            var now = engineStages.FirstOrDefault(s => s.StageNo == job.CurrentStageNo && !StageStatuses.Done.Contains(s.Status))
                ?? engineStages.FirstOrDefault(s => s.Status == StageStatuses.InProgress)
                ?? engineStages.FirstOrDefault(s => !StageStatuses.Done.Contains(s.Status));
            return (engineStages.Select(s => new StageView(s.StageName,
                StageStatuses.Done.Contains(s.Status) ? 100 : Math.Round(s.CompletionPercentage, 1),
                StageStatuses.Done.Contains(s.Status) ? "done" : s == now ? "now" : "todo")).ToList(), now?.StageName ?? engineStages[^1].StageName);
        }

        var names = ProgressDefaults.ScreenStages.ToList();
        foreach (var logged in logs.Select(l => Clean(l.Stage)).Where(s => s is not null))
        {
            if (!names.Any(n => Same(n, logged))) names.Add(logged!);
        }

        var n = names.Count;
        var lastLogged = logs.Select(l => names.FindIndex(x => Same(x, l.Stage))).DefaultIfEmpty(-1).Max();
        var percents = names.Select((name, i) =>
        {
            if (progress >= 100) return 100d;
            var marked = logs.Where(l => Same(l.Stage, name) && l.StagePercent is not null).Select(l => l.StagePercent!.Value).DefaultIfEmpty(0).Max();
            var spread = Math.Clamp((progress - i * 100.0 / n) * n, 0, 100);
            var before = i < lastLogged ? 100d : 0d;
            return Math.Round(Math.Max(marked, Math.Max(spread, before)), 1);
        }).ToList();

        var current = percents.FindIndex(p => p < 100);
        if (current < 0) current = n - 1;
        return (names.Select((name, i) => new StageView(name, percents[i], percents[i] >= 100 ? "done" : i == current ? "now" : "todo")).ToList(), names[current]);
    }

    // ------------------------------------------------------------------ helpers

    private static bool Visible(ProgressLogEntity l, ICurrentUserAccessor currentUser)
    {
        var clientId = ClientOf(currentUser);
        return !l.IsDeleted && (string.IsNullOrWhiteSpace(clientId) || l.ClientId == clientId);
    }

    private static async Task<(ProgressLogEntity? Log, IResult? Error)> LoadAsync(
        string id, IProgressLogRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return (null, Results.BadRequest(new { message = "Invalid progress update id." }));
        }

        var log = await repository.GetByIdAsync(id, cancellationToken);
        return log is null || !Visible(log, currentUser) ? (null, Results.NotFound()) : (log, null);
    }

    internal static async Task<JobOrder?> FindJobOrderAsync(string reference, IJobOrderRepository jobOrders, string? clientId, CancellationToken cancellationToken)
    {
        var order = MongoObjectId.IsValid(reference)
            ? await jobOrders.GetByIdAsync(reference, cancellationToken)
            : await jobOrders.FindByNoAsync(clientId, reference, cancellationToken);

        return order is null || order.IsDeleted || (!string.IsNullOrWhiteSpace(clientId) && order.ClientId != clientId) ? null : order;
    }

    /// <summary>Copies the request onto the update; Completed needs 100%, and 100% defaults to Completed.</summary>
    private static IResult? Apply(SaveProgressRequest request, ProgressLogEntity log)
    {
        if (request.Stage is not null)
        {
            log.Stage = Clean(request.Stage);
        }

        if (request.Task is not null)
        {
            log.TaskName = Clean(request.Task);
        }

        if (request.TaskId is not null)
        {
            log.TaskId = Clean(request.TaskId);
        }

        if (request.RequestedProgress is { } progress)
        {
            log.ProgressPercentage = Math.Round(progress, 1);
        }

        if (request.Remarks is not null)
        {
            log.Remarks = Clean(request.Remarks);
        }

        if (request.Timestamp is { } at)
        {
            log.Timestamp = at;
        }

        if (request.UpdateSource is not null)
        {
            log.UpdateSource = Clean(request.UpdateSource);
        }

        if (request.SensorData is not null)
        {
            log.SensorData = Clean(request.SensorData);
        }

        var current = ProgressStatuses.Normalize(log.UpdateStatus);
        var status = ProgressStatuses.Normalize(request.Status) ?? (request.RequestedProgress is null
            ? current ?? ProgressStatuses.InProgress
            : log.ProgressPercentage >= 100
                ? ProgressStatuses.Completed
                : current is null or ProgressStatuses.Completed ? ProgressStatuses.InProgress : current);

        if (status == ProgressStatuses.Completed && log.ProgressPercentage < 100)
        {
            return Invalid("Status", "Completed needs progress at 100%.");
        }

        log.UpdateStatus = status;
        return null;
    }

    private static async Task<List<ProgressJobRow>> LoadRowsAsync(
        IProgressLogRepository repository, IJobOrderRepository jobOrders, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var clientId = ClientOf(currentUser);
        var now = DateTime.UtcNow;
        var (orders, _) = await jobOrders.SearchAsync(new JobOrderQuery(clientId, null, null, null, null, null, null, null, null, null), 1, int.MaxValue, cancellationToken);
        var latest = await repository.GetLatestByJobAsync(clientId, cancellationToken);

        return orders
            .Where(o => o.Status != JobOrderStatuses.Cancelled)
            .Select(o => latest.TryGetValue(o.Id, out var l) ? ProgressHealth.Row(o, l.Latest, l.Count, now) : ProgressHealth.Row(o, null, 0, now))
            .ToList();
    }

    private static List<ProgressJobRow> Filter(
        List<ProgressJobRow> rows, string? search, string? jobOrderId, string? process, string? stage, string? status, DateTime? from, DateTime? to)
    {
        IEnumerable<ProgressJobRow> result = rows;

        if (!string.IsNullOrWhiteSpace(jobOrderId))
        {
            result = result.Where(r => r.JobOrderId == jobOrderId.Trim() || Same(r.JobOrderNo, jobOrderId));
        }

        if (!string.IsNullOrWhiteSpace(process))
        {
            result = result.Where(r => Same(r.Process, process));
        }

        if (!string.IsNullOrWhiteSpace(stage))
        {
            result = result.Where(r => Same(r.Stage, stage));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            result = result.Where(r => Same(r.Status, ProgressStatuses.Normalize(status) ?? status));
        }

        if (from is not null || to is not null)
        {
            var window = Window(null, from, to, DateTime.UtcNow);
            result = result.Where(r => InWindow(r.LastUpdate, window));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim();
            result = result.Where(r => Has(r.JobOrderNo, text) || Has(r.JobName, text) || Has(r.AssetId, text)
                || Has(r.LocationName, text) || Has(r.Stage, text) || Has(r.Task, text) || Has(r.Process, text));
        }

        return result.ToList();
    }

    private static List<ProgressJobRow> Sort(List<ProgressJobRow> rows, string? sortBy, string? sortDir)
    {
        var text = StringComparer.OrdinalIgnoreCase;
        var key = sortBy?.Trim().ToLowerInvariant();
        var desc = string.IsNullOrWhiteSpace(sortDir) ? key is null or "joborderno" : IsDescending(sortDir);

        var ordered = key switch
        {
            "jobname" or "title" => Order(rows, r => r.JobName, text, desc),
            "process" => Order(rows, r => r.Process, text, desc),
            "stage" => Order(rows, r => r.Stage, text, desc),
            "plannedstart" => Order(rows, r => r.PlannedStart, Comparer<DateTime?>.Default, desc),
            "plannedend" => Order(rows, r => r.PlannedEnd, Comparer<DateTime?>.Default, desc),
            "progress" => Order(rows, r => r.Progress, Comparer<double>.Default, desc),
            "status" => Order(rows, r => Array.IndexOf(ProgressStatuses.All, r.Status), Comparer<int>.Default, desc),
            "lastupdate" => Order(rows, r => r.LastUpdate, Comparer<DateTime?>.Default, desc),
            _ => Order(rows, r => r.JobOrderNo, text, desc)
        };

        return ordered.ThenBy(r => r.JobOrderNo, text).ToList();
    }

    private static bool IsEngineRun(JobOrder job) =>
        job.ReleasedAt is not null && !string.Equals(ProgressMethods.Normalize(job.ProgressMethod), ProgressMethods.Manual, StringComparison.Ordinal);

    private static bool IsEngineRow(ProgressLogEntity log) =>
        log.UpdateSource is "System" or "Device";
}
