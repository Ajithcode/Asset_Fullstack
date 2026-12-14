using A360.Security;
using A360.Wip.Api.Operations;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using A360.Wip.Repository.Repositories.Operations;
using MongoDB.Driver;

namespace A360.Wip.Api.Endpoints;

public sealed record ManualTraceRequest(
    string? Item, string? JobOrderId, string? Dimension, string? EventType, string? Reason, int? StageNo, string? StationId, string? LocationId,
    List<string>? InputBatches, string? BatchNo, double? Quantity, string? Result, DateTime? EventTime, string? Remarks);

public sealed record SplitRequest(string? Item, List<SplitChild>? Children, string? Reason);

public sealed record SplitChild(string? SerialNo, string? BatchNo, double? Quantity, string? Barcode);

public sealed record MergeRequest(List<string>? Items, string? SerialNo, string? BatchNo, string? Barcode, string? Reason);


/// <summary>
/// Phase 5 – Traceability (/api/traceability: item history across location / process / material / quality, backward and
/// forward genealogy, completeness with explicit denominators, authorized manual corrections, split / merge) and
/// Permits &amp; Compliance control (/api/wip-permits: job checks, compliance summary, expiry).
/// </summary>
public static class WipTraceEndpoints
{
    public static IEndpointRouteBuilder MapWipTraceEndpoints(this IEndpointRouteBuilder routes)
    {
        var trace = routes.MapGroup("/api/traceability").WithTags("Traceability");
        trace.MapGet("/items/{identifier}", ItemAsync).WithName("TraceWipItem");
        trace.MapGet("/jobs/{id}", JobAsync).WithName("TraceJobOrder");
        trace.MapGet("/backward", BackwardAsync).WithName("TraceBackward");
        trace.MapGet("/forward", ForwardAsync).WithName("TraceForward");
        trace.MapGet("/completeness", CompletenessAsync).WithName("GetTraceabilityCompleteness");
        trace.MapPost("/manual", ManualAsync).WithName("CreateManualTraceEvent");
        trace.MapPost("/split", SplitAsync).WithName("SplitWipItem");
        trace.MapPost("/merge", MergeAsync).WithName("MergeWipItems");

        var permits = routes.MapGroup("/api/wip-permits").WithTags("WipPermits");
        permits.MapGet("/summary", PermitSummaryAsync).WithName("GetWipPermitSummary");
        permits.MapGet("/expiring", ExpiringAsync).WithName("GetExpiringWipPermits");
        permits.MapGet("/jobs/{id}/check", CheckAsync).WithName("CheckJobPermits");
        // Activate / suspend / close live on /api/permit-masters (PermitLifecycle); these read the same permits.

        return routes;
    }

    // ------------------------------------------------------------------ traceability

    private static async Task<IResult> ItemAsync(string identifier, WipTrackingService tracking, IWipStore<TraceabilityEvent> trace, IWipStore<WipCarrierLink> links,
        ICurrentUserAccessor user, CancellationToken ct)
    {
        var clientId = user.GetCurrentUser()?.ClientId;
        var item = await tracking.ResolveAsync(clientId, identifier, ct);
        if (item is null) return Results.NotFound(new { message = $"No WIP item matches '{identifier}'." });

        var ids = new List<string> { item.Id };
        ids.AddRange(item.ParentItemIds);

        var events = await trace.FindAsync(trace.Scope(clientId) & trace.Filter.In(x => x.WipItemId, ids), Builders<TraceabilityEvent>.Sort.Ascending(x => x.EventTime), cancellationToken: ct);
        var history = await links.FindAsync(links.Scope(clientId) & links.Filter.Eq(x => x.WipItemId, item.Id), Builders<WipCarrierLink>.Sort.Ascending(x => x.LinkedFrom), cancellationToken: ct);
        var jobBatchInputs = item.JobOrderId is null ? [] : (await trace.FindAsync(trace.Scope(clientId) & trace.Filter.Eq(x => x.JobOrderId, item.JobOrderId)
            & trace.Filter.Eq(x => x.Dimension, TraceDimensions.Material), cancellationToken: ct)).SelectMany(e => e.InputBatches).Distinct().ToList();

        return Results.Ok(new
        {
            item = WipItemEndpoints.View(item, DateTime.UtcNow),
            location = events.Where(e => e.Dimension is TraceDimensions.Location or TraceDimensions.Link),
            process = events.Where(e => e.Dimension == TraceDimensions.Process),
            material = new { inputBatches = jobBatchInputs, events = events.Where(e => e.Dimension == TraceDimensions.Material) },
            quality = events.Where(e => e.Dimension == TraceDimensions.Quality),
            carrierHistory = history.Select(l => new { l.CarrierId, l.LinkedFrom, l.LinkedUntil, l.LinkLocationId, l.UnlinkLocationId, l.LinkMethod, l.IsActive }),
            timeline = events.Select(e => new { e.EventTime, e.Dimension, e.EventType, e.Source, e.StationId, e.LocationId, e.CarrierId, e.StageName, e.Result, e.Operator, e.IsManual, e.ManualReason })
        });
    }

