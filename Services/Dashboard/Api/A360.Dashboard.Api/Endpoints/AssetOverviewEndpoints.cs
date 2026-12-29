using A360.Dashboard.Api.AssetOverview;
using A360.Dashboard.Api.Contracts;
using A360.Security;

namespace A360.Dashboard.Api.Endpoints;

/// <summary>
/// Dashboard › Asset Overview. One call returns every widget; the lists, the quick view and the export are separate. Lives
/// under /api/dashboards so the gateway's existing dashboard route forwards it.
/// </summary>
public static class AssetOverviewEndpoints
{
    private const int MaxPageSize = 100;

    public static RouteGroupBuilder MapAssetOverviewEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/dashboards/asset-overview").WithTags("Asset Overview Dashboard");

        group.MapGet("", GetAsync)
            .WithName("GetAssetOverviewDashboard")
            .WithSummary("Every widget of the Asset Overview dashboard for the chosen filters.")
            .Produces<AssetOverviewResponse>()
            .ProducesValidationProblem();

        group.MapGet("/filters", GetFiltersAsync)
            .WithName("GetAssetOverviewDashboardFilters")
            .WithSummary("The options of the Site, Asset Category, Asset Type and Asset Status dropdowns.")
            .Produces<AssetOverviewFiltersResponse>();

        group.MapGet("/assets", GetAssetsAsync)
            .WithName("GetAssetOverviewDashboardAssets")
            .WithSummary("The assets behind a widget. insight = critical (Critical Assets, View All), due-maintenance, without-custodian or without-documents.")
            .Produces<AssetOverviewPage>()
            .ProducesValidationProblem();

        group.MapGet("/quick-view", GetQuickViewAsync)
            .WithName("GetAssetOverviewDashboardQuickView")
            .WithSummary("Asset Quick View: the asset at index (from 1) of the filtered list, or the one with assetId, with all its tabs.")
            .Produces<AssetQuickViewResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/export", ExportAsync)
            .WithName("ExportAssetOverviewDashboard")
            .WithSummary("Export Report: the dashboard and its assets as an Excel file.")
            .Produces(StatusCodes.Status200OK, contentType: AssetOverviewWorkbook.ContentType)
            .ProducesValidationProblem();

        return group;
    }

    private static async Task<IResult> GetFiltersAsync(AssetOverviewService service, ICurrentUserAccessor user, CancellationToken cancellationToken) =>
        Results.Ok(await service.GetFiltersAsync(ClientOf(user), cancellationToken));

    private static async Task<IResult> GetAsync(
        [AsParameters] AssetOverviewQuery query, AssetOverviewService service, ICurrentUserAccessor user, CancellationToken cancellationToken)
    {
        if (query.Validate() is { Count: > 0 } invalid)
        {
            return Results.ValidationProblem(invalid);
        }

        var (overview, errors) = await service.GetAsync(ClientOf(user), query, cancellationToken);
        return errors is not null ? Results.ValidationProblem(errors) : Results.Ok(overview);
    }

    private static async Task<IResult> GetAssetsAsync(
        [AsParameters] AssetOverviewQuery query,
        AssetOverviewService service,
        ICurrentUserAccessor user,
        CancellationToken cancellationToken,
        string? insight = null,
        int page = 1,
        int pageSize = 20)
    {
        var invalid = query.Validate();
        var wanted = AssetOverviewQuery.Clean(insight)?.ToLowerInvariant();
        if (wanted is not null && !AssetOverviewService.Insights.Contains(wanted))
        {
            invalid["insight"] = [$"insight must be one of: {string.Join(", ", AssetOverviewService.Insights)}."];
        }

        if (page is < 1 or > 1_000_000)
        {
            invalid["page"] = ["page must be 1 or more."];
        }

        if (pageSize is < 1 or > MaxPageSize)
        {
            invalid["pageSize"] = [$"pageSize must be between 1 and {MaxPageSize}."];
        }

        if (invalid.Count > 0)
        {
            return Results.ValidationProblem(invalid);
        }

        var (rows, errors) = await service.GetAssetsAsync(ClientOf(user), query, wanted, cancellationToken);
        return errors is not null
            ? Results.ValidationProblem(errors)
            : Results.Ok(new AssetOverviewPage(rows!.Skip((page - 1) * pageSize).Take(pageSize).ToList(), page, pageSize, rows!.Count));
    }

    private static async Task<IResult> GetQuickViewAsync(
        [AsParameters] AssetOverviewQuery query,
        AssetOverviewService service,
        ICurrentUserAccessor user,
        CancellationToken cancellationToken,
        int index = 1,
        string? assetId = null)
    {
        var invalid = query.Validate();
        if (index < 1)
        {
            invalid["index"] = ["index must be 1 or more."];
        }

        if (invalid.Count > 0)
        {
            return Results.ValidationProblem(invalid);
        }

        var wanted = string.IsNullOrWhiteSpace(assetId) ? null : assetId.Trim();
        var (view, errors) = await service.GetQuickViewAsync(ClientOf(user), query, index, wanted, cancellationToken);
        return errors is not null ? Results.ValidationProblem(errors)
            : view is null ? Results.NotFound(new { message = $"Asset '{wanted}' was not found in this list." })
            : Results.Ok(view);
    }

    private static async Task<IResult> ExportAsync(
        [AsParameters] AssetOverviewQuery query, AssetOverviewService service, ICurrentUserAccessor user, CancellationToken cancellationToken)
    {
        if (query.Validate() is { Count: > 0 } invalid)
        {
            return Results.ValidationProblem(invalid);
        }

        var (overview, rows, errors) = await service.GetReportAsync(ClientOf(user), query, cancellationToken);
        return errors is not null
            ? Results.ValidationProblem(errors)
            : Results.File(AssetOverviewWorkbook.Create(overview!, rows!, query), AssetOverviewWorkbook.ContentType, $"asset-overview-{(query.AsOf ?? DateTime.UtcNow):yyyy-MM-dd}.xlsx");
    }

    private static string? ClientOf(ICurrentUserAccessor user) => user.GetCurrentUser()?.ClientId;
}
