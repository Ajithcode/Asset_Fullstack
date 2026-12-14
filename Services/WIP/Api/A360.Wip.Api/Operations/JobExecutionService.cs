using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using A360.Wip.Repository.Repositories.Operations;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Wip.Api.Operations;

/// <summary>
/// The WIP execution engine. All Job Order lifecycle changes, release (stage / task instance creation), stage routing,
/// task completion and progress calculation go through here, so shop-floor screens, device events and back-office
/// screens follow the same rules and every change leaves a <see cref="JobExecutionEvent"/>.
/// Masters (Job Master, Process Master, Task Master) are only ever read here, never changed.
/// </summary>
public sealed class JobExecutionService
{
    private readonly IJobOrderRepository _orders;
    private readonly IJobMasterRepository _templates;
    private readonly ProcessVersioning _processes;
    private readonly IWipStore<JobStageInstance> _stages;
    private readonly IWipStore<JobTaskInstance> _tasks;
    private readonly IWipStore<JobExecutionEvent> _events;
    private readonly PermitGuard _permits;
    private readonly SlaTracker _sla;
    private readonly WipScreenSync _sync;

    public JobExecutionService(
        IJobOrderRepository orders,
        IJobMasterRepository templates,
        ProcessVersioning processes,
        IWipStore<JobStageInstance> stages,
        IWipStore<JobTaskInstance> tasks,
        IWipStore<JobExecutionEvent> events,
        PermitGuard permits,
        SlaTracker sla,
        WipScreenSync sync)
    {
        _orders = orders;
        _templates = templates;
        _processes = processes;
        _stages = stages;
        _tasks = tasks;
        _events = events;
        _permits = permits;
        _sla = sla;
        _sync = sync;
    }

    // ------------------------------------------------------------------ reading

    public static string LifecycleOf(JobOrder order) =>
        JobLifecycle.Normalize(order.LifecycleStatus) ?? JobLifecycle.FromAnalyticsStatus(order.Status);

    /// <summary>On Track / At Risk / Overdue (Done once completed, closed or cancelled). Never a lifecycle state.</summary>
    public static string HealthOf(JobOrder order, DateTime now)
    {
        var lifecycle = LifecycleOf(order);

        if (lifecycle is JobLifecycle.Completed or JobLifecycle.Closed or JobLifecycle.Cancelled)
        {
            return ScheduleHealth.Done;
        }

        if (order.PlannedEndDate is not { } due)
        {
            return ScheduleHealth.OnTrack;
        }

        if (due < now)
        {
            return ScheduleHealth.Overdue;
        }

        var expected = order.EstimatedCompletion ?? EstimateCompletion(order, now);

        return expected is { } finish && finish > due ? ScheduleHealth.AtRisk : ScheduleHealth.OnTrack;
    }

    /// <summary>Now + the remaining share of the estimated duration (from actual start, else planned start).</summary>
    public static DateTime? EstimateCompletion(JobOrder order, DateTime now)
    {
        if (order.EstimatedDurationMinutes <= 0)
        {
            return order.PlannedEndDate;
        }

        var remaining = order.EstimatedDurationMinutes * (1 - Math.Clamp(order.ProgressPercentage, 0, 100) / 100d);
        var from = order.ActualStartDate is null ? Max(now, order.PlannedStartDate ?? now) : now;

        return from.AddMinutes(remaining);
    }

    public Task<List<JobStageInstance>> StagesOfAsync(string jobOrderId, CancellationToken ct) =>
        _stages.FindAsync(_stages.Filter.Eq(x => x.JobOrderId, jobOrderId) & _stages.Filter.Ne(x => x.IsDeleted, true),
            Builders<JobStageInstance>.Sort.Ascending(x => x.Sequence).Ascending(x => x.StageNo), cancellationToken: ct);

    public Task<List<JobTaskInstance>> TasksOfAsync(string jobOrderId, CancellationToken ct) =>
        _tasks.FindAsync(_tasks.Filter.Eq(x => x.JobOrderId, jobOrderId) & _tasks.Filter.Ne(x => x.IsDeleted, true),
            Builders<JobTaskInstance>.Sort.Ascending(x => x.StageNo).Ascending(x => x.Sequence), cancellationToken: ct);

    public Task<List<JobExecutionEvent>> EventsOfAsync(string jobOrderId, int limit, CancellationToken ct) =>
        _events.FindAsync(_events.Filter.Eq(x => x.JobOrderId, jobOrderId),
            Builders<JobExecutionEvent>.Sort.Descending(x => x.EventTime).Descending(x => x.ReceivedTime), limit: limit, cancellationToken: ct);

    // ------------------------------------------------------------------ lifecycle

