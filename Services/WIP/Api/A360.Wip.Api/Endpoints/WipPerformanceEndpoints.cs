using A360.Security;
using A360.Wip.Api.Operations;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using A360.Wip.Repository.Repositories.Operations;
using MongoDB.Driver;

namespace A360.Wip.Api.Endpoints;

public sealed record PostingRequest(string? Status, string? Message, string? TransactionId);

public sealed record AllocationRequest(
    string? ResourceMasterId,
    string? JobOrderId,
    int? StageNo,
    DateTime? PlannedStart,
    DateTime? PlannedEnd,
    string? SubstituteForId,
    string? SubstitutionReason,
    string? ConflictOverrideReason,
    string? Remarks,
    string? TaskName = null,
    double? AllocationPercent = null);

public sealed record AllocationActualRequest(DateTime? ActualStart, DateTime? ActualEnd, double? ProductiveHours, double? IdleHours, string? Remarks);

public sealed record CreateIssueRequest(
    string? JobOrderId,
    string? Title,
    string? IssueType,
    string? Description,
    string? Severity,
    string? Priority,
    int? StageNo,
    string? StationId,
    string? LocationId,
    string? AssetId,
    double? EstimatedDelayMinutes,
    bool? StartsDelay,
    string? AssignedOwner,
    string? MaterialShortageItem,
    double? AffectedQuantity,
    List<string>? EvidenceUrls,
    int? ResolutionSlaMinutes,
    string? MaintenanceWorkOrderId,
    string? InspectionFindingId,
    string? WipItemId = null,
    string? CarrierId = null);

public sealed record ResolveIssueRequest(string? RootCauseCategory, string? RootCause, string? CorrectiveAction, string? Remarks, string? VerifiedBy);

public sealed record ReopenIssueRequest(string? Reason);

public sealed record AssignIssueRequest(string? AssignedOwner, string? Status, DateTime? DelayEnd);

/// <summary>
/// Phase 4 – materials (/api/wip-materials), resource allocation &amp; utilization (/api/resource-allocations),
/// production output &amp; metrics (/api/production-outputs), issues &amp; delays (/api/wip-issues) and the
/// event-sourced progress log (/api/wip-progress).
/// </summary>
public static class WipPerformanceEndpoints
{
    public static IEndpointRouteBuilder MapWipPerformanceEndpoints(this IEndpointRouteBuilder routes)
    {
        var materials = routes.MapGroup("/api/wip-materials").WithTags("WipMaterials");
        materials.MapPost("/jobs/{id}/consume", ConsumeAsync).WithName("ConsumeWipMaterial");
        materials.MapPost("/jobs/{id}/reserve", ReserveAsync).WithName("ReserveWipMaterials");
        materials.MapGet("/jobs/{id}/reconciliation", ReconcileAsync).WithName("GetWipMaterialReconciliation");
        materials.MapGet("/jobs/{id}/lines", LinesAsync).WithName("GetWipMaterialLines");
        materials.MapPatch("/{lineId}/posting", PostingAsync).WithName("UpdateWipMaterialPosting");

        var allocations = routes.MapGroup("/api/resource-allocations").WithTags("ResourceAllocations");
        allocations.MapGet("", AllocationsAsync).WithName("GetResourceAllocations");
        allocations.MapGet("/conflicts", ConflictsAsync).WithName("GetResourceAllocationConflicts");
        allocations.MapGet("/utilization", UtilizationAsync).WithName("GetResourceUtilization");
        allocations.MapPost("", AllocateAsync).WithName("CreateResourceAllocation");
        allocations.MapPatch("/{id}/actual", ActualAsync).WithName("UpdateResourceAllocationActual");
        allocations.MapPost("/{id}/release", ReleaseAsync).WithName("ReleaseResourceAllocation");
        allocations.MapPost("/{id}/cancel", CancelAllocationAsync).WithName("CancelResourceAllocation");

        var outputs = routes.MapGroup("/api/production-outputs").WithTags("ProductionOutputs");
        outputs.MapGet("", OutputsAsync).WithName("GetProductionOutputs");
        outputs.MapGet("/metrics", MetricsAsync).WithName("GetProductionMetrics");
        outputs.MapPost("/jobs/{id}", RecordOutputAsync).WithName("RecordJobProductionOutput");
        outputs.MapPatch("/{outputId}/posting", OutputPostingAsync).WithName("UpdateProductionOutputPosting");

        var issues = routes.MapGroup("/api/wip-issues").WithTags("WipIssues");
        issues.MapGet("", IssuesAsync).WithName("GetWipIssues");
        issues.MapGet("/summary", IssueSummaryAsync).WithName("GetWipIssueSummary");
        issues.MapPost("", CreateIssueAsync).WithName("CreateWipIssue");
        issues.MapPatch("/{id}/assign", AssignIssueAsync).WithName("AssignWipIssue");
        issues.MapPost("/{id}/resolve", ResolveIssueAsync).WithName("ResolveWipIssue");
        issues.MapPost("/{id}/reopen", ReopenIssueAsync).WithName("ReopenWipIssue");

        routes.MapGet("/api/wip-progress", ProgressFeedAsync).WithTags("WipProgress").WithName("GetWipProgressFeed");

        return routes;
    }

