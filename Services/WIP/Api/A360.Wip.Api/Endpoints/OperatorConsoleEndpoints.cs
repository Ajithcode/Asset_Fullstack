using A360.Security;
using A360.Wip.Api.Contracts;
using A360.Wip.Api.Operations;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using A360.Wip.Repository.Repositories.Operations;
using MongoDB.Driver;

namespace A360.Wip.Api.Endpoints;

public sealed record ConsoleScanRequest(string? Identifier, string? CarrierId, int? StageNo, string? StationId, bool? RegisterIfMissing, string? ItemCode, string? LinkMethod);

public sealed record ConsoleIssueRequest(
    string? Title, string? IssueType, string? Description, string? Severity, double? EstimatedDelayMinutes, bool? StopsWork,
    string? MaterialShortageItem, double? AffectedQuantity, List<string>? EvidenceUrls, int? StageNo);

public sealed record ConsoleHoldRequest(string? Reason, bool? Block);

/// <summary>
/// Job Execution / Operator Console (/api/operator-console): everything a shop-floor operator does for one job at one
/// station, in one place – start, scan, tasks, output, material, issues, hold, complete. Every action goes through
/// the execution engine, so lifecycle, permit, routing and evidence rules are identical to the back office.
/// </summary>
public static class OperatorConsoleEndpoints
{
    public static RouteGroupBuilder MapOperatorConsoleEndpoints(this IEndpointRouteBuilder routes)
    {
        var console = routes.MapGroup("/api/operator-console").WithTags("OperatorConsole");

        console.MapGet("/stations/{stationId}/jobs", StationJobsAsync).WithName("GetConsoleStationJobs");
        console.MapGet("/jobs/{id}", JobAsync).WithName("GetConsoleJob");
        console.MapPost("/jobs/{id}/scan", ScanAsync).WithName("ConsoleScanItem");
        console.MapPost("/jobs/{id}/stages/{stageNo:int}/start", StartAsync).WithName("ConsoleStartStage");
        console.MapPost("/jobs/{id}/stages/{stageNo:int}/complete", CompleteAsync).WithName("ConsoleCompleteStage");
        console.MapPost("/jobs/{id}/tasks/{taskId}/complete", TaskAsync).WithName("ConsoleCompleteTask");
        console.MapPost("/jobs/{id}/output", OutputAsync).WithName("ConsoleRecordOutput");
        console.MapPost("/jobs/{id}/consume", ConsumeAsync).WithName("ConsoleConsumeMaterial");
        console.MapPost("/jobs/{id}/issues", IssueAsync).WithName("ConsoleReportIssue");
        console.MapPost("/jobs/{id}/hold", HoldAsync).WithName("ConsoleHoldJob");
        console.MapPost("/jobs/{id}/resume", ResumeAsync).WithName("ConsoleResumeJob");
        console.MapGet("/options", Options).WithName("GetConsoleOptions");
        console.MapGet("/stations/{stationId}/events", StationEventsAsync).WithName("GetConsoleStationEvents");
        console.MapGet("/jobs/{id}/materials", MaterialsAsync).WithName("GetConsoleJobMaterials");

        return console;
    }

    /// <summary>Open stages at a station, with their job, so the operator picks what to work on.</summary>
    private static async Task<IResult> StationJobsAsync(
        string stationId, IWipStore<JobStageInstance> stages, IJobOrderRepository orders, IWipStore<WipItem> items, ICurrentUserAccessor user, CancellationToken ct)
    {
        var clientId = user.GetCurrentUser()?.ClientId;
        var open = await stages.FindAsync(stages.Scope(clientId) & stages.Filter.Eq(x => x.StationId, stationId)
            & stages.Filter.In(x => x.Status, [StageStatuses.Pending, StageStatuses.Queued, StageStatuses.InProgress, StageStatuses.Rework, StageStatuses.OnHold]),
            Builders<JobStageInstance>.Sort.Ascending(x => x.PlannedStart), cancellationToken: ct);

        var rows = new List<object>();
        var now = DateTime.UtcNow;

        foreach (var stage in open)
        {
            var order = await orders.GetByIdAsync(stage.JobOrderId, ct);
            if (order is null || order.IsDeleted) continue;

            var lifecycle = JobExecutionService.LifecycleOf(order);
            if (JobLifecycle.Terminal.Contains(lifecycle) || lifecycle is JobLifecycle.Draft or JobLifecycle.PendingApproval) continue;

            var here = await items.CountAsync(items.Scope(clientId) & items.Filter.Eq(x => x.JobOrderId, order.Id)
                & items.Filter.Eq(x => x.CurrentStationId, stationId) & items.Filter.In(x => x.WipStatus, WipItemStatuses.Active), ct);

            rows.Add(new
            {
                jobOrderId = order.Id,
                order.JobOrderNo,
                order.JobName,
                order.Priority,
                lifecycle,
                health = JobExecutionService.HealthOf(order, now),
                stage.StageNo,
                stage.StageName,
                stageStatus = stage.Status,
                stage.PlannedStart,
                stage.ArrivedAt,
                waitingMinutes = stage.ArrivedAt is { } a && stage.ActualStart is null ? Math.Round((now - a).TotalMinutes, 1) : (double?)null,
                itemsAtStation = here,
                order.PlannedQuantity,
                order.GoodQuantity
            });
        }

        return Results.Ok(new { stationId, jobs = rows });
    }