    /// <summary>
    /// Move an order through its lifecycle. Enforces the allowed moves, reasons for Hold / Block / Cancel / Rework,
    /// permits before work starts, all mandatory work before completion, and creates stage / task instances on release.
    /// </summary>
    public async Task<OperationResult<JobOrder>> TransitionAsync(
        JobOrder order,
        string target,
        string? reason,
        OpContext ctx,
        CancellationToken ct,
        string? approvedBy = null)
    {
        var to = JobLifecycle.Normalize(target);

        if (to is null)
        {
            return OperationResult<JobOrder>.Invalid("Status", $"Status must be one of: {string.Join(", ", JobLifecycle.All)}.");
        }

        var from = LifecycleOf(order);

        if (from == to)
        {
            return OperationResult<JobOrder>.Success(order);
        }

        if (!JobLifecycle.CanMove(from, to, order.ResumeToStatus))
        {
            var options = JobLifecycle.NextStates(from, order.ResumeToStatus);
            return OperationResult<JobOrder>.Conflict(
                $"A job order cannot move from {from} to {to}. Allowed: {(options.Count == 0 ? "none" : string.Join(", ", options))}.");
        }

        reason = OperationText.Clean(reason);

        if (JobLifecycle.NeedsReason.Contains(to) && reason is null)
        {
            return OperationResult<JobOrder>.Invalid("Reason", $"Give a reason for moving the job order to {to}.");
        }

        var now = DateTime.UtcNow;

        // Releasing creates the execution instances from the pinned process version.
        if (to == JobLifecycle.Released && from is JobLifecycle.Draft or JobLifecycle.PendingApproval)
        {
            var released = await ReleaseAsync(order, ctx, ct);
            if (!released.Ok) return released;
            if (from == JobLifecycle.PendingApproval)
            {
                order.ApprovedAt = now;
                order.ApprovedBy = approvedBy ?? ctx.UserName;
            }
        }

        // Work may only start with valid permits.
        if (to == JobLifecycle.InProgress && from is JobLifecycle.ReadyToStart or JobLifecycle.Released or JobLifecycle.Scheduled)
        {
            var check = await _permits.CheckJobAsync(order, null, now, ct);
            await RecordAsync(order, ExecutionEventTypes.PermitCheck, ctx, ct, toState: check.Passed ? "Passed" : "Failed", remarks: check.Summary);
            if (!check.Passed) return OperationResult<JobOrder>.Conflict($"Job cannot start: {check.Summary}");
        }

        if (to is JobLifecycle.Completed or JobLifecycle.PendingVerification)
        {
            var open = await OpenMandatoryWorkAsync(order, to == JobLifecycle.Completed, ct);
            if (open.Count > 0) return OperationResult<JobOrder>.Conflict($"Finish the mandatory work first: {string.Join("; ", open)}.");
        }

        var when = ctx.When(now);
        ApplyLifecycle(order, from, to, reason, ctx.UserName, when);
        await RecordAsync(order, ExecutionEventTypes.JobTransition, ctx, ct, fromState: from, toState: to, reason: reason);

        // SLA clocks: hold / block pause the job clock, completion stops it, cancellation excludes it.
        if (to is JobLifecycle.OnHold or JobLifecycle.Blocked) await _sla.PauseAsync(order.Id, when, ct);
        else if (from is JobLifecycle.OnHold or JobLifecycle.Blocked) await _sla.ResumeAsync(order.Id, when, ct);
        if (to == JobLifecycle.Completed) await _sla.StopAsync(order.Id, WipSlaTypes.JobCompletion, when, ct);
        if (to == JobLifecycle.Cancelled) await _sla.StopAsync(order.Id, WipSlaTypes.JobCompletion, when, ct, exclusionReason: $"Cancelled: {reason}");
        await SaveAsync(order, ct);

        // Screens follow the lifecycle: Progress Log gets the status change, the job's production run holds / resumes / closes.
        if (to is JobLifecycle.InProgress or JobLifecycle.OnHold or JobLifecycle.Blocked or JobLifecycle.Rework or JobLifecycle.Completed or JobLifecycle.Cancelled)
        {
            await _sync.ProgressAsync(order, ctx, $"Job {to}{(reason is null ? string.Empty : $": {reason}")}", ct);
        }

        if (to is JobLifecycle.OnHold or JobLifecycle.Blocked) await _sync.HoldRunAsync(order, hold: true, ct);
        else if (from is JobLifecycle.OnHold or JobLifecycle.Blocked) await _sync.HoldRunAsync(order, hold: false, ct);
        if (to is JobLifecycle.Completed or JobLifecycle.Cancelled) await _sync.CloseRunAsync(order, to == JobLifecycle.Cancelled, ctx, ct);

        return OperationResult<JobOrder>.Success(order);
    }

    private static void ApplyLifecycle(JobOrder order, string from, string to, string? reason, string? userName, DateTime when)
    {
        switch (to)
        {
            case JobLifecycle.OnHold or JobLifecycle.Blocked:
                if (from is not (JobLifecycle.OnHold or JobLifecycle.Blocked)) order.ResumeToStatus = from;
                order.HoldReason = reason;
                break;
            case JobLifecycle.InProgress:
                order.ActualStartDate ??= when;
                order.ActualEndDate = null;
                order.HoldReason = null;
                order.ResumeToStatus = null;
                break;
            case JobLifecycle.Rework:
                order.HoldReason = null;
                order.ResumeToStatus = null;
                break;
            case JobLifecycle.Completed:
                order.ActualStartDate ??= when;
                order.ActualEndDate = when;
                order.HoldReason = null;
                if (order.ProgressPercentage < 100) order.ProgressPercentage = 100;
                break;
            case JobLifecycle.Closed:
                order.ClosedAt = when;
                order.ClosedBy = userName;
                break;
            case JobLifecycle.Cancelled:
                order.CancellationReason = reason;
                order.HoldReason = null;
                order.ResumeToStatus = null;
                break;
            case JobLifecycle.Draft: // restored from Cancelled
                order.CancellationReason = null;
                order.ActualStartDate = null;
                order.ActualEndDate = null;
                break;
            default:
                if (from is JobLifecycle.OnHold or JobLifecycle.Blocked)
                {
                    order.HoldReason = null;
                    order.ResumeToStatus = null;
                }
                break;
        }

        order.LifecycleStatus = to;
        order.Status = JobLifecycle.ToAnalyticsStatus(to);
        order.UpdatedBy = userName;
        order.UpdatedAt = DateTime.UtcNow;
        order.StatusHistory.Add(new JobOrderStatusEntry { Status = to, ChangedBy = userName, ChangedAt = when, Notes = reason });
    }