    // ------------------------------------------------------------------ materials

    private static async Task<IResult> ConsumeAsync(string id, ConsumeMaterialCommand request, IJobOrderRepository orders, MaterialService materials, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (order, error) = await JobExecutionEndpoints.LoadAsync(id, orders, user, ct);
        if (order is null) return error!;
        return (await materials.ConsumeAsync(order, request, JobExecutionEndpoints.Ctx(user), ct)).ToResult();
    }

    /// <summary>Asks Inventory to reserve every BOM line of the order (planned qty × order qty).</summary>
    private static async Task<IResult> ReserveAsync(string id, IJobOrderRepository orders, IInventoryGateway inventory, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (order, error) = await JobExecutionEndpoints.LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        var results = new List<object>();
        foreach (var material in order.Materials)
        {
            var r = await inventory.ReserveAsync(order, material, ct);
            results.Add(new { material.MaterialCode, material.MaterialName, quantity = material.Quantity * Math.Max(1, order.PlannedQuantity ?? 1), r.Status, r.TransactionId, r.Message });
        }

        return Results.Ok(new { inventoryConnected = inventory.IsConnected, lines = results });
    }

    private static async Task<IResult> ReconcileAsync(string id, IJobOrderRepository orders, MaterialService materials, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (order, error) = await JobExecutionEndpoints.LoadAsync(id, orders, user, ct);
        if (order is null) return error!;
        return Results.Ok(await materials.ReconcileAsync(order, ct));
    }

    private static async Task<IResult> LinesAsync(string id, IJobOrderRepository orders, MaterialService materials, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (order, error) = await JobExecutionEndpoints.LoadAsync(id, orders, user, ct);
        if (order is null) return error!;

        var store = materials.Lines;
        return Results.Ok(await store.FindAsync(store.Scope(order.ClientId)
            & store.Filter.Or(store.Filter.Eq(x => x.JobId, order.Id), store.Filter.Eq(x => x.JobOrderNo, order.JobOrderNo)),
            Builders<MaterialConsumption>.Sort.Descending(x => x.CreatedAt), cancellationToken: ct));
    }

    private static async Task<IResult> PostingAsync(string lineId, PostingRequest request, MaterialService materials, ICurrentUserAccessor user, CancellationToken ct)
    {
        var line = await materials.Lines.GetScopedAsync(lineId, user.GetCurrentUser()?.ClientId, ct);
        if (line is null) return Results.NotFound();
        return (await materials.SetPostingAsync(line, request.Status ?? string.Empty, request.Message, request.TransactionId, JobExecutionEndpoints.Ctx(user), ct)).ToResult();
    }

    // ------------------------------------------------------------------ resources

    private static async Task<IResult> AllocationsAsync(
        IWipStore<ResourceAllocation> store, ICurrentUserAccessor user, CancellationToken ct,
        string? resourceId = null, string? jobOrderId = null, DateTime? from = null, DateTime? to = null, bool openOnly = false)
    {
        var f = store.Filter;
        var filter = store.Scope(user.GetCurrentUser()?.ClientId);
        if (!string.IsNullOrWhiteSpace(resourceId)) filter &= f.Eq(x => x.ResourceMasterId, resourceId.Trim());
        if (!string.IsNullOrWhiteSpace(jobOrderId)) filter &= f.Eq(x => x.JobOrderId, jobOrderId.Trim());
        if (from is { } a) filter &= f.Gt(x => x.PlannedEnd, a);
        if (to is { } b) filter &= f.Lt(x => x.PlannedStart, b);
        if (openOnly) filter &= f.In(x => x.Status, AllocationStatuses.Open);

        return Results.Ok(await store.FindAsync(filter, Builders<ResourceAllocation>.Sort.Ascending(x => x.PlannedStart), limit: 2000, cancellationToken: ct));
    }

    private static async Task<IResult> ConflictsAsync(IWipStore<ResourceAllocation> store, ICurrentUserAccessor user, CancellationToken ct, DateTime? from = null, DateTime? to = null)
    {
        var f = store.Filter;
        var filter = store.Scope(user.GetCurrentUser()?.ClientId) & f.In(x => x.Status, AllocationStatuses.Open);
        if (from is { } a) filter &= f.Gt(x => x.PlannedEnd, a);
        if (to is { } b) filter &= f.Lt(x => x.PlannedStart, b);

        var list = await store.FindAsync(filter, cancellationToken: ct);
        var conflicts = list.GroupBy(x => x.ResourceMasterId)
            .SelectMany(g => g.OrderBy(x => x.PlannedStart).SelectMany((x, i) => g.Skip(i + 1).Where(y => y.PlannedStart < x.PlannedEnd && x.PlannedStart < y.PlannedEnd)
                .Select(y => new { resourceId = g.Key, x.ResourceName, first = new { x.Id, x.JobOrderNo, x.PlannedStart, x.PlannedEnd }, second = new { y.Id, y.JobOrderNo, y.PlannedStart, y.PlannedEnd } })))
            .ToList();

        return Results.Ok(conflicts);
    }

