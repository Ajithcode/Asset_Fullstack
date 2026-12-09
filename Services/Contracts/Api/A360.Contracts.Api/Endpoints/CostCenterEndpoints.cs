using A360.Contracts.Api.Erp;
using A360.Contracts.Domain.Entities;
using A360.Contracts.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.Contracts.Api.Endpoints;

public sealed record SaveCostCenterRequest(string? Code, string? Name, string? Company, bool? IsActive, string? ClientId);

public sealed record CostCenterResponse(string Id, string Code, string Name, string? Company, bool IsActive, string Source, DateTime? SyncedAt)
{
    public static CostCenterResponse FromEntity(CostCenter x) => new(x.Id, x.Code, x.Name, x.Company, x.IsActive, x.Source, x.SyncedAt);
}

/// <summary>Cost centers: synced from the ERP (read only here) or kept by hand when there is no ERP list.</summary>
public static class CostCenterEndpoints
{
    public static RouteGroupBuilder MapCostCenterEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/cost-centers").WithTags("CostCenters");
        group.MapGet("", GetAllAsync).WithName("GetCostCenters");
        group.MapGet("/{code}", GetByCodeAsync).WithName("GetCostCenterByCode");
        group.MapPost("", CreateAsync).WithName("CreateCostCenter");
        group.MapPut("/{code}", UpdateAsync).WithName("UpdateCostCenter");
        group.MapPost("/sync", SyncAsync).WithName("SyncCostCentersFromErp");
        return group;
    }

    private static string? ClientOf(ICurrentUserAccessor currentUser, string? requested = null) =>
        currentUser.GetCurrentUser()?.ClientId is { Length: > 0 } own ? own : requested;

    private static async Task<IResult> GetAllAsync(bool? active, ICostCenterRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken) =>
        Results.Ok((await repository.SearchAsync(active, ClientOf(currentUser), cancellationToken)).Select(CostCenterResponse.FromEntity));

    private static async Task<IResult> GetByCodeAsync(string code, ICostCenterRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken) =>
        await repository.GetByCodeAsync(code, ClientOf(currentUser), cancellationToken) is { } costCenter
            ? Results.Ok(CostCenterResponse.FromEntity(costCenter))
            : Results.NotFound();

    private static async Task<IResult> CreateAsync(
        SaveCostCenterRequest request, ICostCenterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Code) || request.Code.Trim().Length > 50) errors["Code"] = ["Code is required (at most 50 characters)"];
        if (string.IsNullOrWhiteSpace(request.Name)) errors["Name"] = ["Name is required"];
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var clientId = ClientOf(currentUser, request.ClientId);
        if (await repository.GetByCodeAsync(request.Code!, clientId, cancellationToken) is not null)
        {
            return Results.Conflict(new { message = $"Cost center {request.Code!.Trim()} already exists." });
        }

        var costCenter = await repository.CreateAsync(new CostCenter
        {
            Code = request.Code!.Trim(),
            Name = request.Name!.Trim(),
            Company = request.Company?.Trim(),
            IsActive = request.IsActive ?? true,
            Source = CostCenterSources.Manual,
            ClientId = clientId,
            Status = "Active",
            CreatedAt = DateTime.UtcNow,
            CreatedBy = currentUser.GetCurrentUser()?.UserName
        }, cancellationToken);
        await eventLogger.LogAsync("CostCenter", costCenter.Id, costCenter.Code, EventAction.Created, cancellationToken);
        return Results.Created($"/api/cost-centers/{costCenter.Code}", CostCenterResponse.FromEntity(costCenter));
    }

    private static async Task<IResult> UpdateAsync(
        string code, SaveCostCenterRequest request, ICostCenterRepository repository, ICurrentUserAccessor currentUser,
        IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var costCenter = await repository.GetByCodeAsync(code, ClientOf(currentUser), cancellationToken);
        if (costCenter is null)
        {
            return Results.NotFound();
        }

        if (costCenter.Source == CostCenterSources.Erp)
        {
            return Results.Conflict(new { message = "This cost center comes from the ERP; change it there." });
        }

        costCenter.Name = string.IsNullOrWhiteSpace(request.Name) ? costCenter.Name : request.Name.Trim();
        costCenter.Company = request.Company?.Trim() ?? costCenter.Company;
        costCenter.IsActive = request.IsActive ?? costCenter.IsActive;
        costCenter.UpdatedAt = DateTime.UtcNow;
        costCenter.UpdatedBy = currentUser.GetCurrentUser()?.UserName;
        await repository.UpdateAsync(costCenter.Id, costCenter, cancellationToken);
        await eventLogger.LogAsync("CostCenter", costCenter.Id, costCenter.Code, EventAction.Updated, cancellationToken);
        return Results.Ok(CostCenterResponse.FromEntity(costCenter));
    }

    /// <summary>Pulls the cost centers from the ERP now (also done on a schedule).</summary>
    private static async Task<IResult> SyncAsync(ErpSettings settings, CostCenterSync sync, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        if (!settings.CanSync)
        {
            return Results.Conflict(new { message = "The ERP connection is not configured (Erp:Enabled, Erp:BaseUrl, Erp:CostCentersPath)." });
        }

        try
        {
            return Results.Ok(await sync.RunAsync(ClientOf(currentUser), cancellationToken));
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException)
        {
            return Results.Json(new { message = $"The ERP could not be read: {exception.Message}" }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }
}