    // ------------------------------------------------------------------ release

    /// <summary>
    /// Pins the process version and creates this order's own stage and task instances. Orders without a process
    /// (legacy templates) keep their copied template tasks and run on those.
    /// </summary>
    private async Task<OperationResult<JobOrder>> ReleaseAsync(JobOrder order, OpContext ctx, CancellationToken ct)
    {
        if (await _stages.CountAsync(_stages.Filter.Eq(x => x.JobOrderId, order.Id), ct) > 0)
        {
            return OperationResult<JobOrder>.Success(order); // already released once (e.g. after a restore)
        }

        var processId = order.ProcessMasterId;

        if (processId is null && order.TemplateId is { } templateId)
        {
            var template = await _templates.GetByIdAsync(templateId, ct);
            processId = template?.ProcessMasterId;
            order.ProgressMethod ??= ProgressMethods.Normalize(template?.ProgressMethod);
        }

        var now = DateTime.UtcNow;
        order.ReleasedAt = now;
        order.ReleasedBy = ctx.UserName;

        if (processId is null)
        {
            order.ProgressMethod ??= ProgressMethods.Tasks;
            await RecordAsync(order, ExecutionEventTypes.JobReleased, ctx, ct, remarks: "Released without a process: template tasks only.");
            await _sla.StartAsync(order, WipSlaTypes.JobCompletion, order.SlaTargetMinutes, now, ct);
            return OperationResult<JobOrder>.Success(order);
        }

        var pinned = await _processes.PinAsync(processId, order.ClientId, ctx.UserName, ct);

        if (!pinned.Ok)
        {
            return pinned.As<JobOrder>();
        }

        var version = pinned.Value!;
        order.ProcessMasterId = version.ProcessId;
        order.ProcessCode = version.ProcessCode;
        order.ProcessVersionId = version.Id;
        order.ProcessVersion = version.Version;
        order.ProgressMethod ??= ProgressMethods.WeightedStages;

        if (order.EstimatedDurationMinutes <= 0) order.EstimatedDurationMinutes = version.EstimatedDurationMinutes;

        var weights = ProcessRouting.ResolveWeights(version.Stages);
        var plannedFinish = new Dictionary<int, DateTime>();
        var origin = order.PlannedStartDate ?? now;

        DateTime PlannedStartOf(RoutedStage stage)
        {
            var prereqs = ProcessRouting.PrerequisitesOf(stage, version.Stages);
            return prereqs.Select(p => plannedFinish.TryGetValue(p, out var f) ? f : origin).DefaultIfEmpty(origin).Max();
        }

        var stageInstances = new List<JobStageInstance>();
        var taskInstances = new List<JobTaskInstance>();

        foreach (var stage in version.Stages.OrderBy(s => s.Sequence).ThenBy(s => s.StageNo))
        {
            var start = PlannedStartOf(stage);
            var end = start.AddMinutes(Math.Max(0, stage.PlannedDurationMinutes));
            plannedFinish[stage.StageNo] = end;

            var instance = new JobStageInstance
            {
                Id = A360.Repository.Repositories.MongoObjectId.Create(),
                JobOrderId = order.Id,
                JobOrderNo = order.JobOrderNo,
                ProcessVersionId = version.Id,
                StageNo = stage.StageNo,
                StageName = stage.StageName,
                StageType = stage.StageType,
                Sequence = stage.Sequence,
                Weight = Math.Round(weights.GetValueOrDefault(stage.StageNo), 4),
                DependsOn = ProcessRouting.PrerequisitesOf(stage, version.Stages).ToList(),
                WorkCenterId = stage.WorkCenterId,
                StationId = stage.StationId,
                PlannedDurationMinutes = stage.PlannedDurationMinutes,
                PlannedStart = start,
                PlannedEnd = end,
                Status = StageStatuses.Pending,
                Definition = stage,
                ClientId = order.ClientId,
                TenantId = order.TenantId,
                CreatedBy = ctx.UserName,
                CreatedAt = now
            };

            stageInstances.Add(instance);

            taskInstances.AddRange(stage.Tasks.OrderBy(t => t.Sequence).Select(task => new JobTaskInstance
            {
                JobOrderId = order.Id,
                StageInstanceId = instance.Id,
                StageNo = stage.StageNo,
                Sequence = task.Sequence,
                TaskMasterId = task.TaskMasterId,
                TaskName = task.TaskName,
                IsMandatory = task.IsMandatory,
                ExecutionMethod = task.ExecutionMethod,
                RequiresEvidence = task.RequiresEvidence,
                EstimatedDurationMinutes = task.EstimatedDurationMinutes,
                Status = StageStatuses.Pending,
                ClientId = order.ClientId,
                TenantId = order.TenantId,
                CreatedBy = ctx.UserName,
                CreatedAt = now
            }));
        }

        await _stages.InsertManyAsync(stageInstances, ct);
        await _tasks.InsertManyAsync(taskInstances, ct);

        var first = stageInstances.Where(s => s.DependsOn.Count == 0).OrderBy(s => s.Sequence).FirstOrDefault() ?? stageInstances[0];
        SetCurrentStage(order, first);
        order.EstimatedCompletion = plannedFinish.Values.DefaultIfEmpty(origin).Max();

        await RecordAsync(order, ExecutionEventTypes.JobReleased, ctx, ct,
            remarks: $"Released on {version.ProcessCode} v{version.Version}: {stageInstances.Count} stages, {taskInstances.Count} tasks.");
        await _sla.StartAsync(order, WipSlaTypes.JobCompletion, order.SlaTargetMinutes > 0 ? order.SlaTargetMinutes : version.SlaTargetMinutes, now, ct);

        return OperationResult<JobOrder>.Success(order);
    }

