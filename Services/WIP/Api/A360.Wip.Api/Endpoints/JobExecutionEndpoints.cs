using A360.Domain.Entities;
using A360.Repository.Repositories;
using A360.Security;
using A360.Wip.Api.Contracts;
using A360.Wip.Api.Operations;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using A360.Wip.Repository.Repositories.Operations;
using MongoDB.Driver;

namespace A360.Wip.Api.Endpoints;

public sealed record LifecycleRequest(string? Status, string? Reason, string? ApprovedBy);

public sealed record StageActionRequest(
    string? OverrideReason,
    string? ApprovedBy,
    bool? Passed,
    double? GoodQuantity,
    double? RejectQuantity,
    string? Result,
    string? Remarks,
    DateTime? EventTime);

public sealed record TaskInstanceRequest(bool? Completed, List<string>? EvidenceUrls, string? Result, string? Remarks);

public sealed record ExecutionProgressRequest(double? ProgressPercentage, string? Reason, bool? ClearOverride);

/// <summary>Execution fields an order carries besides the dialog fields. The process can only change before release.</summary>
public sealed record JobOrderExecutionDetailsRequest(
    string? ProcessMasterId,
    string? ProgressMethod,
    string? ExecutionMode,
    string? ExternalOrderNo,
    string? ExternalSystem,
    string? ParentJobId,
    string? ProductCode,
    string? ProductName,
    string? BatchNo,
    double? PlannedQuantity,
    string? Uom,
    string? WorkCenterId,
    string? ProductionLine,
    string? Plant);

/// <summary>The shop-floor execution settings of a Process Stage (all optional; null keeps the current value, [] clears a list).</summary>
public sealed record StageExecutionRequest(
    double? Weight,
    List<string>? DependsOn,
    string? FailAction,
    string? ReworkStageNo,
    int? ReworkLimit,
    string? WorkCenterId,
    string? StationId,
    string? ExpectedEntryZoneId,
    string? ExpectedExitZoneId,
    List<string>? RequiredSkills,
    List<string>? RequiredPermitTypes,
    int? Capacity,
    int? MinDwellMinutes,
    int? MaxDwellMinutes,
    int? MaxQueueMinutes,
    bool? RequiresEvidence,
    bool? OverrideRequiresApproval,
    List<string>? StartOnEvents,
    List<string>? CompleteOnEvents);

public sealed record JobMasterExecutionSetupRequest(
    string? ProcessMasterId,
    string? SiteId,
    string? DepartmentId,
    string? ProgressMethod,
    string? CreationTrigger,
    string? ExternalTemplateRef);

