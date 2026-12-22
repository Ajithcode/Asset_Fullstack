using A360.Security;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories.Operations;
using static A360.Wip.Api.Endpoints.WipScreenSupport;

namespace A360.Wip.Api.Endpoints;

public sealed record ResourceLeaveRequest(DateTime? From, DateTime? To, string? Reason, string? Reference);

/// <summary>
/// Resources screen: the 7-day schedule strip (Available / Assigned / On Leave / In Maintenance per day), current
/// allocations, and leave / maintenance blocks. Blocks are the same records Job Planning checks for "resource
/// unavailable" conflicts, so leave booked here shows on the planning board.
/// </summary>
public static class ResourceScheduleEndpoints
{
    public static readonly string[] BlockReasons = ["Leave", "Maintenance"];

    public static IEndpointRouteBuilder MapResourceScheduleEndpoints(this IEndpointRouteBuilder routes)
    {
        var g = routes.MapGroup("/api/resource-masters").WithTags("ResourceMasters");
        g.MapGet("/{id}/schedule", ScheduleAsync).WithName("GetResourceSchedule");
        g.MapGet("/{id}/allocations", AllocationsAsync).WithName("GetResourceCurrentAllocations");
        g.MapGet("/{id}/leaves", LeavesAsync).WithName("GetResourceLeaves");
        g.MapPost("/{id}/leaves", AddLeaveAsync).WithName("AddResourceLeave");
        g.MapDelete("/{id}/leaves/{leaveId}", DeleteLeaveAsync).WithName("DeleteResourceLeave");
        return routes;
    }

    private static async Task<IResult> ScheduleAsync(string id, IWipStore<ResourceMaster> resources, IWipStore<ResourceBlock> blocks, IWipStore<ResourceAllocation> allocations,
        ICurrentUserAccessor user, CancellationToken ct, DateTime? from = null, int? days = null)
    {
        var resource = await ScopedAsync(resources, id, user, ct);
        if (resource is null) return NotFound("Resource");
        var start = (Utc(from) ?? DateTime.UtcNow).Date;
        var count = Math.Clamp(days ?? 7, 1, 62);
        var end = start.AddDays(count);
        var myBlocks = await blocks.FindAsync(blocks.Scope(Client(user)) & blocks.Filter.Eq(b => b.ResourceId, resource.Id)
            & blocks.Filter.Lt(b => b.From, end) & blocks.Filter.Gt(b => b.To, start), cancellationToken: ct);
        var myAllocations = await OpenAllocationsAsync(allocations, resource.Id, user, ct, start, end);

        var schedule = Enumerable.Range(0, count).Select(n =>
        {
            var day = DateTime.SpecifyKind(start.AddDays(n), DateTimeKind.Utc);
            var next = day.AddDays(1);
            var block = myBlocks.FirstOrDefault(b => b.From < next && b.To > day);
            var jobs = myAllocations.Where(a => a.PlannedStart < next && a.PlannedEnd > day).ToList();
            var state = block is not null ? (block.Reason == "Leave" ? "On Leave" : "In Maintenance") : jobs.Count > 0 ? "Assigned" : "Available";
            return new
            {
                date = day,
                day = day.ToString("ddd"),
                state,
                reason = block?.Reference,
                jobs = jobs.Select(a => a.JobOrderNo).Distinct().ToList(),
                allocationPercent = Math.Min(100, jobs.Sum(a => a.AllocationPercent))
            };
        }).ToList();
        return Results.Ok(new { resourceId = resource.Id, code = resource.ResourceId, resourceName = resource.ResourceName, from = start, days = count, schedule });
    }

    private static async Task<List<ResourceAllocation>> OpenAllocationsAsync(IWipStore<ResourceAllocation> allocations, string resourceId, ICurrentUserAccessor user,
        CancellationToken ct, DateTime? from = null, DateTime? to = null)
    {
        var filter = allocations.Scope(Client(user)) & allocations.Filter.Eq(a => a.ResourceMasterId, resourceId) & allocations.Filter.In(a => a.Status, AllocationStatuses.Open);
        if (from is { } f) filter &= allocations.Filter.Gt(a => a.PlannedEnd, f);
        if (to is { } t) filter &= allocations.Filter.Lt(a => a.PlannedStart, t);
        return await allocations.FindAsync(filter, cancellationToken: ct);
    }