    // ------------------------------------------------------------------ stages

    /// <summary>Physical arrival at the stage's station / zone. Presence is NOT execution: the stage only becomes Queued.</summary>
    public async Task<OperationResult<JobStageInstance>> ArriveAtStageAsync(JobOrder order, int stageNo, OpContext ctx, CancellationToken ct)
    {
        var stage = await StageAsync(order, stageNo, ct);
        if (stage is null) return OperationResult<JobStageInstance>.NotFound($"Stage {stageNo} not found on {order.JobOrderNo}.");

        if (stage.Status is StageStatuses.Pending or StageStatuses.Rework)
        {
            stage.Status = StageStatuses.Queued;
        }

        var firstArrival = stage.ArrivedAt is null;
        stage.ArrivedAt ??= ctx.When(DateTime.UtcNow);
        stage.UpdatedAt = DateTime.UtcNow;
        await _stages.UpdateAsync(stage.Id, stage, ct);
        await RecordAsync(order, ExecutionEventTypes.StageArrived, ctx, ct, stage: stage, toState: stage.Status);

        if (firstArrival)
        {
            await _sla.StartAsync(order, WipSlaTypes.Queue, stage.Definition.MaxQueueMinutes, stage.ArrivedAt.Value, ct, stage.StageNo, stage.StationId);
            await _sla.StartAsync(order, WipSlaTypes.Dwell, stage.Definition.MaxDwellMinutes, stage.ArrivedAt.Value, ct, stage.StageNo, stage.StationId);
        }

        return OperationResult<JobStageInstance>.Success(stage);
    }

    /// <summary>
    /// Start a stage. The order must be executable (Ready to Start / In Progress / Rework; Ready to Start moves to In Progress
    /// after the permit check). Prerequisites must be done unless overridden with a reason (and approver when the stage requires it).
    /// </summary>
    public async Task<OperationResult<JobStageInstance>> StartStageAsync(
        JobOrder order, int stageNo, OpContext ctx, CancellationToken ct, string? overrideReason = null, string? approvedBy = null)
    {
        var lifecycle = LifecycleOf(order);

        if (!JobLifecycle.Executable.Contains(lifecycle))
        {
            return OperationResult<JobStageInstance>.Conflict($"Stages cannot start while the job order is {lifecycle}.");
        }

        var stages = await StagesOfAsync(order.Id, ct);
        var stage = stages.FirstOrDefault(s => s.StageNo == stageNo);
        if (stage is null) return OperationResult<JobStageInstance>.NotFound($"Stage {stageNo} not found on {order.JobOrderNo}.");

        if (stage.Status == StageStatuses.InProgress) return OperationResult<JobStageInstance>.Success(stage);

        if (StageStatuses.Done.Contains(stage.Status))
        {
            return OperationResult<JobStageInstance>.Conflict($"Stage {stage.StageName} is already {stage.Status}.");
        }

        var waiting = stage.DependsOn
            .Select(no => stages.FirstOrDefault(s => s.StageNo == no))
            .Where(s => s is not null && !StageStatuses.Done.Contains(s.Status))
            .Select(s => s!.StageName)
            .ToList();

        var isOverride = false;

        if (waiting.Count > 0 && stage.Status != StageStatuses.Rework)
        {
            if (OperationText.Clean(overrideReason) is null)
            {
                return OperationResult<JobStageInstance>.Conflict($"Stage {stage.StageName} is waiting for: {string.Join(", ", waiting)}. Give an override reason to start it anyway.");
            }

            if (stage.Definition.OverrideRequiresApproval && OperationText.Clean(approvedBy) is null)
            {
                return OperationResult<JobStageInstance>.Conflict($"Starting {stage.StageName} out of sequence needs an approver.");
            }

            isOverride = true;
        }

        var now = DateTime.UtcNow;
        var check = await _permits.CheckJobAsync(order, stage.Definition.RequiredPermitTypes, now, ct);

        if (!check.Passed)
        {
            await RecordAsync(order, ExecutionEventTypes.PermitCheck, ctx, ct, stage: stage, toState: "Failed", remarks: check.Summary);
            return OperationResult<JobStageInstance>.Conflict($"Stage cannot start: {check.Summary}");
        }

        if (lifecycle == JobLifecycle.ReadyToStart)
        {
            var started = await TransitionAsync(order, JobLifecycle.InProgress, "First stage started", ctx, ct);
            if (!started.Ok) return started.As<JobStageInstance>();
        }

        var when = ctx.When(now);
        var from = stage.Status;
        stage.Status = StageStatuses.InProgress;
        stage.ArrivedAt ??= when;
        stage.ActualStart ??= when;
        stage.AssignedTo ??= ctx.UserName;
        stage.UpdatedAt = now;
        stage.UpdatedBy = ctx.UserName;
        await _stages.UpdateAsync(stage.Id, stage, ct);

        if (isOverride)
        {
            await RecordAsync(order, ExecutionEventTypes.StageOverride, ctx, ct, stage: stage, fromState: from, toState: stage.Status,
                reason: overrideReason, remarks: approvedBy is null ? null : $"Approved by {approvedBy}");
        }

        await RecordAsync(order, ExecutionEventTypes.StageStarted, ctx, ct, stage: stage, fromState: from, toState: stage.Status);
        await _sla.StopAsync(order.Id, WipSlaTypes.Queue, when, ct, stage.StageNo);
        await _sla.StartAsync(order, WipSlaTypes.Stage, stage.Definition.SlaMinutes, when, ct, stage.StageNo, stage.StationId);

        SetCurrentStage(order, stage);
        await RecalculateAndSaveAsync(order, ctx, ct);

        return OperationResult<JobStageInstance>.Success(stage);
    }