    /// <summary>
    /// Reserve a resource for a job / stage. Refuses when the resource is on leave / in maintenance, a person's certification
    /// has expired, or the window overlaps another open allocation (unless overridden with a reason).
    /// </summary>
    private static async Task<IResult> AllocateAsync(
        AllocationRequest request, IWipStore<ResourceAllocation> store, IWipStore<ResourceMaster> resources, IJobOrderRepository orders,
        ICurrentUserAccessor user, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (OperationText.Clean(request.ResourceMasterId) is null) errors["ResourceMasterId"] = ["Resource is required."];
        if (request.PlannedStart is null || request.PlannedEnd is null) errors["PlannedStart"] = ["Planned start and end are required."];
        else if (request.PlannedEnd <= request.PlannedStart) errors["PlannedEnd"] = ["Planned end must be after planned start."];
        if (OperationText.Clean(request.SubstituteForId) is not null && OperationText.Clean(request.SubstitutionReason) is null)
            errors["SubstitutionReason"] = ["Give a reason for the substitution."];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var (order, error) = await JobExecutionEndpoints.LoadAsync(request.JobOrderId ?? string.Empty, orders, user, ct);
        if (order is null) return error!;

        var resource = await resources.GetScopedAsync(request.ResourceMasterId!, order.ClientId, ct);
        if (resource is null) return Results.NotFound(new { message = "Resource not found." });

        var availability = resource.AvailabilityStatus ?? string.Empty;
        if (new[] { "On Leave", "In Maintenance", "Unavailable", "Inactive", "Breakdown" }.Any(s => availability.Contains(s, StringComparison.OrdinalIgnoreCase)))
        {
            return Results.Conflict(new { message = $"{resource.ResourceName} is {availability}." });
        }

        if (resource.CertificationExpiry is { } expiry && expiry < request.PlannedEnd)
        {
            return Results.Conflict(new { message = $"{resource.ResourceName}'s certification expires {expiry:dd-MMM-yyyy}, before the allocation ends." });
        }

        var f = store.Filter;
        var overlapping = await store.FindAsync(store.Scope(order.ClientId) & f.Eq(x => x.ResourceMasterId, resource.Id) & f.In(x => x.Status, AllocationStatuses.Open)
            & f.Lt(x => x.PlannedStart, request.PlannedEnd!.Value) & f.Gt(x => x.PlannedEnd, request.PlannedStart!.Value), cancellationToken: ct);

        var capacity = (int)Math.Max(1, Math.Floor(resource.Capacity ?? 1));

        if (overlapping.Count >= capacity && OperationText.Clean(request.ConflictOverrideReason) is null)
        {
            return Results.Conflict(new
            {
                message = $"{resource.ResourceName} is already allocated in that window. Give a conflict override reason or pick a substitute.",
                conflicts = overlapping.Select(o => new { o.Id, o.JobOrderNo, o.StageNo, o.PlannedStart, o.PlannedEnd }),
                substitutes = resource.SubstituteResourceIds
            });
        }

        var me = user.GetCurrentUser();
        var allocation = await store.CreateAsync(new ResourceAllocation
        {
            ResourceMasterId = resource.Id,
            ResourceName = resource.ResourceName,
            ResourceKind = resource.ResourceType,
            JobOrderId = order.Id,
            JobOrderNo = order.JobOrderNo,
            StageNo = request.StageNo,
            TaskName = OperationText.Clean(request.TaskName),
            AllocationPercent = Math.Clamp(request.AllocationPercent ?? 100, 1, 100),
            PlannedStart = request.PlannedStart!.Value,
            PlannedEnd = request.PlannedEnd!.Value,
            HourlyCost = resource.CostPerHour,
            SubstituteForId = OperationText.Clean(request.SubstituteForId),
            SubstitutionReason = OperationText.Clean(request.SubstitutionReason),
            ConflictOverrideReason = overlapping.Count >= capacity ? OperationText.Clean(request.ConflictOverrideReason) : null,
            Remarks = OperationText.Clean(request.Remarks),
            Status = AllocationStatuses.Planned,
            ClientId = order.ClientId,
            TenantId = order.TenantId,
            CreatedBy = me?.UserName,
            CreatedAt = DateTime.UtcNow
        }, ct);

        return Results.Created($"/api/resource-allocations/{allocation.Id}", allocation);
    }

