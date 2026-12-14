using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using A360.Security;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using MongoDB.Driver;

namespace A360.Wip.Api.Endpoints;

/// <param name="AllocatedTo">Null: until released.</param>
public sealed record CreateWipAllocationRequest(
    string? AssetId, string? AssetName, string? JobId, string? ProjectId, string? WorkOrderRef, string? Purpose,
    DateTime? AllocatedFrom, DateTime? AllocatedTo, string? ClientId);

public sealed record UpdateWipAllocationRequest(DateTime? AllocatedFrom, DateTime? AllocatedTo, string? Purpose, string? WorkOrderRef);

public sealed record ReleaseWipAllocationRequest(DateTime? ReleasedAt, string? Remarks);

public sealed record WipAllocationResponse(
    string Id, string AllocationNumber, string AssetId, string? AssetName, string? JobId, string? ProjectId, string? WorkOrderRef,
    string? Purpose, DateTime AllocatedFrom, DateTime? AllocatedTo, string? Status, DateTime? ReleasedAt, string? ReleasedBy,
    string? ReleaseRemarks, DateTime? CreatedAt, string? CreatedBy)
{
    public static WipAllocationResponse FromEntity(WipAssetAllocation x) => new(x.Id, x.AllocationNumber, x.AssetId, x.AssetName, x.JobId,
        x.ProjectId, x.WorkOrderRef, x.Purpose, x.AllocatedFrom, x.AllocatedTo, x.Status, x.ReleasedAt, x.ReleasedBy, x.ReleaseRemarks,
        x.CreatedAt, x.CreatedBy);
}

/// <summary>
/// Assets allocated to jobs and projects. An active allocation makes the asset unavailable to Movement &amp; Custody
/// (check-out, reservation, movement) for its period. One active allocation per asset at a time.
/// </summary>
public static class WipAllocationEndpoints
{
    private const string EntityName = "WipAssetAllocation";