    /// <summary>
    /// Complete a stage with a pass or a fail. Pass needs the stage's mandatory tasks (and evidence) done and respects the
    /// minimum dwell time; the route then moves to the next stage, or the order to Pending Verification at the end.
    /// Fail follows the stage's Fail Action: rework route (within the rework limit, else Blocked), Hold, or Scrap.
    /// </summary>
    public async Task<OperationResult<JobStageInstance>> CompleteStageAsync(
        JobOrder order,
        int stageNo,
        bool passed,
        OpContext ctx,
        CancellationToken ct,
        double? goodQuantity = null,
        double? rejectQuantity = null,
        string? result = null,
        string? remarks = null,
        string? overrideReason = null)
    {
        var lifecycle = LifecycleOf(order);

        if (!JobLifecycle.Executable.Contains(lifecycle) && lifecycle != JobLifecycle.PendingVerification)
        {
            return OperationResult<JobStageInstance>.Conflict($"Stages cannot complete while the job order is {lifecycle}.");
        }

        var stages = await StagesOfAsync(order.Id, ct);
        var stage = stages.FirstOrDefault(s => s.StageNo == stageNo);
        if (stage is null) return OperationResult<JobStageInstance>.NotFound($"Stage {stageNo} not found on {order.JobOrderNo}.");

        if (stage.Status != StageStatuses.InProgress)
        {
            return OperationResult<JobStageInstance>.Conflict($"Stage {stage.StageName} is {stage.Status}; start it before completing it.");
        }

        var now = DateTime.UtcNow;
        var when = ctx.When(now);

        if (passed)
        {
            var tasks = await _tasks.FindAsync(_tasks.Filter.Eq(x => x.StageInstanceId, stage.Id), cancellationToken: ct);
            var open = tasks.Where(t => t.IsMandatory && t.Status != StageStatuses.Completed).Select(t => t.TaskName).ToList();

            if (open.Count > 0)
            {
                return OperationResult<JobStageInstance>.Conflict($"Complete the mandatory tasks of {stage.StageName} first: {string.Join(", ", open)}.");
            }

            if (stage.Definition.MinDwellMinutes is { } minDwell && stage.ActualStart is { } started
                && (when - started).TotalMinutes < minDwell && OperationText.Clean(overrideReason) is null)
            {
                return OperationResult<JobStageInstance>.Conflict(
                    $"{stage.StageName} needs at least {minDwell} min; it has run {(when - started).TotalMinutes:0} min. Give an override reason to complete it early.");
            }
        }

        await _sla.StopAsync(order.Id, WipSlaTypes.Stage, when, ct, stage.StageNo);
        await _sla.StopAsync(order.Id, WipSlaTypes.Dwell, when, ct, stage.StageNo);

        stage.GoodQuantity += Math.Max(0, goodQuantity ?? 0);
        stage.RejectQuantity += Math.Max(0, rejectQuantity ?? 0);
        stage.Result = OperationText.Clean(result) ?? (passed ? "Pass" : "Fail");

        if (ProcessStageTypes.Quality.Contains(stage.StageType))
        {
            await _sync.QualityAsync(order, passed, stage.StageName, ctx, ct);
        }
        stage.Remarks = OperationText.Clean(remarks) ?? stage.Remarks;
        stage.UpdatedAt = now;
        stage.UpdatedBy = ctx.UserName;

        if (passed)
        {
            stage.Status = StageStatuses.Completed;
            stage.ActualEnd = when;
            stage.CompletionPercentage = 100;
            await _stages.UpdateAsync(stage.Id, stage, ct);
            await RecordAsync(order, ExecutionEventTypes.StageCompleted, ctx, ct, stage: stage, fromState: StageStatuses.InProgress, toState: stage.Status,
                quantity: goodQuantity, reason: overrideReason);

            var next = NextStage(stage, stages);

            if (next is not null)
            {
                SetCurrentStage(order, next);
            }
            else if (stages.All(s => StageStatuses.Done.Contains(s.Status)) && LifecycleOf(order) is JobLifecycle.InProgress or JobLifecycle.Rework)
            {
                await RecalculateAsync(order, ct);
                var verify = await TransitionAsync(order, JobLifecycle.PendingVerification, "All stages completed", ctx with { Source = EventSources.Backend }, ct);
                if (!verify.Ok) await SaveAsync(order, ct);
                return OperationResult<JobStageInstance>.Success(stage);
            }

            await RecalculateAndSaveAsync(order, ctx, ct);
            return OperationResult<JobStageInstance>.Success(stage);
        }

        // ---- failure routing
        var action = StageFailActions.Normalize(stage.Definition.FailAction) ?? StageFailActions.Hold;
        stage.ActualEnd = when;
        stage.Status = StageStatuses.Failed;

        await RecordAsync(order, ExecutionEventTypes.StageFailed, ctx, ct, stage: stage, fromState: StageStatuses.InProgress, toState: StageStatuses.Failed,
            quantity: rejectQuantity, remarks: $"Fail action: {action}");

        if (action == StageFailActions.RouteToStage && stage.Definition.NextStageOnFail is { } target)
        {
            var limit = stage.Definition.ReworkLimit ?? 1;

            if (stage.ReworkCount >= limit)
            {
                await _stages.UpdateAsync(stage.Id, stage, ct);
                await TransitionAsync(order, JobLifecycle.Blocked, $"Rework limit ({limit}) reached at {stage.StageName}", ctx with { Source = EventSources.Backend }, ct);
                return OperationResult<JobStageInstance>.Success(stage);
            }

            stage.ReworkCount++;
            await _stages.UpdateAsync(stage.Id, stage, ct);

            // The rework stage and every stage from it up to the failed one run again.
            var reworkStage = stages.FirstOrDefault(s => s.StageNo == target);

            if (reworkStage is not null)
            {
                foreach (var again in stages.Where(s => s.Sequence >= reworkStage.Sequence && s.Sequence <= stage.Sequence))
                {
                    again.Status = again.StageNo == target ? StageStatuses.Rework : StageStatuses.Pending;
                    again.CompletionPercentage = 0;
                    again.ActualEnd = null;
                    if (again.StageNo != target) again.ActualStart = null;
                    again.UpdatedAt = now;
                    await _stages.UpdateAsync(again.Id, again, ct);
                    await _tasks.UpdateManyAsync(
                        _tasks.Filter.Eq(x => x.StageInstanceId, again.Id),
                        Builders<JobTaskInstance>.Update.Set(x => x.Status, StageStatuses.Pending).Set(x => x.CompletedAt, null).Set(x => x.CompletedBy, null),
                        ct);
                }

                SetCurrentStage(order, reworkStage);
            }

            order.ReworkQuantity += Math.Max(0, rejectQuantity ?? 0);

            if (LifecycleOf(order) != JobLifecycle.Rework)
            {
                var rework = await TransitionAsync(order, JobLifecycle.Rework, $"{stage.StageName} failed; routed to {reworkStage?.StageName ?? $"stage {target}"}", ctx with { Source = EventSources.Backend }, ct);
                if (rework.Ok) { await RecalculateAndSaveAsync(order, ctx, ct); return OperationResult<JobStageInstance>.Success(stage); }
            }

            await RecalculateAndSaveAsync(order, ctx, ct);
            return OperationResult<JobStageInstance>.Success(stage);
        }

        if (action == StageFailActions.Scrap)
        {
            order.ScrapQuantity += Math.Max(0, rejectQuantity ?? 0);
            stage.Status = StageStatuses.Completed; // the stage is finished; the failed units are scrapped
            stage.CompletionPercentage = 100;
            await _stages.UpdateAsync(stage.Id, stage, ct);
            var next = NextStage(stage, stages);
            if (next is not null) SetCurrentStage(order, next);
            await RecalculateAndSaveAsync(order, ctx, ct);
            return OperationResult<JobStageInstance>.Success(stage);
        }

        await _stages.UpdateAsync(stage.Id, stage, ct);
        await TransitionAsync(order, JobLifecycle.OnHold, $"{stage.StageName} failed: {stage.Result}", ctx with { Source = EventSources.Backend }, ct);
        return OperationResult<JobStageInstance>.Success(stage);
    }