    private static async Task<IResult> JobAsync(string id, IJobOrderRepository orders, IWipStore<TraceabilityEvent> trace, IWipStore<WipItem> items,
        IWipStore<MaterialConsumption> materials, IWipStore<ProductionOutput> outputs, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (order, error) = await JobExecutionEndpoints.LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        var consumed = Flatten(await materials.FindAsync(materials.Scope(order.ClientId) & materials.Filter.Eq(x => x.JobId, order.Id) & materials.Filter.Eq(x => x.Status, MaterialConsumptionStatuses.Posted), cancellationToken: ct));
        var produced = await outputs.FindAsync(outputs.Scope(order.ClientId) & outputs.Filter.Eq(x => x.JobOrderId, order.Id), cancellationToken: ct);
        var jobItems = await items.FindAsync(items.Scope(order.ClientId) & items.Filter.Eq(x => x.JobOrderId, order.Id), cancellationToken: ct);

        return Results.Ok(new
        {
            order.JobOrderNo,
            order.JobName,
            inputs = consumed.GroupBy(m => (m.ItemCode, m.BatchNo)).Select(g => new { itemCode = g.Key.ItemCode, batchNo = g.Key.BatchNo, quantity = g.Sum(m => m.Quantity), g.First().Unit }),
            stages = (await trace.FindAsync(trace.Scope(order.ClientId) & trace.Filter.Eq(x => x.JobOrderId, order.Id) & trace.Filter.Eq(x => x.Dimension, TraceDimensions.Process),
                Builders<TraceabilityEvent>.Sort.Ascending(x => x.EventTime), cancellationToken: ct)).GroupBy(e => e.StageName).Select(g => new { stage = g.Key, events = g.Count(), first = g.Min(e => e.EventTime), last = g.Max(e => e.EventTime) }),
            outputBatch = order.BatchNo,
            output = new { good = produced.Sum(o => o.GoodQuantity), reject = produced.Sum(o => o.RejectQuantity), scrap = produced.Sum(o => o.ScrapQuantity) },
            serials = jobItems.Select(i => new { i.Id, i.SerialNo, i.WipItemNo, i.WipStatus, i.QualityStatus })
        });
    }