/// <summary>
/// Job Order execution API: lifecycle (Draft → … → Closed with Hold / Block / Rework / Cancel), release into stage and
/// task instances, stage arrival / start / completion with routing, task completion with evidence, calculated progress,
/// execution history (the Progress Log) and lifecycle / schedule-health summary.
/// </summary>
public static class JobExecutionEndpoints
{
    public static IEndpointRouteBuilder MapJobExecutionEndpoints(this IEndpointRouteBuilder routes)
    {
        var orders = routes.MapGroup("/api/job-orders").WithTags("JobOrderExecution");

        orders.MapGet("/lifecycle-summary", LifecycleSummaryAsync).WithName("GetJobOrderLifecycleSummary");
        orders.MapGet("/lifecycle-options", () => Results.Ok(new
        {
            statuses = JobLifecycle.All,
            needsReason = JobLifecycle.NeedsReason,
            scheduleHealth = ScheduleHealth.All,
            progressMethods = ProgressMethods.All,
            stageStatuses = StageStatuses.All
        })).WithName("GetJobOrderLifecycleOptions");
        orders.MapGet("/{id}/execution", GetExecutionAsync).WithName("GetJobOrderExecution");
        orders.MapPatch("/{id}/lifecycle", TransitionAsync).WithName("TransitionJobOrder");
        orders.MapPut("/{id}/execution-details", UpdateDetailsAsync).WithName("UpdateJobOrderExecutionDetails");
        orders.MapGet("/{id}/stages", StagesAsync).WithName("GetJobOrderStages");
        orders.MapGet("/{id}/task-instances", TasksAsync).WithName("GetJobOrderTaskInstances");
        orders.MapGet("/{id}/events", EventsAsync).WithName("GetJobOrderExecutionEvents");
        orders.MapPost("/{id}/stages/{stageNo:int}/arrive", ArriveAsync).WithName("ArriveJobOrderStage");
        orders.MapPost("/{id}/stages/{stageNo:int}/start", StartAsync).WithName("StartJobOrderStage");
        orders.MapPost("/{id}/stages/{stageNo:int}/complete", CompleteAsync).WithName("CompleteJobOrderStage");
        orders.MapPatch("/{id}/task-instances/{taskId}", TaskAsync).WithName("UpdateJobOrderTaskInstance");
        orders.MapPatch("/{id}/execution-progress", ProgressAsync).WithName("SetJobOrderExecutionProgress");
        orders.MapPost("/{id}/recalculate", RecalculateAsync).WithName("RecalculateJobOrderProgress");

        routes.MapPatch("/api/process-stages/{id}/execution", StageExecutionAsync).WithTags("ProcessStages").WithName("UpdateProcessStageExecution");
        routes.MapGet("/api/process-masters/{id}/versions", VersionsAsync).WithTags("ProcessMasters").WithName("GetProcessVersions");
        routes.MapGet("/api/process-masters/{id}/routing-check", RoutingCheckAsync).WithTags("ProcessMasters").WithName("CheckProcessRouting");

        routes.MapPatch("/api/job-masters/{id}/execution-setup", SetupTemplateAsync)
            .WithTags("JobMasters")
            .WithName("UpdateJobMasterExecutionSetup");

        return routes;
    }

    // ------------------------------------------------------------------ queries

    /// <summary>Counts by lifecycle state (Total is exactly their sum) plus schedule health of the open orders.</summary>
    private static async Task<IResult> LifecycleSummaryAsync(IJobOrderRepository orders, ICurrentUserAccessor user, CancellationToken ct)
    {
        var clientId = user.GetCurrentUser()?.ClientId;
        var all = (await orders.SearchAsync(new JobOrderQuery(clientId, null, null, null, null, null, null, null, null, null), 1, int.MaxValue, ct)).Items;
        var now = DateTime.UtcNow;

        var byLifecycle = JobLifecycle.All.ToDictionary(s => s, s => all.LongCount(o => JobExecutionService.LifecycleOf(o) == s));
        var open = all.Where(o => JobExecutionService.HealthOf(o, now) != ScheduleHealth.Done).ToList();

        return Results.Ok(new
        {
            total = all.Count,
            byLifecycle,
            byAnalyticsStatus = JobOrderStatuses.All.ToDictionary(s => s, s => all.LongCount(o => JobLifecycle.ToAnalyticsStatus(JobExecutionService.LifecycleOf(o)) == s)),
            scheduleHealth = new
            {
                onTrack = open.LongCount(o => JobExecutionService.HealthOf(o, now) == ScheduleHealth.OnTrack),
                atRisk = open.LongCount(o => JobExecutionService.HealthOf(o, now) == ScheduleHealth.AtRisk),
                overdue = open.LongCount(o => JobExecutionService.HealthOf(o, now) == ScheduleHealth.Overdue)
            },
            averageProgress = open.Count == 0 ? 0 : Math.Round(open.Average(o => o.ProgressPercentage), 1)
        });
    }

    private static async Task<IResult> GetExecutionAsync(
        string id, IJobOrderRepository orders, JobExecutionService engine, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (order, error) = await LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        var stages = await engine.StagesOfAsync(order.Id, ct);
        var tasks = await engine.TasksOfAsync(order.Id, ct);

        return Results.Ok(new
        {
            order = JobOrderExecutionView.From(order, DateTime.UtcNow),
            order.JobOrderNo,
            order.JobName,
            order.ProgressPercentage,
            stages = stages.Select(s => StageView(s, tasks)),
            openMandatoryWork = await engine.OpenMandatoryWorkAsync(order, true, ct)
        });
    }