    /// <summary>The resource's "Current Allocation" table: open allocations with job, task and allocation %.</summary>
    private static async Task<IResult> AllocationsAsync(string id, IWipStore<ResourceMaster> resources, IWipStore<ResourceAllocation> allocations, ICurrentUserAccessor user,
        CancellationToken ct)
    {
        var resource = await ScopedAsync(resources, id, user, ct);
        if (resource is null) return NotFound("Resource");
        var rows = (await OpenAllocationsAsync(allocations, resource.Id, user, ct)).OrderBy(a => a.PlannedStart).Select(a => new
        {
            id = a.Id, a.JobOrderId, a.JobOrderNo, a.StageNo, task = a.TaskName ?? (a.StageNo is { } s ? $"Stage {s}" : null), a.AllocationPercent,
            a.PlannedStart, a.PlannedEnd, a.ActualStart, a.ActualEnd, status = a.Status
        }).ToList();
        return Results.Ok(new { items = rows, totalAllocationPercent = Math.Min(100, rows.Sum(r => r.AllocationPercent)) });
    }

    private static async Task<IResult> LeavesAsync(string id, IWipStore<ResourceMaster> resources, IWipStore<ResourceBlock> blocks, ICurrentUserAccessor user, CancellationToken ct,
        bool? upcomingOnly = null)
    {
        var resource = await ScopedAsync(resources, id, user, ct);
        if (resource is null) return NotFound("Resource");
        var filter = blocks.Scope(Client(user)) & blocks.Filter.Eq(b => b.ResourceId, resource.Id);
        if (upcomingOnly == true) filter &= blocks.Filter.Gt(b => b.To, DateTime.UtcNow);
        var rows = (await blocks.FindAsync(filter, cancellationToken: ct)).OrderBy(b => b.From)
            .Select(b => new { id = b.Id, b.From, b.To, b.Reason, b.Reference, days = Math.Round((b.To - b.From).TotalDays, 1) });
        return Results.Ok(rows);
    }

    private static async Task<IResult> AddLeaveAsync(string id, ResourceLeaveRequest request, IWipStore<ResourceMaster> resources, IWipStore<ResourceBlock> blocks,
        IWipStore<ResourceAllocation> allocations, ICurrentUserAccessor user, CancellationToken ct)
    {
        var resource = await ScopedAsync(resources, id, user, ct);
        if (resource is null) return NotFound("Resource");
        var errors = new Dictionary<string, string[]>();
        if (request.From is null) errors["From"] = ["From is required."];
        if (request.To is null) errors["To"] = ["To is required."];
        // A whole-day leave given as dates only (To = From at midnight) covers the full day.
        var to = request.To is { } rt ? Utc(rt) : (DateTime?)null;
        if (request.From is { } rf && to == Utc(rf) && to.Value.TimeOfDay == TimeSpan.Zero) to = to.Value.AddDays(1);
        if (request.From is { } f && to is { } t && t <= Utc(f)) errors["To"] = ["To must be after From."];
        var reason = OneOf(BlockReasons, request.Reason ?? "Leave");
        if (reason is null) errors["Reason"] = ["Reason must be Leave or Maintenance."];
        if (errors.Count > 0) return Invalid(errors);

        var from = Utc(request.From!.Value);
        var until = to!.Value;
        var overlap = await blocks.FirstOrDefaultAsync(blocks.Scope(Client(user)) & blocks.Filter.Eq(b => b.ResourceId, resource.Id)
            & blocks.Filter.Lt(b => b.From, until) & blocks.Filter.Gt(b => b.To, from), cancellationToken: ct);
        if (overlap is not null) return Conflict($"{resource.ResourceName} already has {overlap.Reason.ToLowerInvariant()} from {overlap.From:dd-MMM HH:mm} to {overlap.To:dd-MMM HH:mm}.");

        var block = Stamp(new ResourceBlock { ResourceId = resource.Id, ResourceName = resource.ResourceName, From = from, To = until, Reason = reason!, Reference = Clean(request.Reference) }, user);
        await blocks.CreateAsync(block, ct);
        var clashes = await OpenAllocationsAsync(allocations, resource.Id, user, ct, from, until);
        return Results.Created($"/api/resource-masters/{resource.Id}/leaves/{block.Id}", new
        {
            id = block.Id, block.From, block.To, block.Reason, block.Reference,
            conflictingAllocations = clashes.Select(a => new { a.Id, a.JobOrderNo, a.PlannedStart, a.PlannedEnd }),
            warning = clashes.Count > 0 ? $"{resource.ResourceName} is allocated to {string.Join(", ", clashes.Select(a => a.JobOrderNo).Distinct())} in this period; reassign or substitute." : null
        });
    }

    private static async Task<IResult> DeleteLeaveAsync(string id, string leaveId, IWipStore<ResourceBlock> blocks, ICurrentUserAccessor user, CancellationToken ct)
    {
        var block = await ScopedAsync(blocks, leaveId, user, ct);
        if (block is null || block.ResourceId != id) return NotFound("Leave");
        await SoftDeleteAsync(blocks, block, user, ct);
        return Results.NoContent();
    }
}