    /// <summary>The next stage on pass: an explicit NextStageOnPass, else the first pending stage whose prerequisites are all done.</summary>
    private static JobStageInstance? NextStage(JobStageInstance done, List<JobStageInstance> stages)
    {
        if (done.Definition.NextStageOnPass is { } explicitNext)
        {
            return stages.FirstOrDefault(s => s.StageNo == explicitNext && !StageStatuses.Done.Contains(s.Status));
        }

        return stages
            .Where(s => s.Status is StageStatuses.Pending or StageStatuses.Queued or StageStatuses.Rework)
            .Where(s => s.DependsOn.All(no => stages.Any(p => p.StageNo == no && StageStatuses.Done.Contains(p.Status))))
            .OrderBy(s => s.Sequence)
            .ThenBy(s => s.StageNo)
            .FirstOrDefault();
    }

    // ------------------------------------------------------------------ tasks

    public async Task<OperationResult<JobTaskInstance>> CompleteTaskAsync(
        JobOrder order, string taskInstanceId, bool completed, OpContext ctx, CancellationToken ct,
        List<string>? evidenceUrls = null, string? result = null, string? remarks = null)
    {
        var lifecycle = LifecycleOf(order);

        if (!JobLifecycle.Executable.Contains(lifecycle))
        {
            return OperationResult<JobTaskInstance>.Conflict($"Tasks cannot change while the job order is {lifecycle}.");
        }

        var task = await _tasks.GetByIdAsync(taskInstanceId, ct);

        if (task is null || task.JobOrderId != order.Id || task.IsDeleted)
        {
            return OperationResult<JobTaskInstance>.NotFound("Task not found on this job order.");
        }

        var stage = task.StageInstanceId is null ? null : await _stages.GetByIdAsync(task.StageInstanceId, ct);

        if (completed && stage is not null && stage.Status != StageStatuses.InProgress)
        {
            return OperationResult<JobTaskInstance>.Conflict($"Start stage {stage.StageName} before completing its tasks.");
        }

        var evidence = OperationText.CleanList(evidenceUrls);

        if (completed && task.RequiresEvidence && evidence.Count == 0 && task.EvidenceUrls.Count == 0)
        {
            return OperationResult<JobTaskInstance>.Invalid("EvidenceUrls", $"Task '{task.TaskName}' needs completion evidence (photo, document or reading).");
        }

        var now = DateTime.UtcNow;
        task.Status = completed ? StageStatuses.Completed : StageStatuses.Pending;
        task.CompletedAt = completed ? ctx.When(now) : null;
        task.CompletedBy = completed ? ctx.UserName : null;
        task.CompletionSource = completed ? ctx.Source : null;
        task.StartedAt ??= completed ? ctx.When(now) : null;
        task.EvidenceUrls = task.EvidenceUrls.Concat(evidence).Distinct().ToList();
        task.Result = OperationText.Clean(result) ?? task.Result;
        task.Remarks = OperationText.Clean(remarks) ?? task.Remarks;
        task.UpdatedAt = now;
        task.UpdatedBy = ctx.UserName;
        await _tasks.UpdateAsync(task.Id, task, ct);

        if (stage is not null)
        {
            var stageTasks = await _tasks.FindAsync(_tasks.Filter.Eq(x => x.StageInstanceId, stage.Id), cancellationToken: ct);
            stage.CompletionPercentage = stageTasks.Count == 0 ? stage.CompletionPercentage
                : Math.Round(99d * stageTasks.Count(t => t.Status == StageStatuses.Completed) / stageTasks.Count, 1); // 100 only when the stage completes
            await _stages.UpdateAsync(stage.Id, stage, ct);
        }

        await RecordAsync(order, completed ? ExecutionEventTypes.TaskCompleted : ExecutionEventTypes.TaskReopened, ctx, ct,
            stage: stage, taskInstanceId: task.Id, toState: task.Status, remarks: task.TaskName, evidence: evidence);

        await RecalculateAndSaveAsync(order, ctx, ct);
        return OperationResult<JobTaskInstance>.Success(task);
    }