    /// <summary>Backward trace: from a finished serial or output batch to the jobs, stages and input material batches that made it.</summary>
    private static async Task<IResult> BackwardAsync(IWipStore<TraceabilityEvent> trace, IWipStore<WipItem> items, IWipStore<MaterialConsumption> materials,
        IJobOrderRepository orders, ICurrentUserAccessor user, CancellationToken ct, string? serial = null, string? batch = null)
    {
        var clientId = user.GetCurrentUser()?.ClientId;
        if (OperationText.Clean(serial) is null && OperationText.Clean(batch) is null)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["serial"] = ["Give a serial or a batch."] });

        var f = items.Filter;
        var itemFilter = items.Scope(clientId) & (serial is not null ? f.Eq(x => x.SerialNo, serial.Trim()) : f.Eq(x => x.BatchNo, batch!.Trim()));
        var found = await items.FindAsync(itemFilter, limit: 1000, cancellationToken: ct);
        var jobIds = found.Select(i => i.JobOrderId).Where(j => j is not null).ToHashSet();

        if (batch is not null)
        {
            foreach (var e in await trace.FindAsync(trace.Scope(clientId) & trace.Filter.Eq(x => x.BatchNo, batch.Trim()) & trace.Filter.Eq(x => x.Dimension, TraceDimensions.Output), cancellationToken: ct))
            {
                if (e.JobOrderId is not null) jobIds.Add(e.JobOrderId);
            }
        }

        // Parents of split / merged items lead to further jobs.
        foreach (var parent in found.SelectMany(i => i.ParentItemIds).Distinct())
        {
            if (await items.GetByIdAsync(parent, ct) is { JobOrderId: { } pj }) jobIds.Add(pj);
        }

        var jobs = new List<object>();

        foreach (var jobId in jobIds)
        {
            var order = await orders.GetByIdAsync(jobId!, ct);
            if (order is null) continue;

            var lines = Flatten(await materials.FindAsync(materials.Scope(clientId) & materials.Filter.Or(materials.Filter.Eq(x => x.JobId, order.Id), materials.Filter.Eq(x => x.JobOrderNo, order.JobOrderNo)) & materials.Filter.Eq(x => x.Status, MaterialConsumptionStatuses.Posted), cancellationToken: ct));
            jobs.Add(new
            {
                jobOrderId = order.Id,
                order.JobOrderNo,
                order.ProcessCode,
                order.ProcessVersion,
                order.BatchNo,
                inputMaterials = lines.Select(l => new { l.ItemCode, l.ItemName, l.BatchNo, l.SerialNo, quantityUsed = l.Quantity, l.Unit, l.ConsumedOn }),
                missingBatchInfo = lines.Count(l => l.BatchNo is null)
            });
        }

        return Results.Ok(new { direction = "backward", serial, batch, items = found.Select(i => new { i.Id, i.SerialNo, i.BatchNo, i.JobOrderNo, i.ParentItemIds }), jobs });
    }

    /// <summary>Forward trace: from an input material batch to every job, output batch and serial that used it (recall scope).</summary>
    private static async Task<IResult> ForwardAsync(string inputBatch, IWipStore<MaterialConsumption> materials, IWipStore<WipItem> items, IJobOrderRepository orders,
        ICurrentUserAccessor user, CancellationToken ct)
    {
        var clientId = user.GetCurrentUser()?.ClientId;
        var lines = Flatten(await materials.FindAsync(materials.Scope(clientId) & materials.Filter.Eq(x => x.Status, MaterialConsumptionStatuses.Posted)
            & materials.Filter.ElemMatch(x => x.Lines, Builders<MaterialConsumptionLine>.Filter.Eq(l => l.BatchNo, inputBatch.Trim())), cancellationToken: ct))
            .Where(l => l.BatchNo == inputBatch.Trim()).ToList();
        var jobs = new List<object>();
        var affected = 0;

        foreach (var group in lines.GroupBy(l => l.JobId))
        {
            if (group.Key is null) continue;

            var order = A360.Repository.Repositories.MongoObjectId.IsValid(group.Key) ? await orders.GetByIdAsync(group.Key, ct) : null;
            var produced = order is null ? [] : await items.FindAsync(items.Scope(clientId) & items.Filter.Eq(x => x.JobOrderId, order.Id), cancellationToken: ct);
            var children = produced.Count == 0 ? [] : await items.FindAsync(items.Scope(clientId) & items.Filter.AnyIn(x => x.ParentItemIds, produced.Select(p => p.Id)), cancellationToken: ct);
            affected += produced.Count + children.Count;

            jobs.Add(new
            {
                jobOrderId = order?.Id,
                jobOrderNo = order?.JobOrderNo ?? group.Key,
                outputBatch = order?.BatchNo,
                quantityUsed = group.Sum(l => l.Quantity),
                serials = produced.Concat(children).Select(i => new { i.Id, i.SerialNo, i.BatchNo, i.WipStatus, i.QualityStatus })
            });
        }

        return Results.Ok(new { direction = "forward", inputBatch, jobCount = jobs.Count, affectedItems = affected, jobs });
    }

    /// <summary>
    /// Traceability completeness with explicit denominators:
    /// lineage capture = released jobs with output whose consumed materials all carry a batch ÷ released jobs with output;
    /// item traceability = completed items with a process trace AND an output trace ÷ completed items;
    /// stage coverage = completed stage instances with a StageCompleted execution event ÷ completed stage instances.
    /// </summary>
    private static async Task<IResult> CompletenessAsync(
        IJobOrderRepository orders, IWipStore<MaterialConsumption> materials, IWipStore<ProductionOutput> outputs, IWipStore<WipItem> items,
        IWipStore<TraceabilityEvent> trace, IWipStore<JobStageInstance> stages, IWipStore<JobExecutionEvent> events, ICurrentUserAccessor user, CancellationToken ct)
    {
        var clientId = user.GetCurrentUser()?.ClientId;

        var producedJobIds = (await outputs.FindAsync(outputs.Scope(clientId), cancellationToken: ct)).Select(o => o.JobOrderId).Distinct().ToList();
        var lines = Flatten(await materials.FindAsync(materials.Scope(clientId) & materials.Filter.In(x => x.JobId, producedJobIds) & materials.Filter.Eq(x => x.Status, MaterialConsumptionStatuses.Posted), cancellationToken: ct));
        var exceptions = new List<object>();
        var lineageOk = 0;

        foreach (var jobId in producedJobIds)
        {
            var mine = lines.Where(l => l.JobId == jobId).ToList();
            var missing = mine.Where(l => l.BatchNo is null).Select(l => l.ItemCode).ToList();
            if (mine.Count > 0 && missing.Count == 0) lineageOk++;
            else exceptions.Add(new { jobOrderId = jobId, reason = mine.Count == 0 ? "No material consumption recorded" : $"Consumed without batch: {string.Join(", ", missing)}" });
        }

        var completed = await items.FindAsync(items.Scope(clientId) & items.Filter.Eq(x => x.WipStatus, WipItemStatuses.Completed), cancellationToken: ct);
        var traced = (await trace.FindAsync(trace.Scope(clientId) & trace.Filter.In(x => x.WipItemId, completed.Select(i => i.Id)), cancellationToken: ct))
            .GroupBy(e => e.WipItemId!)
            .ToDictionary(g => g.Key, g => g.Select(e => e.Dimension).ToHashSet());
        var itemOk = completed.Count(i => traced.TryGetValue(i.Id, out var d) && d.Contains(TraceDimensions.Process) && d.Contains(TraceDimensions.Output));

        foreach (var i in completed.Where(i => !(traced.TryGetValue(i.Id, out var d) && d.Contains(TraceDimensions.Process) && d.Contains(TraceDimensions.Output))).Take(200))
        {
            exceptions.Add(new { wipItemId = i.Id, i.SerialNo, reason = "Completed item lacks a process or output trace" });
        }

        var doneStages = await stages.FindAsync(stages.Scope(clientId) & stages.Filter.Eq(x => x.Status, StageStatuses.Completed), cancellationToken: ct);
        var completedEvents = (await events.FindAsync(events.Scope(clientId) & events.Filter.Eq(x => x.EventType, ExecutionEventTypes.StageCompleted), cancellationToken: ct))
            .Select(e => (e.JobOrderId, e.StageNo)).ToHashSet();
        var stageOk = doneStages.Count(s => completedEvents.Contains((s.JobOrderId, s.StageNo)));

        static double? Pct(int n, int d) => d == 0 ? null : Math.Round(100.0 * n / d, 1);

        return Results.Ok(new
        {
            lineageCapture = new { numerator = lineageOk, denominator = producedJobIds.Count, percent = Pct(lineageOk, producedJobIds.Count), definition = "Jobs with output whose consumed materials all carry a batch ÷ jobs with output" },
            itemTraceability = new { numerator = itemOk, denominator = completed.Count, percent = Pct(itemOk, completed.Count), definition = "Completed items with process and output trace ÷ completed items" },
            stageCoverage = new { numerator = stageOk, denominator = doneStages.Count, percent = Pct(stageOk, doneStages.Count), definition = "Completed stages with a StageCompleted event ÷ completed stages" },
            exceptionCount = exceptions.Count,
            exceptions
        });
    }

    /// <summary>Authorized manual trace entry (corrections, imports, exceptional events). Always flagged manual with a reason.</summary>
    private static async Task<IResult> ManualAsync(ManualTraceRequest request, WipTrackingService tracking, IJobOrderRepository orders, ICurrentUserAccessor user, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (OperationText.Clean(request.Reason) is null) errors["Reason"] = ["A manual trace entry needs a reason."];
        if (OperationText.Clean(request.EventType) is null) errors["EventType"] = ["Event type is required."];
        if (OperationText.Clean(request.Item) is null && OperationText.Clean(request.JobOrderId) is null) errors["Item"] = ["Give an item or a job order."];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var clientId = user.GetCurrentUser()?.ClientId;
        var item = request.Item is null ? null : await tracking.ResolveAsync(clientId, request.Item, ct);
        if (request.Item is not null && item is null) return Results.NotFound(new { message = $"No WIP item matches '{request.Item}'." });

        JobOrder? order = null;
        if (OperationText.Clean(request.JobOrderId) is { } jobId)
        {
            (order, var error) = await JobExecutionEndpoints.LoadAsync(jobId, orders, user, ct);
            if (order is null) return error!;
        }

        var ctx = JobExecutionEndpoints.Ctx(user, request.EventTime);
        var ev = await tracking.TraceAsync(item, TraceDimensions.Normalize(request.Dimension) ?? TraceDimensions.Correction, request.EventType!.Trim(), ctx, ct,
            order: order, stageNo: request.StageNo, stationId: request.StationId, locationId: request.LocationId, inputBatches: request.InputBatches,
            batchNo: request.BatchNo, quantity: request.Quantity, result: request.Result, remarks: request.Remarks, isManual: true, manualReason: request.Reason);

        return Results.Created($"/api/traceability/items/{item?.Id}", ev);
    }

    /// <summary>Split an item / lot into children; children keep the parent link for genealogy.</summary>
    private static async Task<IResult> SplitAsync(SplitRequest request, WipTrackingService tracking, ICurrentUserAccessor user, CancellationToken ct)
    {
        var parent = await tracking.ResolveAsync(user.GetCurrentUser()?.ClientId, request.Item, ct);
        if (parent is null) return Results.NotFound(new { message = $"No WIP item matches '{request.Item}'." });

        var children = request.Children ?? [];
        if (children.Count < 2) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Children"] = ["A split needs at least two children."] });
        if (children.Any(c => c.Quantity is not > 0)) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Children"] = ["Every child needs a quantity above 0."] });
        if (children.Sum(c => c.Quantity!.Value) > parent.Quantity + 0.0001)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Children"] = [$"Children ({children.Sum(c => c.Quantity)}) exceed the parent quantity ({parent.Quantity})."] });

        var ctx = JobExecutionEndpoints.Ctx(user);
        var created = new List<WipItem>();

        foreach (var c in children)
        {
            created.Add(await tracking.RegisterAsync(new WipItem
            {
                ItemCode = parent.ItemCode,
                ItemDescription = parent.ItemDescription,
                SerialNo = OperationText.Clean(c.SerialNo),
                Barcode = OperationText.Clean(c.Barcode),
                BatchNo = OperationText.Clean(c.BatchNo) ?? parent.BatchNo,
                Quantity = c.Quantity!.Value,
                Uom = parent.Uom,
                JobOrderId = parent.JobOrderId,
                JobOrderNo = parent.JobOrderNo,
                CurrentProcessCode = parent.CurrentProcessCode,
                CurrentStageNo = parent.CurrentStageNo,
                CurrentStageName = parent.CurrentStageName,
                CurrentStationId = parent.CurrentStationId,
                LastLocationId = parent.LastLocationId,
                LastZoneId = parent.LastZoneId,
                QualityStatus = parent.QualityStatus,
                WipStatus = parent.WipStatus,
                Priority = parent.Priority,
                ParentItemIds = [parent.Id],
                ClientId = parent.ClientId,
                TenantId = parent.TenantId
            }, ctx, ct));
        }

        parent.Quantity = Math.Max(0, parent.Quantity - children.Sum(c => c.Quantity!.Value));
        if (parent.Quantity <= 0.0001)
        {
            if (await tracking.ActiveCarrierLinkAsync(parent.Id, ct) is not null) await tracking.UnlinkAsync(parent, null, ctx, ct, "Split");
            parent.WipStatus = WipItemStatuses.Completed;
            parent.CompletedAt = DateTime.UtcNow;
        }

        await tracking.SaveItemAsync(parent, ctx, ct);
        await tracking.TraceAsync(parent, TraceDimensions.Split, $"Split into {created.Count}", ctx, ct,
            childBatches: created.Select(c => c.BatchNo ?? c.WipItemNo), remarks: request.Reason);

        return Results.Ok(new { parent = WipItemEndpoints.View(parent, DateTime.UtcNow), children = created.Select(c => WipItemEndpoints.View(c, DateTime.UtcNow)) });
    }

    /// <summary>Merge items / lots into one new item whose parents are the merged items.</summary>
    private static async Task<IResult> MergeAsync(MergeRequest request, WipTrackingService tracking, ICurrentUserAccessor user, CancellationToken ct)
    {
        var clientId = user.GetCurrentUser()?.ClientId;
        var sources = new List<WipItem>();

        foreach (var id in OperationText.CleanList(request.Items))
        {
            var item = await tracking.ResolveAsync(clientId, id, ct);
            if (item is null) return Results.NotFound(new { message = $"No WIP item matches '{id}'." });
            if (!WipItemStatuses.Active.Contains(item.WipStatus)) return Results.Conflict(new { message = $"{WipTrackingService.Label(item)} is {item.WipStatus}." });
            sources.Add(item);
        }

        if (sources.Count < 2) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Items"] = ["A merge needs at least two items."] });
        if (sources.Select(s => s.ItemCode).Distinct().Count() > 1)
            return Results.Conflict(new { message = "Only items with the same item code can be merged." });

        var ctx = JobExecutionEndpoints.Ctx(user);
        var first = sources[0];
        var merged = await tracking.RegisterAsync(new WipItem
        {
            ItemCode = first.ItemCode,
            ItemDescription = first.ItemDescription,
            SerialNo = OperationText.Clean(request.SerialNo),
            Barcode = OperationText.Clean(request.Barcode),
            BatchNo = OperationText.Clean(request.BatchNo) ?? first.BatchNo,
            Quantity = sources.Sum(s => s.Quantity),
            Uom = first.Uom,
            JobOrderId = sources.Select(s => s.JobOrderId).Distinct().Count() == 1 ? first.JobOrderId : null,
            JobOrderNo = sources.Select(s => s.JobOrderId).Distinct().Count() == 1 ? first.JobOrderNo : null,
            CurrentStageNo = first.CurrentStageNo,
            CurrentStageName = first.CurrentStageName,
            CurrentStationId = first.CurrentStationId,
            WipStatus = first.WipStatus,
            QualityStatus = sources.Any(s => s.QualityStatus != WipQualityStatuses.Passed) ? WipQualityStatuses.Pending : WipQualityStatuses.Passed,
            ParentItemIds = sources.Select(s => s.Id).ToList(),
            ClientId = first.ClientId,
            TenantId = first.TenantId
        }, ctx, ct);

        foreach (var s in sources)
        {
            if (await tracking.ActiveCarrierLinkAsync(s.Id, ct) is not null) await tracking.UnlinkAsync(s, null, ctx, ct, $"Merged into {merged.WipItemNo}");
            s.WipStatus = WipItemStatuses.Completed;
            s.CompletedAt = DateTime.UtcNow;
            await tracking.SaveItemAsync(s, ctx, ct);
            await tracking.TraceAsync(s, TraceDimensions.Merge, $"Merged into {merged.WipItemNo}", ctx, ct, remarks: request.Reason);
        }

        await tracking.TraceAsync(merged, TraceDimensions.Merge, $"Merged from {sources.Count} items", ctx, ct,
            inputBatches: sources.Select(s => s.BatchNo ?? s.WipItemNo), parentBatch: null, remarks: request.Reason);

        return Results.Ok(WipItemEndpoints.View(merged, DateTime.UtcNow));
    }

    /// <summary>One consumed material line (Material Consumption header + line), flattened for lineage.</summary>
    private sealed record ConsumedLine(string? JobId, string? ItemCode, string? ItemName, string? BatchNo, string? SerialNo, double Quantity, string? Unit, DateTime? ConsumedOn);

    private static List<ConsumedLine> Flatten(IEnumerable<MaterialConsumption> records) =>
        records.SelectMany(r => r.Lines.Count > 0
                ? r.Lines.Select(l => new ConsumedLine(r.JobId, l.MaterialCode, l.MaterialName, OperationText.Clean(l.BatchNo), r.SerialNo, l.Quantity, l.Uom, r.ConsumedOn))
                : [new ConsumedLine(r.JobId, r.ItemCode, r.ItemName, null, r.SerialNo, r.QuantityUsed ?? 0, r.Unit, r.ConsumedOn)])
            .ToList();

    // ------------------------------------------------------------------ permits

    /// <summary>Compliance % = running jobs whose mandatory permits are all valid ÷ running jobs that need permits.</summary>
    private static async Task<IResult> PermitSummaryAsync(IWipStore<PermitMaster> permits, IJobOrderRepository orders, PermitGuard guard, ICurrentUserAccessor user, CancellationToken ct, int expiringDays = 30)
    {
        var clientId = user.GetCurrentUser()?.ClientId;
        var all = await permits.FindAsync(permits.Scope(clientId), cancellationToken: ct);
        var now = DateTime.UtcNow;

        var running = (await orders.SearchAsync(new JobOrderQuery(clientId, null, JobOrderStatuses.InProgress, null, null, null, null, null, null, null), 1, 5000, ct))
            .Items.Where(o => o.Permits.Any(p => p.IsMandatory)).ToList();
        var compliant = 0;

        foreach (var order in running)
        {
            if ((await guard.CheckJobAsync(order, null, now, ct)).Passed) compliant++;
        }

        return Results.Ok(new
        {
            total = all.Count,
            active = all.Count(p => PermitGuard.Problem(p, now) is null),
            expiring = all.Count(p => PermitGuard.Problem(p, now) is null && p.ValidTo is { } to && to <= now.AddDays(expiringDays)),
            expired = all.Count(p => PermitStatuses.Effective(p, now) == PermitStatuses.Expired),
            suspended = all.Count(p => PermitStatuses.Effective(p, now) == PermitStatuses.Suspended),
            closed = all.Count(p => PermitStatuses.Effective(p, now) == PermitStatuses.Closed),
            runningJobsNeedingPermits = running.Count,
            runningJobsCompliant = compliant,
            compliancePercent = running.Count == 0 ? (double?)null : Math.Round(100.0 * compliant / running.Count, 1),
            asOf = now
        });
    }

    private static async Task<IResult> ExpiringAsync(IWipStore<PermitMaster> permits, ICurrentUserAccessor user, CancellationToken ct, int days = 30)
    {
        var now = DateTime.UtcNow;
        var list = await permits.FindAsync(permits.Scope(user.GetCurrentUser()?.ClientId) & permits.Filter.Lte(x => x.ValidTo, now.AddDays(Math.Clamp(days, 1, 365))),
            Builders<PermitMaster>.Sort.Ascending(x => x.ValidTo), cancellationToken: ct);

        return Results.Ok(list.Select(p => new { p.Id, p.PermitId, p.PermitTitle, p.PermitType, p.JobId, p.ValidTo, expired = p.ValidTo < now, problem = PermitGuard.Problem(p, now) }));
    }

    private static async Task<IResult> CheckAsync(string id, IJobOrderRepository orders, PermitGuard guard, JobExecutionService engine, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (order, error) = await JobExecutionEndpoints.LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        var now = DateTime.UtcNow;
        var job = await guard.CheckJobAsync(order, null, now, ct);
        var stages = new List<object>();

        foreach (var stage in (await engine.StagesOfAsync(order.Id, ct)).Where(s => s.Definition.RequiredPermitTypes.Count > 0))
        {
            var r = await guard.CheckJobAsync(order, stage.Definition.RequiredPermitTypes, now, ct);
            stages.Add(new { stage.StageNo, stage.StageName, r.Passed, r.Summary, r.Lines });
        }

        return Results.Ok(new { order.JobOrderNo, canStart = job.Passed, job.Summary, job.Lines, stages, permits = await guard.PermitsOfAsync(order, ct) });
    }
}