    public static RouteGroupBuilder MapWipAllocationEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/wip-allocations").WithTags("WipAllocations");
        group.MapGet("", GetAllAsync).WithName("GetWipAllocations");
        group.MapGet("/asset/{assetId}/active", GetActiveForAssetAsync).WithName("GetActiveWipAllocationsForAsset");
        group.MapGet("/{id}", GetByIdAsync).WithName("GetWipAllocationById");
        group.MapPost("", CreateAsync).WithName("CreateWipAllocation");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateWipAllocation");
        group.MapPost("/{id}/release", ReleaseAsync).WithName("ReleaseWipAllocation");
        return group;
    }

    private static async Task<IResult> GetAllAsync(
        string? assetId, string? jobId, string? projectId, string? status, IWipAssetAllocationRepository repository,
        ICurrentUserAccessor currentUser, CancellationToken cancellationToken) =>
        Results.Ok((await repository.SearchAsync(new WipAllocationFilter(assetId, jobId, projectId, status, currentUser.GetCurrentUser()?.ClientId), cancellationToken))
            .Select(WipAllocationResponse.FromEntity));

    private static async Task<IResult> GetActiveForAssetAsync(string assetId, IWipAssetAllocationRepository repository, CancellationToken cancellationToken) =>
        Results.Ok((await repository.GetActiveOverlappingAsync(assetId.Trim(), DateTime.UtcNow, null, null, cancellationToken))
            .Select(WipAllocationResponse.FromEntity));

    private static async Task<IResult> GetByIdAsync(string id, IWipAssetAllocationRepository repository, CancellationToken cancellationToken) =>
        await LoadAsync(id, repository, cancellationToken) is { } allocation ? Results.Ok(WipAllocationResponse.FromEntity(allocation)) : Results.NotFound();

    private static async Task<IResult> CreateAsync(
        CreateWipAllocationRequest request, IWipAssetAllocationRepository repository, IJobOrderRepository jobs, IProjectRepository projects,
        INumberingService numbering, ICurrentUserAccessor currentUser, IEventLogger eventLogger, IMongoDatabase database,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var from = Utc(request.AllocatedFrom) ?? now;
        var to = Utc(request.AllocatedTo);
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.AssetId)) errors["AssetId"] = ["AssetId is required"];
        if (string.IsNullOrWhiteSpace(request.JobId) && string.IsNullOrWhiteSpace(request.ProjectId)) errors["JobId"] = ["Give the job or the project"];
        if (to is { } end && end <= from) errors["AllocatedTo"] = ["AllocatedTo must be after AllocatedFrom"];
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var jobId = request.JobId?.Trim();
        var projectId = request.ProjectId?.Trim();
        if (!string.IsNullOrEmpty(jobId))
        {
            var job = await database.GetCollection<JobOrder>(JobOrderRepository.CollectionName)
                .Find(x => x.JobOrderNo == jobId && x.IsDeleted != true).FirstOrDefaultAsync(cancellationToken);
            if (job is null)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["JobId"] = [$"Job {jobId} not found"] });
            }

            projectId ??= job.ProjectId;
        }

        if (!string.IsNullOrEmpty(projectId) && await projects.GetByCodeAsync(projectId, cancellationToken) is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["ProjectId"] = [$"Project {projectId} not found"] });
        }

        var assetId = request.AssetId!.Trim();
        if ((await repository.GetActiveOverlappingAsync(assetId, from, to, null, cancellationToken)).FirstOrDefault() is { } clash)
        {
            return Results.Conflict(new
            {
                message = $"{assetId} is already allocated ({clash.AllocationNumber}, {clash.JobId ?? clash.ProjectId}) from {clash.AllocatedFrom:dd MMM yyyy HH:mm} UTC"
                          + (clash.AllocatedTo is { } until ? $" to {until:dd MMM yyyy HH:mm} UTC" : " until released")
            });
        }

        var user = currentUser.GetCurrentUser();
        var clientId = user?.ClientId is { Length: > 0 } own ? own : request.ClientId;
        var allocation = await repository.CreateAsync(new WipAssetAllocation
        {
            AllocationNumber = await numbering.NextAsync(ProjectEndpoints.Module, "Asset Allocation",
                new NumberingDefault("wip_asset_allocation_number", n => $"ALC-{n:000000}"), clientId, cancellationToken),
            AssetId = assetId,
            AssetName = request.AssetName?.Trim(),
            JobId = string.IsNullOrEmpty(jobId) ? null : jobId,
            ProjectId = string.IsNullOrEmpty(projectId) ? null : projectId,
            WorkOrderRef = request.WorkOrderRef?.Trim(),
            Purpose = request.Purpose?.Trim(),
            AllocatedFrom = from,
            AllocatedTo = to,
            Status = WipAllocationStatus.Active,
            ClientId = clientId,
            CreatedAt = now,
            CreatedBy = user?.UserName
        }, cancellationToken);

        await eventLogger.LogAsync(EntityName, allocation.Id, $"{allocation.AllocationNumber}: {assetId} → {allocation.JobId ?? allocation.ProjectId}",
            EventAction.Created, cancellationToken);
        return Results.Created($"/api/wip-allocations/{allocation.Id}", WipAllocationResponse.FromEntity(allocation));
    }

    private static async Task<IResult> UpdateAsync(
        string id, UpdateWipAllocationRequest request, IWipAssetAllocationRepository repository, ICurrentUserAccessor currentUser,
        IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var allocation = await LoadAsync(id, repository, cancellationToken);
        if (allocation is null)
        {
            return Results.NotFound();
        }

        if (allocation.Status != WipAllocationStatus.Active)
        {
            return Results.Conflict(new { message = "A released allocation cannot be changed." });
        }

        var from = Utc(request.AllocatedFrom) ?? allocation.AllocatedFrom;
        var to = request.AllocatedTo is null ? allocation.AllocatedTo : Utc(request.AllocatedTo);
        if (to is { } end && end <= from)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["AllocatedTo"] = ["AllocatedTo must be after AllocatedFrom"] });
        }

        if ((await repository.GetActiveOverlappingAsync(allocation.AssetId, from, to, allocation.Id, cancellationToken)).FirstOrDefault() is { } clash)
        {
            return Results.Conflict(new { message = $"{allocation.AssetId} is already allocated in that period ({clash.AllocationNumber})" });
        }

        allocation.AllocatedFrom = from;
        allocation.AllocatedTo = to;
        allocation.Purpose = request.Purpose?.Trim() ?? allocation.Purpose;
        allocation.WorkOrderRef = request.WorkOrderRef?.Trim() ?? allocation.WorkOrderRef;
        allocation.UpdatedAt = DateTime.UtcNow;
        allocation.UpdatedBy = currentUser.GetCurrentUser()?.UserName;
        await repository.UpdateAsync(allocation.Id, allocation, cancellationToken);
        await eventLogger.LogAsync(EntityName, allocation.Id, allocation.AllocationNumber, EventAction.Updated, cancellationToken);
        return Results.Ok(WipAllocationResponse.FromEntity(allocation));
    }

    /// <summary>Ends the allocation: the asset is available to Movement &amp; Custody again.</summary>
    private static async Task<IResult> ReleaseAsync(
        string id, ReleaseWipAllocationRequest? request, IWipAssetAllocationRepository repository, ICurrentUserAccessor currentUser,
        IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var allocation = await LoadAsync(id, repository, cancellationToken);
        if (allocation is null)
        {
            return Results.NotFound();
        }

        if (allocation.Status != WipAllocationStatus.Active)
        {
            return Results.Conflict(new { message = "The allocation is already released." });
        }

        var now = DateTime.UtcNow;
        var at = Utc(request?.ReleasedAt) ?? now;
        if (at > now.AddMinutes(5) || at < allocation.AllocatedFrom)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["ReleasedAt"] = ["ReleasedAt must be between the allocation start and now"] });
        }

        allocation.Status = WipAllocationStatus.Released;
        allocation.ReleasedAt = at;
        allocation.ReleasedBy = currentUser.GetCurrentUser()?.UserName;
        allocation.ReleaseRemarks = request?.Remarks?.Trim();
        allocation.UpdatedAt = now;
        allocation.UpdatedBy = allocation.ReleasedBy;
        await repository.UpdateAsync(allocation.Id, allocation, cancellationToken);
        await eventLogger.LogAsync(EntityName, allocation.Id, $"{allocation.AllocationNumber}: Released", EventAction.Updated, cancellationToken);
        return Results.Ok(WipAllocationResponse.FromEntity(allocation));
    }

    private static async Task<WipAssetAllocation?> LoadAsync(string id, IWipAssetAllocationRepository repository, CancellationToken cancellationToken) =>
        MongoObjectId.IsValid(id) && await repository.GetByIdAsync(id, cancellationToken) is { IsDeleted: false } allocation ? allocation : null;

    private static DateTime? Utc(DateTime? value) =>
        value is { } at ? DateTime.SpecifyKind(at, at.Kind == DateTimeKind.Unspecified ? DateTimeKind.Utc : at.Kind).ToUniversalTime() : null;
}