    // ------------------------------------------------------------------ output & progress

    /// <summary>Adds produced quantities to the order (and its current stage). Reject quantity is always captured, never inferred.</summary>
    public async Task RecordQuantitiesAsync(
        JobOrder order, double good, double reject, double rework, double scrap, OpContext ctx, CancellationToken ct, int? stageNo = null)
    {
        order.GoodQuantity += Math.Max(0, good);
        order.RejectQuantity += Math.Max(0, reject);
        order.ReworkQuantity += Math.Max(0, rework);
        order.ScrapQuantity += Math.Max(0, scrap);

        if ((stageNo ?? order.CurrentStageNo) is { } no && await StageAsync(order, no, ct) is { } stage)
        {
            stage.GoodQuantity += Math.Max(0, good);
            stage.RejectQuantity += Math.Max(0, reject);
            if (order.PlannedQuantity is > 0 && stage.Status == StageStatuses.InProgress)
            {
                stage.CompletionPercentage = Math.Min(99, Math.Round(100 * stage.GoodQuantity / order.PlannedQuantity.Value, 1));
            }
            await _stages.UpdateAsync(stage.Id, stage, ct);
        }

        await RecordAsync(order, ExecutionEventTypes.OutputRecorded, ctx, ct, quantity: good,
            remarks: $"Good {good}, reject {reject}, rework {rework}, scrap {scrap}");
        await RecalculateAndSaveAsync(order, ctx, ct);
    }

    /// <summary>Manual progress: only for the Manual method, or as an audited override with a reason.</summary>
    public async Task<OperationResult<JobOrder>> SetProgressAsync(JobOrder order, double progress, string? reason, bool clearOverride, OpContext ctx, CancellationToken ct)
    {
        var method = ProgressMethods.Normalize(order.ProgressMethod) ?? ProgressMethods.Tasks;
        var before = order.ProgressPercentage;

        if (clearOverride)
        {
            order.ProgressOverride = false;
            order.ProgressOverrideReason = null;
            await RecalculateAndSaveAsync(order, ctx, ct);
            return OperationResult<JobOrder>.Success(order);
        }

        if (method != ProgressMethods.Manual && OperationText.Clean(reason) is null)
        {
            return OperationResult<JobOrder>.Invalid("Reason", $"Progress is calculated ({method}); a manual override needs a reason.");
        }

        order.ProgressPercentage = Math.Round(Math.Clamp(progress, 0, 100), 1);
        order.ProgressOverride = method != ProgressMethods.Manual;
        order.ProgressOverrideReason = order.ProgressOverride ? OperationText.Clean(reason) : null;
        order.EstimatedCompletion = EstimateCompletion(order, DateTime.UtcNow);

        await RecordAsync(order, order.ProgressOverride ? ExecutionEventTypes.ProgressOverride : ExecutionEventTypes.ProgressUpdated, ctx, ct,
            previousProgress: before, newProgress: order.ProgressPercentage, reason: reason);
        await SaveAsync(order, ct);
        await _sync.ProgressAsync(order, ctx, order.ProgressOverride ? $"Override: {OperationText.Clean(reason)}" : OperationText.Clean(reason) ?? "Manual progress", ct);

        return OperationResult<JobOrder>.Success(order);
    }

    /// <summary>Recalculates progress (unless overridden) and estimated completion, logs a change, saves.</summary>
    public async Task RecalculateAndSaveAsync(JobOrder order, OpContext ctx, CancellationToken ct)
    {
        var before = order.ProgressPercentage;
        await RecalculateAsync(order, ct);

        var changed = Math.Abs(before - order.ProgressPercentage) > 0.05;

        if (changed)
        {
            await RecordAsync(order, ExecutionEventTypes.ProgressUpdated, ctx with { Source = EventSources.Backend }, ct,
                previousProgress: before, newProgress: order.ProgressPercentage);
        }

        await SaveAsync(order, ct);

        if (changed)
        {
            await _sync.ProgressAsync(order, ctx, order.CurrentStageName is null ? null : $"{order.ProgressMethod ?? ProgressMethods.Tasks} progress at {order.CurrentStageName}", ct);
        }
    }