    private static async Task<IResult> StagesAsync(string id, IJobOrderRepository orders, JobExecutionService engine, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (order, error) = await LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        var tasks = await engine.TasksOfAsync(order.Id, ct);
        return Results.Ok((await engine.StagesOfAsync(order.Id, ct)).Select(s => StageView(s, tasks)));
    }

    private static async Task<IResult> TasksAsync(string id, IJobOrderRepository orders, JobExecutionService engine, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (order, error) = await LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        return Results.Ok(await engine.TasksOfAsync(order.Id, ct));
    }

    /// <summary>Execution history (newest first): the event-sourced Progress Log of the order.</summary>
    private static async Task<IResult> EventsAsync(
        string id, IJobOrderRepository orders, JobExecutionService engine, ICurrentUserAccessor user, CancellationToken ct, int limit = 200)
    {
        var (order, error) = await LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        return Results.Ok(await engine.EventsOfAsync(order.Id, Math.Clamp(limit, 1, 2000), ct));
    }

    // ------------------------------------------------------------------ commands

    private static async Task<IResult> TransitionAsync(
        string id, LifecycleRequest request, IJobOrderRepository orders, JobExecutionService engine, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (order, error) = await LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        var result = await engine.TransitionAsync(order, request.Status ?? string.Empty, request.Reason, Ctx(user), ct, OperationText.Clean(request.ApprovedBy));
        return result.ToResult(o => JobOrderResponse.FromEntity(o, DateTime.UtcNow));
    }

    private static async Task<IResult> UpdateDetailsAsync(
        string id, JobOrderExecutionDetailsRequest request, IJobOrderRepository orders, IProcessMasterRepository processes,
        JobExecutionService engine, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (order, error) = await LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        var errors = new Dictionary<string, string[]>();

        if (request.PlannedQuantity is < 0) errors["PlannedQuantity"] = ["Planned quantity cannot be negative."];
        if (!string.IsNullOrWhiteSpace(request.ProgressMethod) && ProgressMethods.Normalize(request.ProgressMethod) is null)
        {
            errors["ProgressMethod"] = [$"Progress method must be one of: {string.Join(", ", ProgressMethods.All)}."];
        }

        var processId = OperationText.Clean(request.ProcessMasterId);

        if (processId != order.ProcessMasterId && processId is not null)
        {
            if (order.ReleasedAt is not null) errors["ProcessMasterId"] = ["The process cannot change after the order is released."];
            else if (await ScopedProcessAsync(processes, processId, order.ClientId, ct) is not { } process) errors["ProcessMasterId"] = ["Process not found."];
            else { order.ProcessMasterId = process.Id; order.ProcessCode = process.ProcessCode; }
        }

        if (errors.Count > 0) return Results.ValidationProblem(errors);

        order.ProgressMethod = ProgressMethods.Normalize(request.ProgressMethod) ?? order.ProgressMethod;
        order.ExecutionMode = OperationText.Clean(request.ExecutionMode);
        order.ExternalOrderNo = OperationText.Clean(request.ExternalOrderNo);
        order.ExternalSystem = OperationText.Clean(request.ExternalSystem);
        order.ParentJobId = OperationText.Clean(request.ParentJobId);
        order.ProductCode = OperationText.Clean(request.ProductCode);
        order.ProductName = OperationText.Clean(request.ProductName);
        order.BatchNo = OperationText.Clean(request.BatchNo);
        order.PlannedQuantity = request.PlannedQuantity;
        order.Uom = OperationText.Clean(request.Uom);
        order.WorkCenterId = OperationText.Clean(request.WorkCenterId) ?? order.WorkCenterId;
        order.ProductionLine = OperationText.Clean(request.ProductionLine);
        order.Plant = OperationText.Clean(request.Plant);
        order.UpdatedBy = user.GetCurrentUser()?.UserName;

        await engine.RecalculateAndSaveAsync(order, Ctx(user), ct);
        return Results.Ok(JobOrderResponse.FromEntity(order, DateTime.UtcNow));
    }