    private static async Task<IResult> JobAsync(
        string id, IJobOrderRepository orders, JobExecutionService engine, IWipStore<WipItem> items, ICurrentUserAccessor user, CancellationToken ct,
        string? stationId = null)
    {
        var (order, error) = await JobExecutionEndpoints.LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        var stages = await engine.StagesOfAsync(order.Id, ct);
        var tasks = await engine.TasksOfAsync(order.Id, ct);
        var current = stages.FirstOrDefault(s => s.StageNo == order.CurrentStageNo)
            ?? stages.FirstOrDefault(s => s.Status == StageStatuses.InProgress);
        var itemFilter = items.Scope(order.ClientId) & items.Filter.Eq(x => x.JobOrderId, order.Id);
        if (!string.IsNullOrWhiteSpace(stationId)) itemFilter &= items.Filter.Eq(x => x.CurrentStationId, stationId);

        var lifecycle = JobExecutionService.LifecycleOf(order);
        var now = DateTime.UtcNow;

        return Results.Ok(new
        {
            jobOrderId = order.Id,
            order.JobOrderNo,
            order.JobName,
            order.ProductCode,
            order.ProductName,
            order.BatchNo,
            lifecycle,
            nextStatuses = JobLifecycle.NextStates(lifecycle, order.ResumeToStatus),
            health = JobExecutionService.HealthOf(order, now),
            order.ProgressPercentage,
            quantities = new { planned = order.PlannedQuantity, good = order.GoodQuantity, rejected = order.RejectQuantity, rework = order.ReworkQuantity, scrap = order.ScrapQuantity, order.Uom },
            currentStage = current is null ? null : JobExecutionEndpoints.StageView(current, tasks),
            stages = stages.Select(s => new { s.StageNo, s.StageName, s.Status, s.CompletionPercentage, s.StationId }),
            legacyTasks = stages.Count == 0 ? order.Tasks : null,
            instructions = order.Description,
            items = (await items.FindAsync(itemFilter, Builders<WipItem>.Sort.Ascending(x => x.WipItemNo), limit: 500, cancellationToken: ct)).Select(i => WipItemEndpoints.View(i, now)),
            actions = new
            {
                canStart = current is not null && current.Status is StageStatuses.Pending or StageStatuses.Queued or StageStatuses.Rework
                    && JobLifecycle.Executable.Contains(lifecycle),
                canComplete = current?.Status == StageStatuses.InProgress,
                canRecord = JobLifecycle.Executable.Contains(lifecycle) || lifecycle == JobLifecycle.PendingVerification,
                canHold = JobLifecycle.CanMove(lifecycle, JobLifecycle.OnHold),
                canResume = lifecycle is JobLifecycle.OnHold or JobLifecycle.Blocked
            }
        });
    }

    /// <summary>
    /// Scan an item (serial / barcode / EPC) at the console: validates it belongs to this job, optionally registers it,
    /// links it to a carrier, and places it at the stage. Flags a routing exception when it is at the wrong station.
    /// </summary>
    private static async Task<IResult> ScanAsync(
        string id, ConsoleScanRequest request, IJobOrderRepository orders, JobExecutionService engine, WipTrackingService tracking,
        ICurrentUserAccessor user, CancellationToken ct)
    {
        if (OperationText.Clean(request.Identifier) is not { } identifier)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Identifier"] = ["Scan or type an identifier."] });
        }

        var (order, error) = await JobExecutionEndpoints.LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        var ctx = JobExecutionEndpoints.Ctx(user) with { StationId = OperationText.Clean(request.StationId) };
        var item = await tracking.ResolveAsync(order.ClientId, identifier, ct);
        var registered = false;

