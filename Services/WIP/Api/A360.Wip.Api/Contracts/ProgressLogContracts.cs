using A360.Wip.Domain.Entities;
using ProgressLogEntity = A360.Wip.Domain.Entities.ProgressLog;

namespace A360.Wip.Api.Contracts;

/// <summary>
/// Add Progress Update / edit an update. Job Order is JobOrderId or JobOrderNo; Progress is 0–100.
/// On create Job Order, Progress and Remarks are required; on edit a field left null keeps its value.
/// Status defaults to Completed at 100% and In Progress otherwise.
/// </summary>
public sealed record SaveProgressRequest(
    string? JobOrderId = null,
    string? JobOrderNo = null,
    string? Stage = null,
    string? Task = null,
    string? TaskId = null,
    double? ProgressPercentage = null,
    double? Progress = null,
    string? Status = null,
    string? Remarks = null,
    DateTime? Timestamp = null,
    string? UpdateSource = null,
    string? SensorData = null,
    string? UserName = null)
{
    public string? RequestedJob => Clean(JobOrderId) ?? Clean(JobOrderNo);

    public double? RequestedProgress => ProgressPercentage ?? Progress;

    public Dictionary<string, string[]> Validate(bool isCreate)
    {
        var errors = new Dictionary<string, string[]>();

        if (isCreate && RequestedJob is null)
        {
            errors["JobOrderId"] = ["Job Order is required."];
        }

        if (isCreate && RequestedProgress is null)
        {
            errors["ProgressPercentage"] = ["Progress % is required."];
        }
        else if (RequestedProgress is < 0 or > 100)
        {
            errors["ProgressPercentage"] = ["Progress must be between 0 and 100."];
        }

        if ((isCreate || Remarks is not null) && Clean(Remarks) is null)
        {
            errors["Remarks"] = ["Remarks are required."];
        }

        if (!string.IsNullOrWhiteSpace(Status) && !ProgressStatuses.Reportable.Contains(ProgressStatuses.Normalize(Status)))
        {
            errors["Status"] = [$"Status must be one of: {string.Join(", ", ProgressStatuses.Reportable)}."];
        }

        return errors;
    }

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed record BulkDeleteProgressRequest(List<string>? Ids, string? UserName = null);

/// <summary>Evidence metadata (the file is uploaded to the Media service). Kind: photo, video or document (guessed from the name when omitted).</summary>
public sealed record ProgressAttachmentRequest(
    string? FileName = null, string? Name = null, string? Url = null, long? Size = null, string? Kind = null, string? Label = null, string? LogId = null);

/// <summary>Status menu of a job row; MarkStageComplete (with Stage, default the current stage) completes a stage instead.</summary>
public sealed record ProgressJobStatusRequest(string? Status = null, string? Remarks = null, string? Stage = null, bool? MarkStageComplete = null);

public sealed record ProgressStageCompleteRequest(string? Stage = null, string? Remarks = null);

public sealed record ProgressUpdateResponse(
    string Id,
    string LogId,
    string? JobOrderId,
    string? JobOrderNo,
    string? JobName,
    string? Process,
    string? Stage,
    string? TaskId,
    string? Task,
    double ProgressPercentage,
    string Status,
    string? Remarks,
    DateTime? Timestamp,
    string? UpdateSource,
    string? UpdatedBy,
    string? AssetId)
{
    public static ProgressUpdateResponse From(ProgressLogEntity l) => new(
        l.Id,
        l.LogId,
        l.JobId,
        l.JobOrderNo,
        l.JobName,
        l.Process,
        l.Stage,
        l.TaskId,
        l.TaskName,
        l.ProgressPercentage ?? 0,
        ProgressStatuses.Normalize(l.UpdateStatus) ?? ProgressStatuses.InProgress,
        l.Remarks,
        l.Timestamp ?? l.CreatedAt,
        l.UpdateSource,
        l.CreatedBy,
        l.AssetId);
}

/// <summary>A job order with its latest progress update: one row of the Progress Log grid.</summary>
public sealed record ProgressJobRow(
    string JobOrderId,
    string JobOrderNo,
    string JobName,
    string? Process,
    string? Stage,
    string? Task,
    DateTime? PlannedStart,
    DateTime? PlannedEnd,
    double Progress,
    double? ExpectedProgress,
    string Status,
    string? JobStatus,
    DateTime? LastUpdate,
    string? LastUpdatedBy,
    string? LastRemarks,
    int UpdateCount,
    string? AssetId,
    string? LocationName,
    string? LatestUpdateId);

public sealed record ProgressPageResponse(IReadOnlyList<ProgressJobRow> Items, long Total, int Page, int PageSize);

public sealed record ProgressSummaryResponse(long TotalJobs, long OnTrack, long InProgress, long AtRisk, long Delayed, long OnHold, long Completed, long NotStarted, double OverallProgress);

/// <summary>
/// The row status of a job: Completed when the job or its latest update is; On Hold when either is; Delayed once past
/// the planned end below 100% (or when reported); At Risk / On Track when reported. A plain "In Progress" update (or
/// none) is judged on schedule: progress at or above the share of the planned window elapsed is On Track, up to
/// <see cref="ProgressStatuses.AtRiskLag"/> points behind is In Progress, further behind is At Risk.
/// </summary>
public static class ProgressHealth
{
    public static double? Expected(JobOrder job, DateTime now)
    {
        if (job.PlannedStartDate is not { } start || job.PlannedEndDate is not { } end || end <= start)
        {
            return null;
        }

        var share = (now - start).TotalMinutes / (end - start).TotalMinutes;
        return Math.Round(Math.Clamp(share, 0, 1) * 100, 1);
    }

    public static ProgressJobRow Row(JobOrder job, ProgressLogEntity? latest, int count, DateTime now)
    {
        var progress = latest?.ProgressPercentage ?? job.ProgressPercentage;
        var expected = Expected(job, now);
        var reported = ProgressStatuses.Normalize(latest?.UpdateStatus);
        var jobStatus = job.Status;

        string status;

        if (jobStatus == JobOrderStatuses.Completed || reported == ProgressStatuses.Completed)
        {
            status = ProgressStatuses.Completed;
        }
        else if (jobStatus == JobOrderStatuses.OnHold || reported == ProgressStatuses.OnHold)
        {
            status = ProgressStatuses.OnHold;
        }
        else if ((job.PlannedEndDate is { } end && end < now && progress < 100) || reported == ProgressStatuses.Delayed)
        {
            status = ProgressStatuses.Delayed;
        }
        else if (reported is ProgressStatuses.AtRisk or ProgressStatuses.OnTrack)
        {
            status = reported;
        }
        else if (latest is null && progress <= 0 && jobStatus is null or JobOrderStatuses.NotStarted)
        {
            status = ProgressStatuses.NotStarted;
        }
        else if (expected is { } e)
        {
            var lag = e - progress;
            status = lag <= 0 ? ProgressStatuses.OnTrack : lag <= ProgressStatuses.AtRiskLag ? ProgressStatuses.InProgress : ProgressStatuses.AtRisk;
        }
        else
        {
            status = ProgressStatuses.InProgress;
        }

        return new ProgressJobRow(
            job.Id,
            job.JobOrderNo,
            job.JobName,
            latest?.Process ?? job.Category,
            latest?.Stage,
            latest?.TaskName,
            job.PlannedStartDate,
            job.PlannedEndDate,
            Math.Round(progress, 1),
            expected,
            status,
            jobStatus,
            latest?.Timestamp ?? latest?.CreatedAt,
            latest?.CreatedBy,
            latest?.Remarks,
            count,
            job.AssetId,
            job.LocationName,
            latest?.Id);
    }
}