    public async Task RecalculateAsync(JobOrder order, CancellationToken ct)
    {
        var now = DateTime.UtcNow;

        if (!order.ProgressOverride)
        {
            var method = ProgressMethods.Normalize(order.ProgressMethod) ?? ProgressMethods.Tasks;

            switch (method)
            {
                case ProgressMethods.WeightedStages:
                    var stages = await StagesOfAsync(order.Id, ct);
                    if (stages.Count > 0)
                    {
                        var totalWeight = stages.Sum(s => s.Weight);
                        order.ProgressPercentage = totalWeight <= 0
                            ? Math.Round(100d * stages.Count(s => StageStatuses.Done.Contains(s.Status)) / stages.Count, 1)
                            : Math.Round(stages.Sum(s => s.Weight * (StageStatuses.Done.Contains(s.Status) ? 100 : s.CompletionPercentage) / 100) * 100 / totalWeight, 1);
                    }
                    break;

                case ProgressMethods.Quantity:
                    if (order.PlannedQuantity is > 0)
                    {
                        order.ProgressPercentage = Math.Round(Math.Min(100, 100 * order.GoodQuantity / order.PlannedQuantity.Value), 1);
                    }
                    break;

                case ProgressMethods.Tasks:
                    var tasks = await TasksOfAsync(order.Id, ct);
                    if (tasks.Count > 0)
                    {
                        order.ProgressPercentage = Math.Round(100d * tasks.Count(t => t.Status == StageStatuses.Completed) / tasks.Count, 1);
                    }
                    else if (order.Tasks.Count > 0)
                    {
                        order.ProgressPercentage = Math.Round(100d * order.Tasks.Count(t => t.IsCompleted) / order.Tasks.Count, 1);
                    }
                    break;
            }
        }

        order.EstimatedCompletion = EstimateCompletion(order, now);
    }

    // ------------------------------------------------------------------ helpers

    public async Task<List<string>> OpenMandatoryWorkAsync(JobOrder order, bool includeStages, CancellationToken ct)
    {
        var open = new List<string>();

        open.AddRange(order.Tasks.Where(t => t.IsMandatory && !t.IsCompleted).Select(t => $"task {t.TaskName}"));

        var tasks = await TasksOfAsync(order.Id, ct);
        open.AddRange(tasks.Where(t => t.IsMandatory && t.Status != StageStatuses.Completed).Select(t => $"task {t.TaskName} (stage {t.StageNo})"));

        if (includeStages)
        {
            var stages = await StagesOfAsync(order.Id, ct);
            open.AddRange(stages.Where(s => !StageStatuses.Done.Contains(s.Status)).Select(s => $"stage {s.StageName}"));
        }

        return open;
    }

    private Task<JobStageInstance?> StageAsync(JobOrder order, int stageNo, CancellationToken ct) =>
        _stages.FirstOrDefaultAsync(_stages.Filter.Eq(x => x.JobOrderId, order.Id) & _stages.Filter.Eq(x => x.StageNo, stageNo), cancellationToken: ct);

    private static void SetCurrentStage(JobOrder order, JobStageInstance stage)
    {
        order.CurrentStageNo = stage.StageNo;
        order.CurrentStageName = stage.StageName;
        order.StationId = stage.StationId ?? order.StationId;
        order.WorkCenterId = stage.WorkCenterId ?? order.WorkCenterId;
    }

    public async Task SaveAsync(JobOrder order, CancellationToken ct)
    {
        order.LifecycleStatus ??= LifecycleOf(order);
        order.Status = JobLifecycle.ToAnalyticsStatus(order.LifecycleStatus);
        order.UpdatedAt = DateTime.UtcNow;
        await _orders.UpdateAsync(order.Id, order, ct);
    }

    public Task RecordAsync(
        JobOrder order,
        string eventType,
        OpContext ctx,
        CancellationToken ct,
        JobStageInstance? stage = null,
        string? taskInstanceId = null,
        string? wipItemId = null,
        string? fromState = null,
        string? toState = null,
        double? previousProgress = null,
        double? newProgress = null,
        double? quantity = null,
        string? reason = null,
        string? remarks = null,
        List<string>? evidence = null,
        BsonDocument? data = null)
    {
        var now = DateTime.UtcNow;

        return _events.CreateAsync(new JobExecutionEvent
        {
            JobOrderId = order.Id,
            JobOrderNo = order.JobOrderNo,
            EventType = eventType,
            StageNo = stage?.StageNo ?? order.CurrentStageNo,
            StageName = stage?.StageName ?? order.CurrentStageName,
            TaskInstanceId = taskInstanceId,
            WipItemId = wipItemId,
            FromState = fromState,
            ToState = toState,
            PreviousProgress = previousProgress,
            NewProgress = newProgress,
            Quantity = quantity,
            Source = EventSources.Normalize(ctx.Source),
            DeviceId = ctx.DeviceId,
            DeviceEventId = ctx.DeviceEventId,
            StationId = ctx.StationId ?? stage?.StationId,
            EventTime = ctx.When(now),
            ReceivedTime = now,
            PerformedBy = ctx.UserName,
            Reason = OperationText.Clean(reason),
            Remarks = OperationText.Clean(remarks),
            EvidenceUrls = evidence ?? [],
            Data = data,
            ClientId = order.ClientId,
            TenantId = order.TenantId,
            CreatedBy = ctx.UserName,
            CreatedAt = now
        }, ct);
    }

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
}