        if (item is null)
        {
            if (request.RegisterIfMissing != true)
            {
                return Results.NotFound(new { message = $"'{identifier}' is not a registered WIP item. Register it or scan again with registerIfMissing." });
            }

            item = await tracking.RegisterAsync(new WipItem
            {
                SerialNo = identifier,
                Barcode = identifier,
                ItemCode = OperationText.Clean(request.ItemCode) ?? order.ProductCode,
                BatchNo = order.BatchNo,
                JobOrderId = order.Id,
                JobOrderNo = order.JobOrderNo,
                CurrentProcessCode = order.ProcessCode,
                Priority = order.Priority,
                ClientId = order.ClientId,
                TenantId = order.TenantId
            }, ctx with { Source = EventSources.FieldDevice }, ct);
            registered = true;
        }

        if (item.JobOrderId is not null && item.JobOrderId != order.Id)
        {
            return Results.Conflict(new { message = $"{WipTrackingService.Label(item)} belongs to {item.JobOrderNo}, not {order.JobOrderNo}." });
        }

        item.JobOrderId = order.Id;
        item.JobOrderNo = order.JobOrderNo;

        var warnings = new List<string>();
        WipCarrierLink? link = null;

        if (OperationText.Clean(request.CarrierId) is { } carrier)
        {
            var linked = await tracking.LinkAsync(item, carrier, order.Id, order.JobOrderNo, request.LinkMethod ?? "Barcode", null, ctx, ct);
            if (!linked.Ok) return linked.ToResult();
            link = linked.Value;
        }

        var stages = await engine.StagesOfAsync(order.Id, ct);
        var stage = stages.FirstOrDefault(s => s.StageNo == (request.StageNo ?? order.CurrentStageNo));

        if (stage is not null)
        {
            if (ctx.StationId is { } at && stage.StationId is { } expected && !string.Equals(at, expected, StringComparison.OrdinalIgnoreCase))
            {
                warnings.Add($"Item scanned at {at} but stage {stage.StageName} runs at {expected}.");
                await engine.RecordAsync(order, ExecutionEventTypes.RoutingException, ctx, ct, stage: stage, wipItemId: item.Id,
                    remarks: $"{WipTrackingService.Label(item)} scanned at {at}; expected {expected}");
            }

            var nextStage = stages.Where(s => s.Sequence > stage.Sequence).OrderBy(s => s.Sequence).FirstOrDefault();
            await tracking.MoveItemToStageAsync(item, order, stage, nextStage?.StationId, ctx, ct);
        }
        else
        {
            await tracking.SaveItemAsync(item, ctx, ct);
        }

        await engine.RecordAsync(order, ExecutionEventTypes.ItemScanned, ctx, ct, stage: stage, wipItemId: item.Id, remarks: identifier);