    private static async Task<IResult> ArriveAsync(
        string id, int stageNo, IJobOrderRepository orders, JobExecutionService engine, ICurrentUserAccessor user, CancellationToken ct,
        StageActionRequest? request = null)
    {
        var (order, error) = await LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        return (await engine.ArriveAtStageAsync(order, stageNo, Ctx(user, request?.EventTime), ct)).ToResult();
    }

    private static async Task<IResult> StartAsync(
        string id, int stageNo, IJobOrderRepository orders, JobExecutionService engine, ICurrentUserAccessor user, CancellationToken ct,
        StageActionRequest? request = null)
    {
        var (order, error) = await LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        return (await engine.StartStageAsync(order, stageNo, Ctx(user, request?.EventTime), ct, request?.OverrideReason, request?.ApprovedBy)).ToResult();
    }

    private static async Task<IResult> CompleteAsync(
        string id, int stageNo, StageActionRequest request, IJobOrderRepository orders, JobExecutionService engine, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (order, error) = await LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        if (request.GoodQuantity is < 0 || request.RejectQuantity is < 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Quantity"] = ["Quantities cannot be negative."] });
        }

        var result = await engine.CompleteStageAsync(order, stageNo, request.Passed ?? true, Ctx(user, request.EventTime), ct,
            request.GoodQuantity, request.RejectQuantity, request.Result, request.Remarks, request.OverrideReason);

        // Stage quantities stay on the stage; order output is posted through Production / Output so stages are not double counted.
        return result.ToResult();
    }

    private static async Task<IResult> TaskAsync(
        string id, string taskId, TaskInstanceRequest request, IJobOrderRepository orders, JobExecutionService engine, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (order, error) = await LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        return (await engine.CompleteTaskAsync(order, taskId, request.Completed ?? true, Ctx(user), ct, request.EvidenceUrls, request.Result, request.Remarks)).ToResult();
    }