    private static async Task<IResult> ActualAsync(string id, AllocationActualRequest request, IWipStore<ResourceAllocation> store, ICurrentUserAccessor user, CancellationToken ct)
    {
        var allocation = await store.GetScopedAsync(id, user.GetCurrentUser()?.ClientId, ct);
        if (allocation is null) return Results.NotFound();

        if (request.ActualStart is { } s && request.ActualEnd is { } e && e < s)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["ActualEnd"] = ["Actual end cannot be before actual start."] });
        if (request.ProductiveHours is < 0 || request.IdleHours is < 0)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Hours"] = ["Hours cannot be negative."] });

        allocation.ActualStart = request.ActualStart ?? allocation.ActualStart;
        allocation.ActualEnd = request.ActualEnd ?? allocation.ActualEnd;
        allocation.ProductiveHours = request.ProductiveHours ?? allocation.ProductiveHours;
        allocation.IdleHours = request.IdleHours ?? allocation.IdleHours;
        allocation.Remarks = OperationText.Clean(request.Remarks) ?? allocation.Remarks;
        allocation.Status = allocation.ActualStart is not null && allocation.ActualEnd is null ? AllocationStatuses.Active : allocation.Status;
        allocation.UpdatedBy = user.GetCurrentUser()?.UserName;
        allocation.UpdatedAt = DateTime.UtcNow;
        await store.UpdateAsync(allocation.Id, allocation, ct);

        return Results.Ok(allocation);
    }

    private static async Task<IResult> ReleaseAsync(string id, IWipStore<ResourceAllocation> store, ICurrentUserAccessor user, CancellationToken ct)
    {
        var allocation = await store.GetScopedAsync(id, user.GetCurrentUser()?.ClientId, ct);
        if (allocation is null) return Results.NotFound();

        var now = DateTime.UtcNow;
        allocation.ActualEnd ??= now;
        allocation.ActualStart ??= allocation.PlannedStart < now ? allocation.PlannedStart : now;
        allocation.ProductiveHours ??= Math.Round((allocation.ActualEnd.Value - allocation.ActualStart.Value).TotalHours - (allocation.IdleHours ?? 0), 2);
        allocation.Status = AllocationStatuses.Released;
        allocation.UpdatedAt = now;
        allocation.UpdatedBy = user.GetCurrentUser()?.UserName;
        await store.UpdateAsync(allocation.Id, allocation, ct);

        return Results.Ok(allocation);
    }

    private static async Task<IResult> CancelAllocationAsync(string id, IWipStore<ResourceAllocation> store, ICurrentUserAccessor user, CancellationToken ct)
    {
        var allocation = await store.GetScopedAsync(id, user.GetCurrentUser()?.ClientId, ct);
        if (allocation is null) return Results.NotFound();
        if (allocation.ActualStart is not null) return Results.Conflict(new { message = "A started allocation is released, not cancelled." });

        allocation.Status = AllocationStatuses.Cancelled;
        allocation.UpdatedAt = DateTime.UtcNow;
        await store.UpdateAsync(allocation.Id, allocation, ct);
        return Results.Ok(allocation);
    }

    /// <summary>Utilization = productive hours ÷ available hours × 100 per resource over a window (available = hours/day × days, default 8 h).</summary>
    private static async Task<IResult> UtilizationAsync(
        IWipStore<ResourceAllocation> store, IWipStore<ResourceMaster> resources, ICurrentUserAccessor user, CancellationToken ct, DateTime? from = null, DateTime? to = null, string? resourceId = null)
    {
        var clientId = user.GetCurrentUser()?.ClientId;
        var end = to ?? DateTime.UtcNow;
        var start = from ?? end.AddDays(-7);
        if (end <= start) return Results.ValidationProblem(new Dictionary<string, string[]> { ["to"] = ["'to' must be after 'from'."] });

        var days = Math.Max(1, (end - start).TotalDays);
        var allResources = (await resources.FindAsync(resources.Scope(clientId), cancellationToken: ct))
            .Where(r => string.IsNullOrWhiteSpace(resourceId) || r.Id == resourceId || string.Equals(r.ResourceId, resourceId, StringComparison.OrdinalIgnoreCase)).ToList();
        var allocations = await store.FindAsync(store.Scope(clientId) & store.Filter.Ne(x => x.Status, AllocationStatuses.Cancelled)
            & store.Filter.Lt(x => x.PlannedStart, end) & store.Filter.Gt(x => x.PlannedEnd, start), cancellationToken: ct);

        static double Overlap(DateTime a1, DateTime a2, DateTime b1, DateTime b2) => Math.Max(0, ((a2 < b2 ? a2 : b2) - (a1 > b1 ? a1 : b1)).TotalHours);

        var rows = allResources.Select(r =>
        {
            var mine = allocations.Where(a => a.ResourceMasterId == r.Id).ToList();
            var available = (r.AvailableHoursPerDay ?? 8) * days * Math.Max(1, r.Capacity ?? 1);
            var planned = mine.Sum(a => Overlap(a.PlannedStart, a.PlannedEnd, start, end));
            var productive = mine.Sum(a => a.ProductiveHours
                ?? (a.ActualStart is { } s ? Overlap(s, a.ActualEnd ?? DateTime.UtcNow, start, end) - (a.IdleHours ?? 0) : 0));
            var idle = mine.Sum(a => a.IdleHours ?? 0);

            return new
            {
                id = r.Id,
                r.ResourceId,
                r.ResourceName,
                kind = r.ResourceType,
                r.AvailabilityStatus,
                availableHours = Math.Round(available, 1),
                plannedHours = Math.Round(planned, 1),
                productiveHours = Math.Round(Math.Max(0, productive), 1),
                idleHours = Math.Round(idle, 1),
                plannedUtilization = available > 0 ? Math.Round(100 * planned / available, 1) : (double?)null,
                utilization = available > 0 ? Math.Round(100 * Math.Max(0, productive) / available, 1) : (double?)null,
                efficiency = planned > 0 ? Math.Round(100 * Math.Max(0, productive) / planned, 1) : (double?)null,
                cost = Math.Round(mine.Sum(a => (a.HourlyCost ?? 0) * (a.ProductiveHours ?? 0)), 2),
                allocations = mine.Count
            };
        }).OrderByDescending(r => r.utilization).ToList();

        return Results.Ok(new { from = start, to = end, formula = "Productive hours ÷ Available hours × 100", efficiencyFormula = "Productive hours ÷ Planned hours × 100", resources = rows });
    }

    // ------------------------------------------------------------------ output

    private static async Task<IResult> OutputsAsync(ProductionService production, ICurrentUserAccessor user, CancellationToken ct,
        string? jobOrderId = null, string? workCenterId = null, DateTime? from = null, DateTime? to = null, int page = 1, int pageSize = 50)
    {
        var store = production.Outputs;
        var filter = Filter(store, user.GetCurrentUser()?.ClientId, jobOrderId, workCenterId, null, from, to);
        page = Math.Max(1, page);
        pageSize = pageSize is < 1 or > 500 ? 50 : pageSize;

        return Results.Ok(new
        {
            items = await store.FindAsync(filter, Builders<ProductionOutput>.Sort.Descending(x => x.CreatedAt), (page - 1) * pageSize, pageSize, ct),
            totalCount = await store.CountAsync(filter, ct),
            page,
            pageSize
        });
    }

    /// <summary>Attainment, quality yield, FPY, reject / rework / scrap rates, throughput and OEE (Not Available without machine data).</summary>
    private static async Task<IResult> MetricsAsync(ProductionService production, IJobOrderRepository orders, ICurrentUserAccessor user, CancellationToken ct,
        string? jobOrderId = null, string? workCenterId = null, string? productionLine = null, DateTime? from = null, DateTime? to = null)
    {
        var clientId = user.GetCurrentUser()?.ClientId;
        var store = production.Outputs;
        var outputs = await store.FindAsync(Filter(store, clientId, jobOrderId, workCenterId, productionLine, from, to), cancellationToken: ct);

        double? planned = null;

        if (!string.IsNullOrWhiteSpace(jobOrderId))
        {
            var (order, error) = await JobExecutionEndpoints.LoadAsync(jobOrderId, orders, user, ct);
            if (order is null) return error!;
            planned = order.PlannedQuantity;
        }

        var metrics = ProductionMetrics.Compute(outputs, planned);

        return Results.Ok(new
        {
            metrics,
            postings = outputs.Count,
            formulas = new
            {
                productionAttainment = "Actual total output ÷ Planned output × 100",
                qualityYield = "Good output ÷ Total processed × 100",
                firstPassYield = "Units passing without rework ÷ Units entering × 100",
                rejectRate = "Rejected ÷ Total processed × 100",
                reworkRate = "Rework ÷ Total processed × 100",
                scrapRate = "Scrapped ÷ Total processed × 100",
                throughput = "Good units ÷ Execution hours",
                oee = "Availability (run ÷ planned time) × Performance (ideal cycle × count ÷ run time) × Quality (good ÷ total)"
            },
            rejectReasons = outputs.SelectMany(o => o.RejectReasons).GroupBy(r => r, StringComparer.OrdinalIgnoreCase)
                .Select(g => new { reason = g.Key, postings = g.Count() }).OrderByDescending(g => g.postings)
        });
    }

    private static async Task<IResult> RecordOutputAsync(string id, RecordOutputCommand request, IJobOrderRepository orders, ProductionService production, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (order, error) = await JobExecutionEndpoints.LoadAsync(id, orders, user, ct);
        if (order is null) return error!;
        return (await production.RecordAsync(order, request, JobExecutionEndpoints.Ctx(user), ct)).ToResult();
    }

    private static async Task<IResult> OutputPostingAsync(string outputId, PostingRequest request, ProductionService production, ICurrentUserAccessor user, CancellationToken ct)
    {
        var output = await production.Outputs.GetScopedAsync(outputId, user.GetCurrentUser()?.ClientId, ct);
        if (output is null) return Results.NotFound();

        var allowed = new[] { "Pending", "Posted", "Rejected" };
        var status = allowed.FirstOrDefault(s => string.Equals(s, request.Status?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (status is null) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Status"] = [$"Status must be one of: {string.Join(", ", allowed)}."] });

        output.PostingStatus = status;
        output.Remarks = OperationText.Clean(request.Message) ?? output.Remarks;
        output.UpdatedAt = DateTime.UtcNow;
        output.UpdatedBy = user.GetCurrentUser()?.UserName;
        await production.Outputs.UpdateAsync(output.Id, output, ct);
        return Results.Ok(output);
    }

    private static FilterDefinition<ProductionOutput> Filter(IWipStore<ProductionOutput> store, string? clientId, string? jobOrderId, string? workCenterId,
        string? productionLine, DateTime? from, DateTime? to)
    {
        var f = store.Filter;
        var filter = store.Scope(clientId);
        if (!string.IsNullOrWhiteSpace(jobOrderId)) filter &= f.Eq(x => x.JobOrderId, jobOrderId.Trim());
        if (!string.IsNullOrWhiteSpace(workCenterId)) filter &= f.Eq(x => x.WorkCenterId, workCenterId.Trim());
        if (!string.IsNullOrWhiteSpace(productionLine)) filter &= f.Eq(x => x.ProductionLine, productionLine.Trim());
        if (from is { } a) filter &= f.Gte(x => x.CreatedAt, a);
        if (to is { } b) filter &= f.Lt(x => x.CreatedAt, b);
        return filter;
    }

    // ------------------------------------------------------------------ issues & delays

    private static async Task<IResult> IssuesAsync(IssueService service, ICurrentUserAccessor user, CancellationToken ct,
        string? jobOrderId = null, string? status = null, string? source = null, bool openOnly = false, bool activeDelaysOnly = false, int page = 1, int pageSize = 50)
    {
        var store = service.Issues;
        var f = store.Filter;
        var filter = store.Scope(user.GetCurrentUser()?.ClientId) & f.Or(f.Ne(x => x.JobOrderId, null), f.Ne(x => x.IssueSource, null));
        if (!string.IsNullOrWhiteSpace(jobOrderId)) filter &= f.Eq(x => x.JobOrderId, jobOrderId.Trim());
        if (!string.IsNullOrWhiteSpace(status)) filter &= f.Eq(x => x.Status, status.Trim());
        if (!string.IsNullOrWhiteSpace(source)) filter &= f.Eq(x => x.IssueSource, source.Trim());
        if (openOnly) filter &= f.Nin(x => x.Status, IssueStatuses.Done);
        if (activeDelaysOnly) filter &= f.Ne(x => x.DelayStart, null) & f.Eq(x => x.DelayEnd, null);

        page = Math.Max(1, page);
        pageSize = pageSize is < 1 or > 500 ? 50 : pageSize;
        var now = DateTime.UtcNow;

        var items = await store.FindAsync(filter, Builders<IssueMaster>.Sort.Descending(x => x.DetectedAt), (page - 1) * pageSize, pageSize, ct);

        return Results.Ok(new
        {
            items = items.Select(i => new
            {
                issue = i,
                isOverdue = i.DueAt is { } due && due < now && !IssueStatuses.Done.Contains(i.Status),
                currentDelayMinutes = i.DelayStart is { } s ? Math.Round(((i.DelayEnd ?? now) - s).TotalMinutes, 1) : (double?)null
            }),
            totalCount = await store.CountAsync(filter, ct),
            page,
            pageSize
        });
    }

    /// <summary>Total = Open + In Progress + Resolved + Closed (+ other); overdue, active delays and SLA compliance are separate measures.</summary>
    private static async Task<IResult> IssueSummaryAsync(IssueService service, ICurrentUserAccessor user, CancellationToken ct)
    {
        var store = service.Issues;
        var all = await store.FindAsync(store.Scope(user.GetCurrentUser()?.ClientId) & store.Filter.Or(store.Filter.Ne(x => x.JobOrderId, null), store.Filter.Ne(x => x.IssueSource, null)), cancellationToken: ct);
        var now = DateTime.UtcNow;
        var withDue = all.Where(i => i.DueAt is not null && IssueStatuses.Done.Contains(i.Status)).ToList();

        string Bucket(IssueMaster i) => i.Status switch
        {
            IssueStatuses.Open or IssueStatuses.InProgress or IssueStatuses.Resolved or IssueStatuses.Closed => i.Status!,
            _ => "Other"
        };

        return Results.Ok(new
        {
            total = all.Count,
            byStatus = all.GroupBy(Bucket).ToDictionary(g => g.Key, g => g.Count()),
            overdue = all.Count(i => i.DueAt is { } d && d < now && !IssueStatuses.Done.Contains(i.Status)),
            activeDelays = all.Count(i => i.DelayStart is not null && i.DelayEnd is null),
            totalDelayMinutes = Math.Round(all.Where(i => i.DelayStart is not null).Sum(i => ((i.DelayEnd ?? now) - i.DelayStart!.Value).TotalMinutes), 1),
            averageResolutionMinutes = all.Where(i => i.ClosedDate is not null && i.DetectedAt is not null).Select(i => (i.ClosedDate!.Value - i.DetectedAt!.Value).TotalMinutes)
                .DefaultIfEmpty().Average() is var avg && avg > 0 ? Math.Round(avg, 1) : (double?)null,
            slaCompliance = withDue.Count == 0 ? (double?)null : Math.Round(100.0 * withDue.Count(i => i.ClosedDate <= i.DueAt) / withDue.Count, 1),
            bySource = all.GroupBy(i => i.IssueSource ?? "Manual").ToDictionary(g => g.Key, g => g.Count()),
            byRootCause = all.Where(i => i.RootCauseCategory is not null).GroupBy(i => i.RootCauseCategory!).ToDictionary(g => g.Key, g => g.Count())
        });
    }

    private static async Task<IResult> CreateIssueAsync(CreateIssueRequest request, IssueService service, IJobOrderRepository orders, IWipStore<WipItem> wipItems,
        ICurrentUserAccessor user, CancellationToken ct)
    {
        WipItem? wipItem = null;
        if (OperationText.Clean(request.WipItemId) is { } wipKey)
        {
            var f = wipItems.Filter;
            wipItem = await wipItems.FirstOrDefaultAsync(wipItems.Scope(user.GetCurrentUser()?.ClientId)
                & (MongoDB.Bson.ObjectId.TryParse(wipKey, out _) ? f.Eq(x => x.Id, wipKey) : f.Eq(x => x.WipItemNo, wipKey)), cancellationToken: ct);
            if (wipItem is null) return Results.NotFound(new { message = $"WIP item {wipKey} not found." });
            request = request with
            {
                JobOrderId = request.JobOrderId ?? wipItem.JobOrderId, StageNo = request.StageNo ?? wipItem.CurrentStageNo,
                StationId = request.StationId ?? wipItem.CurrentStationId, CarrierId = request.CarrierId ?? wipItem.CarrierId
            };
        }

        if (OperationText.Clean(request.Title) is not { } title) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Title"] = ["Title is required."] });

        JobOrder? order = null;
        if (OperationText.Clean(request.JobOrderId) is { } jobId)
        {
            (order, var error) = await JobExecutionEndpoints.LoadAsync(jobId, orders, user, ct);
            if (order is null) return error!;
        }

        var me = user.GetCurrentUser();
        var (issue, _) = await service.RaiseAsync(order, me?.ClientId, me?.TenantId, new RaiseIssueCommand(title, request.IssueType, request.Description, request.Severity,
            request.Priority, "Manual", null, request.StageNo, request.StationId, request.LocationId, request.AssetId, request.EstimatedDelayMinutes, request.StartsDelay ?? false,
            request.AssignedOwner, request.MaterialShortageItem, request.AffectedQuantity, request.EvidenceUrls, null, request.ResolutionSlaMinutes), JobExecutionEndpoints.Ctx(user), ct);

        if (request.MaintenanceWorkOrderId is not null || request.InspectionFindingId is not null || wipItem is not null || request.CarrierId is not null)
        {
            issue.MaintenanceWorkOrderId = OperationText.Clean(request.MaintenanceWorkOrderId);
            issue.InspectionFindingId = OperationText.Clean(request.InspectionFindingId);
            issue.WipItemId = wipItem?.Id;
            issue.CarrierId = OperationText.Clean(request.CarrierId);
            await service.Issues.UpdateAsync(issue.Id, issue, ct);
        }

        if (wipItem is not null)
        {
            await wipItems.UpdateManyAsync(wipItems.Filter.Eq(x => x.Id, wipItem.Id), MongoDB.Driver.Builders<WipItem>.Update.Set(x => x.IssueId, issue.Id), ct);
        }

        return Results.Created($"/api/wip-issues/{issue.Id}", issue);
    }

    private static async Task<IResult> AssignIssueAsync(string id, AssignIssueRequest request, IssueService service, ICurrentUserAccessor user, CancellationToken ct)
    {
        var issue = await service.Issues.GetScopedAsync(id, user.GetCurrentUser()?.ClientId, ct);
        if (issue is null) return Results.NotFound();

        issue.AssignedOwner = OperationText.Clean(request.AssignedOwner) ?? issue.AssignedOwner;
        if (OperationText.Clean(request.Status) is { } status && !IssueStatuses.Done.Contains(status)) issue.Status = status;

        if (request.DelayEnd is { } end && issue.DelayStart is { } start)
        {
            if (end < start) return Results.ValidationProblem(new Dictionary<string, string[]> { ["DelayEnd"] = ["Delay end cannot be before delay start."] });
            issue.DelayEnd = end;
            issue.ActualDelayMinutes = Math.Round((end - start).TotalMinutes, 1);
        }

        issue.UpdatedBy = user.GetCurrentUser()?.UserName;
        issue.UpdatedAt = DateTime.UtcNow;
        await service.Issues.UpdateAsync(issue.Id, issue, ct);
        return Results.Ok(issue);
    }

    private static async Task<IResult> ResolveIssueAsync(string id, ResolveIssueRequest request, IssueService service, ICurrentUserAccessor user, CancellationToken ct)
    {
        var issue = await service.Issues.GetScopedAsync(id, user.GetCurrentUser()?.ClientId, ct);
        if (issue is null) return Results.NotFound();
        if (IssueStatuses.Done.Contains(issue.Status)) return Results.Conflict(new { message = $"{issue.IssueId} is already {issue.Status}." });
        if (OperationText.Clean(request.CorrectiveAction) is null && OperationText.Clean(request.Remarks) is null)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["CorrectiveAction"] = ["Describe the corrective action or resolution."] });

        return Results.Ok(await service.ResolveAsync(issue, request.RootCauseCategory, request.RootCause, request.CorrectiveAction, request.Remarks, request.VerifiedBy,
            JobExecutionEndpoints.Ctx(user), ct));
    }

    private static async Task<IResult> ReopenIssueAsync(string id, ReopenIssueRequest request, IssueService service, ICurrentUserAccessor user, CancellationToken ct)
    {
        var issue = await service.Issues.GetScopedAsync(id, user.GetCurrentUser()?.ClientId, ct);
        if (issue is null) return Results.NotFound();
        if (OperationText.Clean(request.Reason) is not { } reason) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Reason"] = ["Give a reason."] });
        if (!IssueStatuses.Done.Contains(issue.Status)) return Results.Conflict(new { message = $"{issue.IssueId} is still open." });

        return Results.Ok(await service.ReopenAsync(issue, reason, JobExecutionEndpoints.Ctx(user), ct));
    }

    // ------------------------------------------------------------------ progress log

    /// <summary>
    /// The Progress Log as generated by the execution engine: events across jobs, with the job title always read from the
    /// Job Order by id (never typed in separately), previous / new progress, source, device and timestamps.
    /// </summary>
    private static async Task<IResult> ProgressFeedAsync(
        IWipStore<JobExecutionEvent> events, IJobOrderRepository orders, ICurrentUserAccessor user, CancellationToken ct,
        string? jobOrderId = null, string? eventType = null, string? source = null, DateTime? from = null, DateTime? to = null, int page = 1, int pageSize = 50, string? stationId = null)
    {
        var f = events.Filter;
        var filter = events.Scope(user.GetCurrentUser()?.ClientId);
        if (!string.IsNullOrWhiteSpace(jobOrderId)) filter &= f.Eq(x => x.JobOrderId, jobOrderId.Trim());
        if (!string.IsNullOrWhiteSpace(eventType)) filter &= f.Eq(x => x.EventType, eventType.Trim());
        if (!string.IsNullOrWhiteSpace(source)) filter &= f.Eq(x => x.Source, EventSources.Normalize(source));
        if (!string.IsNullOrWhiteSpace(stationId)) filter &= f.Eq(x => x.StationId, stationId.Trim());
        if (from is { } a) filter &= f.Gte(x => x.EventTime, a);
        if (to is { } b) filter &= f.Lt(x => x.EventTime, b);

        page = Math.Max(1, page);
        pageSize = pageSize is < 1 or > 500 ? 50 : pageSize;

        var list = await events.FindAsync(filter, Builders<JobExecutionEvent>.Sort.Descending(x => x.EventTime), (page - 1) * pageSize, pageSize, ct);
        var titles = new Dictionary<string, (string? Name, string? Process, string Health)>();
        var now = DateTime.UtcNow;

        foreach (var id in list.Select(e => e.JobOrderId).Where(i => i is not null).Distinct())
        {
            var order = await orders.GetByIdAsync(id!, ct);
            titles[id!] = (order?.JobName, order?.ProcessCode, order is null ? "Unknown" : JobExecutionService.HealthOf(order, now));
        }

        return Results.Ok(new
        {
            items = list.Select(e => new
            {
                e.Id,
                e.JobOrderId,
                e.JobOrderNo,
                jobTitle = e.JobOrderId is not null && titles.TryGetValue(e.JobOrderId, out var t) ? t.Name : null,
                process = e.JobOrderId is not null && titles.TryGetValue(e.JobOrderId, out var p) ? p.Process : null,
                scheduleHealth = e.JobOrderId is not null && titles.TryGetValue(e.JobOrderId, out var h) ? h.Health : null,
                e.EventType,
                e.StageNo,
                e.StageName,
                e.FromState,
                e.ToState,
                e.PreviousProgress,
                e.NewProgress,
                e.Quantity,
                e.Source,
                e.DeviceId,
                e.DeviceEventId,
                e.StationId,
                e.EventTime,
                e.ReceivedTime,
                e.PerformedBy,
                e.Reason,
                e.Remarks,
                e.EvidenceUrls
            }),
            totalCount = await events.CountAsync(filter, ct),
            page,
            pageSize
        });
    }
}