        return Results.Ok(new { registered, item = WipItemEndpoints.View(item, DateTime.UtcNow), link, warnings });
    }

    private static async Task<IResult> StartAsync(
        string id, int stageNo, IJobOrderRepository orders, JobExecutionService engine, ICurrentUserAccessor user, CancellationToken ct, StageActionRequest? request = null)
    {
        var (order, error) = await JobExecutionEndpoints.LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        return (await engine.StartStageAsync(order, stageNo, JobExecutionEndpoints.Ctx(user, request?.EventTime), ct, request?.OverrideReason, request?.ApprovedBy)).ToResult();
    }

    private static async Task<IResult> CompleteAsync(
        string id, int stageNo, StageActionRequest request, IJobOrderRepository orders, JobExecutionService engine, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (order, error) = await JobExecutionEndpoints.LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        return (await engine.CompleteStageAsync(order, stageNo, request.Passed ?? true, JobExecutionEndpoints.Ctx(user, request.EventTime), ct,
            request.GoodQuantity, request.RejectQuantity, request.Result, request.Remarks, request.OverrideReason)).ToResult();
    }

    private static async Task<IResult> TaskAsync(
        string id, string taskId, IJobOrderRepository orders, JobExecutionService engine, ICurrentUserAccessor user, CancellationToken ct, TaskInstanceRequest? request = null)
    {
        var (order, error) = await JobExecutionEndpoints.LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        return (await engine.CompleteTaskAsync(order, taskId, request?.Completed ?? true, JobExecutionEndpoints.Ctx(user), ct,
            request?.EvidenceUrls, request?.Result, request?.Remarks)).ToResult();
    }

    private static async Task<IResult> OutputAsync(
        string id, RecordOutputCommand request, IJobOrderRepository orders, ProductionService production, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (order, error) = await JobExecutionEndpoints.LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        return (await production.RecordAsync(order, request, JobExecutionEndpoints.Ctx(user), ct)).ToResult();
    }

    private static async Task<IResult> ConsumeAsync(
        string id, ConsumeMaterialCommand request, IJobOrderRepository orders, MaterialService materials, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (order, error) = await JobExecutionEndpoints.LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        return (await materials.ConsumeAsync(order, request, JobExecutionEndpoints.Ctx(user), ct)).ToResult();
    }

    /// <summary>Report an issue; when it stops work the job goes On Hold and a delay interval starts.</summary>
    private static async Task<IResult> IssueAsync(
        string id, ConsoleIssueRequest request, IJobOrderRepository orders, IssueService issues, JobExecutionService engine, ICurrentUserAccessor user, CancellationToken ct)
    {
        if (OperationText.Clean(request.Title) is not { } title)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Title"] = ["Describe the issue."] });
        }

        var (order, error) = await JobExecutionEndpoints.LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        var ctx = JobExecutionEndpoints.Ctx(user);
        var stops = request.StopsWork == true;
        var (issue, _) = await issues.RaiseAsync(order, order.ClientId, order.TenantId, new RaiseIssueCommand(
            title, WipIssueTypeOf(request.IssueType), request.Description, request.Severity, null, "Operator", null, request.StageNo, order.StationId, null, null,
            request.EstimatedDelayMinutes, stops, null, request.MaterialShortageItem, request.AffectedQuantity, request.EvidenceUrls, null, null), ctx, ct);

        if (stops && JobLifecycle.CanMove(JobExecutionService.LifecycleOf(order), JobLifecycle.OnHold))
        {
            await engine.TransitionAsync(order, JobLifecycle.OnHold, $"{issue.IssueId}: {title}", ctx, ct);
        }

        return Results.Ok(issue);
    }

    // ------------------------------------------------------------------ screen lists, station feed, issued materials

    public static readonly string[] RejectReasons = ["Solder bridge", "Missing component", "Wrong polarity", "Lifted pad", "Visual damage"];
    public static readonly string[] IssueTypes = ["Material shortage", "Machine breakdown", "Quality problem", "Tooling issue", "Safety concern"];
    public static readonly string[] HoldReasons = ["Material shortage", "Machine fault", "Quality hold", "Awaiting instructions", "Break / shift change"];
    public static readonly string[] Severities = ["Low", "Medium", "High", "Critical"];

    /// <summary>Console issue type → Issues &amp; Delays type (/api/wip-issues). Unknown text is kept as typed.</summary>
    public static string? WipIssueTypeOf(string? consoleType)
    {
        if (OperationText.Clean(consoleType) is not { } t) return null;
        if (IssueDelayEndpoints.Types.FirstOrDefault(x => string.Equals(x, t, StringComparison.OrdinalIgnoreCase)) is { } exact) return exact;
        var k = t.ToLowerInvariant();
        return k switch
        {
            _ when k.Contains("material") => "Material Issue",
            _ when k.Contains("machine") || k.Contains("tool") || k.Contains("equipment") => "Equipment Issue",
            _ when k.Contains("quality") => "Quality Issue",
            _ when k.Contains("safety") || k.Contains("infrastructure") => "Infrastructure Issue",
            _ when k.Contains("resource") || k.Contains("operator") || k.Contains("labour") || k.Contains("labor") => "Resource Issue",
            _ => t
        };
    }

    private static IResult Options() => Results.Ok(new
    {
        rejectReasons = RejectReasons,
        issueTypes = IssueTypes.Select(t => new { value = t, label = t, wipIssueType = WipIssueTypeOf(t) }),
        holdReasons = HoldReasons,
        severities = Severities
    });

    /// <summary>The station's latest execution events, newest first, as one-line text for the console feed.</summary>
    private static async Task<IResult> StationEventsAsync(
        string stationId, IWipStore<JobExecutionEvent> events, ICurrentUserAccessor user, CancellationToken ct, int limit = 10)
    {
        limit = limit is < 1 or > 200 ? 10 : limit;
        var list = await events.FindAsync(events.Scope(user.GetCurrentUser()?.ClientId) & events.Filter.Eq(x => x.StationId, stationId.Trim()),
            Builders<JobExecutionEvent>.Sort.Descending(x => x.EventTime), 0, limit, ct);

        return Results.Ok(list.Select(e => new
        {
            time = e.EventTime,
            text = EventText(e),
            eventType = e.EventType,
            source = e.PerformedBy is null ? e.Source : $"{e.PerformedBy} · {e.Source}",
            stationId = e.StationId,
            jobOrderNo = e.JobOrderNo,
            stageNo = e.StageNo
        }));
    }

    private static string EventText(JobExecutionEvent e)
    {
        var what = System.Text.RegularExpressions.Regex.Replace(e.EventType, "(?<=[a-z])(?=[A-Z])", " ");
        var parts = new List<string> { OperationText.Clean(e.Remarks) ?? what };
        if (e.StageName is { } stage && OperationText.Clean(e.Remarks) is null) parts.Add(stage);
        if (e.FromState is not null && e.ToState is not null && OperationText.Clean(e.Remarks) is null) parts.Add($"{e.FromState} → {e.ToState}");
        if (e.JobOrderNo is { } no) parts.Add(no);
        return string.Join(" · ", parts);
    }

    /// <summary>Materials issued to the job (BOM lines with their issued batch), and how much has been consumed.</summary>
    private static async Task<IResult> MaterialsAsync(
        string id, IJobOrderRepository orders, IWipStore<JobBomLine> bom, IWipStore<MaterialConsumption> consumptions, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (order, error) = await JobExecutionEndpoints.LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        var lines = await bom.FindAsync(bom.Scope(order.ClientId) & bom.Filter.Eq(x => x.JobOrderId, order.Id),
            Builders<JobBomLine>.Sort.Ascending(x => x.Sequence), cancellationToken: ct);
        var posted = await consumptions.FindAsync(consumptions.Scope(order.ClientId) & consumptions.Filter.Eq(x => x.JobId, order.Id)
            & consumptions.Filter.Eq(x => x.Status, MaterialConsumptionStatuses.Posted), cancellationToken: ct);
        double Used(string? code) => posted.SelectMany(r => r.Lines)
            .Where(l => code is not null && string.Equals(l.MaterialCode, code, StringComparison.OrdinalIgnoreCase)).Sum(l => l.Quantity);

        if (lines.Count > 0)
        {
            return Results.Ok(lines.Select(l => new
            {
                code = l.MaterialCode,
                name = l.Description ?? l.MaterialCode,
                batch = l.IssuedBatches.LastOrDefault(b => b.BatchNo is not null && b.Quantity - b.Consumed > 1e-9)?.BatchNo
                    ?? l.IssuedBatches.LastOrDefault(b => b.BatchNo is not null)?.BatchNo,
                batches = l.IssuedBatches.Where(b => b.BatchNo is not null)
                    .Select(b => new { batchNo = b.BatchNo, qty = b.Quantity, consumed = b.Consumed, b.RequestNo, b.IssuedAt }),
                uom = l.Uom,
                issued = l.Issued,
                consumed = Math.Max(l.Consumed, Used(l.MaterialCode))
            }));
        }

        // No BOM on the job yet: the order's planned materials, nothing issued.
        return Results.Ok(order.Materials.Select(m => new
        {
            code = m.MaterialCode,
            name = m.MaterialName ?? m.MaterialCode,
            batch = (string?)null,
            batches = Array.Empty<object>(),
            uom = m.Unit,
            issued = 0d,
            consumed = Used(m.MaterialCode)
        }));
    }

    private static async Task<IResult> HoldAsync(
        string id, ConsoleHoldRequest request, IJobOrderRepository orders, JobExecutionService engine, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (order, error) = await JobExecutionEndpoints.LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        var result = await engine.TransitionAsync(order, request.Block == true ? JobLifecycle.Blocked : JobLifecycle.OnHold, request.Reason, JobExecutionEndpoints.Ctx(user), ct);
        return result.ToResult(o => JobOrderExecutionView.From(o, DateTime.UtcNow));
    }

    private static async Task<IResult> ResumeAsync(string id, IJobOrderRepository orders, JobExecutionService engine, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (order, error) = await JobExecutionEndpoints.LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        var target = order.ResumeToStatus ?? JobLifecycle.InProgress;
        var result = await engine.TransitionAsync(order, target, "Resumed", JobExecutionEndpoints.Ctx(user), ct);
        return result.ToResult(o => JobOrderExecutionView.From(o, DateTime.UtcNow));
    }
}