    private static async Task<IResult> ProgressAsync(
        string id, ExecutionProgressRequest request, IJobOrderRepository orders, JobExecutionService engine, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (order, error) = await LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        if (request.ClearOverride != true && request.ProgressPercentage is not (>= 0 and <= 100))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["ProgressPercentage"] = ["Progress must be between 0 and 100."] });
        }

        var result = await engine.SetProgressAsync(order, request.ProgressPercentage ?? 0, request.Reason, request.ClearOverride ?? false, Ctx(user), ct);
        return result.ToResult(o => JobOrderResponse.FromEntity(o, DateTime.UtcNow));
    }

    private static async Task<IResult> RecalculateAsync(string id, IJobOrderRepository orders, JobExecutionService engine, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (order, error) = await LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        await engine.RecalculateAndSaveAsync(order, Ctx(user), ct);
        return Results.Ok(JobOrderResponse.FromEntity(order, DateTime.UtcNow));
    }

    /// <summary>The immutable routing snapshots orders were released on (newest first), without their stage detail.</summary>
    private static async Task<IResult> VersionsAsync(string id, IProcessMasterRepository processes, ProcessVersioning versioning, ICurrentUserAccessor user, CancellationToken ct)
    {
        var process = await ScopedProcessAsync(processes, id, user.GetCurrentUser()?.ClientId, ct);
        if (process is null) return Results.NotFound();

        var store = versioning.Versions;
        var list = await store.FindAsync(store.Filter.Eq(x => x.ProcessId, process.Id), Builders<ProcessVersion>.Sort.Descending(x => x.Version), cancellationToken: ct);
        return Results.Ok(list.Select(v => new { v.Id, v.Version, v.VersionLabel, stages = v.Stages.Count, v.EstimatedDurationMinutes, v.SlaTargetMinutes, v.Notes, v.CreatedAt, v.CreatedBy }));
    }

    /// <summary>How the process's current stages would run (routes, rework, dependencies) and any routing errors, without releasing anything.</summary>
    private static async Task<IResult> RoutingCheckAsync(string id, IProcessMasterRepository processes, IProcessStageRepository stages, ICurrentUserAccessor user, CancellationToken ct)
    {
        var process = await ScopedProcessAsync(processes, id, user.GetCurrentUser()?.ClientId, ct);
        if (process is null) return Results.NotFound();

        var current = (await stages.GetByProcessAsync(process.Id, ct)).Where(s => !s.IsDeleted && JobTemplateStatuses.Normalize(s.Status) != JobTemplateStatuses.Inactive).ToList();
        var routed = ProcessVersioning.Map(current);
        var errors = ProcessRouting.Validate(routed);

        return Results.Ok(new
        {
            process.ProcessCode,
            valid = current.Count > 0 && errors.Count == 0,
            errors = current.Count == 0 ? new Dictionary<string, string[]> { ["Stages"] = ["The process has no active stages."] } : errors,
            estimatedDurationMinutes = ProcessRouting.EstimateDuration(routed),
            stages = routed.Select(r => new { r.StageNo, r.StageName, r.StageType, r.NextStageOnPass, r.FailAction, r.NextStageOnFail, r.ReworkLimit, r.DependsOn, r.Weight, tasks = r.Tasks.Count })
        });
    }

    /// <summary>Sets how a stage runs on the shop floor: weight, rework route, dependencies, station, dwell limits, permits, device triggers.</summary>
    private static async Task<IResult> StageExecutionAsync(string id, StageExecutionRequest r, IProcessStageRepository stages, ICurrentUserAccessor user, CancellationToken ct)
    {
        var me = user.GetCurrentUser();
        var stage = MongoObjectId.IsValid(id) ? await stages.GetByIdAsync(id, ct) : null;
        if (stage is null || stage.IsDeleted || (me?.ClientId is { } c && stage.ClientId is not null && stage.ClientId != c)) return Results.NotFound();

        var errors = new Dictionary<string, string[]>();
        if (r.Weight is < 0) errors["Weight"] = ["Weight cannot be negative."];
        if (!string.IsNullOrWhiteSpace(r.FailAction) && StageFailActions.Normalize(r.FailAction) is null) errors["FailAction"] = [$"Fail action must be one of: {string.Join(", ", StageFailActions.All)}."];
        if (r.ReworkLimit is < 0) errors["ReworkLimit"] = ["Rework limit cannot be negative."];
        if (r.Capacity is < 0) errors["Capacity"] = ["Capacity cannot be negative."];
        if (r.MinDwellMinutes is < 0 || r.MaxDwellMinutes is < 0 || r.MaxQueueMinutes is < 0) errors["Dwell"] = ["Dwell and queue limits cannot be negative."];
        if ((r.MinDwellMinutes ?? stage.MinDwellMinutes) is { } lo && (r.MaxDwellMinutes ?? stage.MaxDwellMinutes) is { } hi && hi < lo) errors["MaxDwellMinutes"] = ["Max dwell cannot be below min dwell."];

        var siblings = (await stages.GetByProcessAsync(stage.ProcessMasterId, ct)).Where(s => !s.IsDeleted).ToList();
        bool Known(string code) => siblings.Any(s => string.Equals(s.StageNo, code.Trim(), StringComparison.OrdinalIgnoreCase));

        if (OperationText.Clean(r.ReworkStageNo) is { } rework && !Known(rework)) errors["ReworkStageNo"] = [$"{rework} is not a stage of this process."];
        if (r.DependsOn?.FirstOrDefault(d => !string.IsNullOrWhiteSpace(d) && !Known(d)) is { } bad) errors["DependsOn"] = [$"{bad} is not a stage of this process."];
        if (r.DependsOn?.Any(d => string.Equals(d?.Trim(), stage.StageNo, StringComparison.OrdinalIgnoreCase)) == true) errors["DependsOn"] = ["A stage cannot depend on itself."];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        static List<string> Clean(List<string> list) => list.Select(x => x?.Trim()).Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        stage.Weight = r.Weight ?? stage.Weight;
        if (r.DependsOn is not null) stage.DependsOn = Clean(r.DependsOn).Select(d => siblings.First(s => string.Equals(s.StageNo, d, StringComparison.OrdinalIgnoreCase)).StageNo).ToList();
        if (r.FailAction is not null) stage.FailAction = StageFailActions.Normalize(r.FailAction);
        if (r.ReworkStageNo is not null) stage.ReworkStageNo = OperationText.Clean(r.ReworkStageNo) is { } rw ? siblings.First(s => string.Equals(s.StageNo, rw, StringComparison.OrdinalIgnoreCase)).StageNo : null;
        stage.ReworkLimit = r.ReworkLimit ?? stage.ReworkLimit;
        if (r.WorkCenterId is not null) stage.WorkCenterId = OperationText.Clean(r.WorkCenterId);
        if (r.StationId is not null) stage.StationId = OperationText.Clean(r.StationId);
        if (r.ExpectedEntryZoneId is not null) stage.ExpectedEntryZoneId = OperationText.Clean(r.ExpectedEntryZoneId);
        if (r.ExpectedExitZoneId is not null) stage.ExpectedExitZoneId = OperationText.Clean(r.ExpectedExitZoneId);
        if (r.RequiredSkills is not null) stage.RequiredSkills = Clean(r.RequiredSkills);
        if (r.RequiredPermitTypes is not null) stage.RequiredPermitTypes = Clean(r.RequiredPermitTypes);
        stage.Capacity = r.Capacity ?? stage.Capacity;
        stage.MinDwellMinutes = r.MinDwellMinutes ?? stage.MinDwellMinutes;
        stage.MaxDwellMinutes = r.MaxDwellMinutes ?? stage.MaxDwellMinutes;
        stage.MaxQueueMinutes = r.MaxQueueMinutes ?? stage.MaxQueueMinutes;
        stage.RequiresEvidence = r.RequiresEvidence ?? stage.RequiresEvidence;
        stage.OverrideRequiresApproval = r.OverrideRequiresApproval ?? stage.OverrideRequiresApproval;
        if (r.StartOnEvents is not null) stage.StartOnEvents = Clean(r.StartOnEvents);
        if (r.CompleteOnEvents is not null) stage.CompleteOnEvents = Clean(r.CompleteOnEvents);
        stage.UpdatedBy = me?.UserName;
        stage.UpdatedAt = DateTime.UtcNow;
        await stages.UpdateAsync(stage.Id, stage, ct);

        return Results.Ok(new
        {
            stage.Id, stage.StageNo, stage.StageName, stage.Weight, stage.DependsOn, stage.FailAction, stage.ReworkStageNo, stage.ReworkLimit,
            stage.WorkCenterId, stage.StationId, stage.ExpectedEntryZoneId, stage.ExpectedExitZoneId, stage.RequiredSkills, stage.RequiredPermitTypes,
            stage.Capacity, stage.MinDwellMinutes, stage.MaxDwellMinutes, stage.MaxQueueMinutes, stage.RequiresEvidence, stage.OverrideRequiresApproval,
            stage.StartOnEvents, stage.CompleteOnEvents
        });
    }

    private static async Task<ProcessMaster?> ScopedProcessAsync(IProcessMasterRepository processes, string id, string? clientId, CancellationToken ct)
    {
        var process = MongoObjectId.IsValid(id) ? await processes.GetByIdAsync(id, ct) : null;
        return process is null || process.IsDeleted || (clientId is not null && process.ClientId is not null && process.ClientId != clientId) ? null : process;
    }

    private static async Task<IResult> SetupTemplateAsync(
        string id, JobMasterExecutionSetupRequest request, IJobMasterRepository templates, IProcessMasterRepository processes,
        ICurrentUserAccessor user, CancellationToken ct)
    {
        var me = user.GetCurrentUser();
        var template = MongoObjectId.IsValid(id) ? await templates.GetByIdAsync(id, ct) : null;

        if (template is null || template.IsDeleted || (me?.ClientId is { } c && template.ClientId != c))
        {
            return Results.NotFound();
        }

        var errors = new Dictionary<string, string[]>();

        if (!string.IsNullOrWhiteSpace(request.ProgressMethod) && ProgressMethods.Normalize(request.ProgressMethod) is null)
            errors["ProgressMethod"] = [$"Progress method must be one of: {string.Join(", ", ProgressMethods.All)}."];
        if (!string.IsNullOrWhiteSpace(request.CreationTrigger) && JobCreationTriggers.Normalize(request.CreationTrigger) is null)
            errors["CreationTrigger"] = [$"Creation trigger must be one of: {string.Join(", ", JobCreationTriggers.All)}."];

        ProcessMaster? process = null;

        if (OperationText.Clean(request.ProcessMasterId) is { } pid)
        {
            process = await ScopedProcessAsync(processes, pid, template.ClientId, ct);
            if (process is null) errors["ProcessMasterId"] = ["Process not found."];
            else if (JobTemplateStatuses.Normalize(process.Status) == JobTemplateStatuses.Inactive) errors["ProcessMasterId"] = [$"Process {process.ProcessCode} is Inactive."];
        }

        if (errors.Count > 0) return Results.ValidationProblem(errors);

        template.ProcessMasterId = process?.Id;
        template.ProcessCode = process?.ProcessCode;
        template.SiteId = OperationText.Clean(request.SiteId);
        template.DepartmentId = OperationText.Clean(request.DepartmentId);
        template.ProgressMethod = ProgressMethods.Normalize(request.ProgressMethod) ?? (process is null ? ProgressMethods.Tasks : ProgressMethods.WeightedStages);
        template.CreationTrigger = JobCreationTriggers.Normalize(request.CreationTrigger) ?? JobCreationTriggers.Manual;
        template.ExternalTemplateRef = OperationText.Clean(request.ExternalTemplateRef);

        if (process is not null && process.EstimatedDurationMinutes > 0 && template.EstimatedDurationMinutes <= 0)
        {
            template.EstimatedDurationMinutes = process.EstimatedDurationMinutes;
        }

        template.UpdatedBy = me?.UserName;
        template.UpdatedAt = DateTime.UtcNow;
        await templates.UpdateAsync(template.Id, template, ct);

        return Results.Ok(new
        {
            template.Id,
            template.TemplateCode,
            template.ProcessMasterId,
            template.ProcessCode,
            template.SiteId,
            template.DepartmentId,
            template.ProgressMethod,
            template.CreationTrigger,
            template.ExternalTemplateRef,
            template.EstimatedDurationMinutes
        });
    }

    // ------------------------------------------------------------------ helpers

    internal static object StageView(JobStageInstance s, IReadOnlyList<JobTaskInstance> tasks) => new
    {
        s.Id,
        s.StageNo,
        s.StageName,
        s.StageType,
        s.Sequence,
        s.Status,
        s.Weight,
        s.CompletionPercentage,
        s.DependsOn,
        s.WorkCenterId,
        s.StationId,
        s.PlannedStart,
        s.PlannedEnd,
        s.ArrivedAt,
        s.ActualStart,
        s.ActualEnd,
        s.AssignedTo,
        s.GoodQuantity,
        s.RejectQuantity,
        s.ReworkCount,
        s.Result,
        s.Remarks,
        dwellMinutes = s.ArrivedAt is { } arrived ? Math.Round(((s.ActualEnd ?? DateTime.UtcNow) - arrived).TotalMinutes, 1) : (double?)null,
        maxDwellMinutes = s.Definition.MaxDwellMinutes,
        failAction = s.Definition.FailAction,
        nextStageOnPass = s.Definition.NextStageOnPass,
        nextStageOnFail = s.Definition.NextStageOnFail,
        tasks = tasks.Where(t => t.StageInstanceId == s.Id)
    };

    internal static OpContext Ctx(ICurrentUserAccessor user, DateTime? eventTime = null) =>
        new(user.GetCurrentUser()?.UserName, EventSources.Frontend, EventTime: eventTime);

    internal static async Task<(JobOrder? Order, IResult? Error)> LoadAsync(string id, IJobOrderRepository orders, ICurrentUserAccessor user, CancellationToken ct)
    {
        if (!MongoObjectId.IsValid(id)) return (null, Results.BadRequest(new { message = "Invalid job order id." }));

        var order = await orders.GetByIdAsync(id, ct);
        var clientId = user.GetCurrentUser()?.ClientId;

        if (order is null || order.IsDeleted || (!string.IsNullOrWhiteSpace(clientId) && order.ClientId != clientId))
        {
            return (null, Results.NotFound());
        }

        return (order, null);
    }
}
