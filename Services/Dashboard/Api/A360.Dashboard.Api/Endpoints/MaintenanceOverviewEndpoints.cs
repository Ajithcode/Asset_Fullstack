using A360.Dashboard.Api.Contracts;
using A360.Dashboard.Api.MaintenanceOverview;
using A360.Dashboard.Api.Scope;
using A360.Security;

namespace A360.Dashboard.Api.Endpoints;

/// <summary>
/// Dashboard › Maintenance Overview. One call returns every widget; the lists behind them are paged separately. Lives under
/// /api/dashboards so the gateway's existing dashboard route forwards it.
/// </summary>
public static class MaintenanceOverviewEndpoints
{
    public static RouteGroupBuilder MapMaintenanceOverviewEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/dashboards/maintenance-overview").WithTags("Maintenance Overview Dashboard");

        group.MapGet("", GetAsync)
            .WithName("GetMaintenanceOverviewDashboard")
            .WithSummary("Every widget of the Maintenance Overview dashboard for the chosen organization, site and period.")
            .Produces<MaintenanceOverviewResponse>()
            .ProducesValidationProblem();

        group.MapGet("/filters", GetFiltersAsync)
            .WithName("GetMaintenanceOverviewDashboardFilters")
            .WithSummary("The options of the Organization, Site and period dropdowns.")
            .Produces<DashboardFiltersResponse>();

        group.MapGet("/work-orders", GetWorkOrdersAsync)
            .WithName("GetMaintenanceOverviewDashboardWorkOrders")
            .WithSummary("The work orders behind a widget: view = upcoming (Upcoming Maintenance, View All), overdue, pm-overdue, pm-pending or all (default).")
            .Produces<DashboardPage<MaintenanceWorkOrderRow>>()
            .ProducesValidationProblem();

        group.MapGet("/assets", GetAssetsAsync)
            .WithName("GetMaintenanceOverviewDashboardAssets")
            .WithSummary("The assets behind an alert: view = in-repair or high-criticality.")
            .Produces<DashboardPage<MaintenanceAssetRow>>()
            .ProducesValidationProblem();

        return group;
    }

    private static async Task<IResult> GetFiltersAsync(DashboardScopeLoader scopes, ICurrentUserAccessor user, CancellationToken cancellationToken) =>
        Results.Ok(await scopes.GetFiltersAsync(ClientOf(user), cancellationToken));

    private static async Task<IResult> GetAsync(
        [AsParameters] DashboardFilterQuery query, MaintenanceOverviewService service, ICurrentUserAccessor user, CancellationToken cancellationToken)
    {
        if (query.Validate() is { } invalid)
        {
            return Results.ValidationProblem(invalid);
        }

        var (overview, errors) = await service.GetAsync(ClientOf(user), query, cancellationToken);
        return errors is not null ? Results.ValidationProblem(errors) : Results.Ok(overview);
    }

    private static Task<IResult> GetWorkOrdersAsync(
        [AsParameters] DashboardFilterQuery query, MaintenanceOverviewService service, ICurrentUserAccessor user, CancellationToken cancellationToken,
        string? view = null, int page = 1, int pageSize = 20) =>
        DashboardLists.PageAsync(query, view ?? MaintenanceOverviewService.All, MaintenanceOverviewService.WorkOrderViews, page, pageSize,
            wanted => service.GetWorkOrdersAsync(ClientOf(user), query, wanted, cancellationToken));

    private static Task<IResult> GetAssetsAsync(
        [AsParameters] DashboardFilterQuery query, MaintenanceOverviewService service, ICurrentUserAccessor user, CancellationToken cancellationToken,
        string? view = null, int page = 1, int pageSize = 20) =>
        DashboardLists.PageAsync(query, view, MaintenanceOverviewService.AssetViews, page, pageSize,
            wanted => service.GetAssetsAsync(ClientOf(user), query, wanted, cancellationToken));

    private static string? ClientOf(ICurrentUserAccessor user) => user.GetCurrentUser()?.ClientId;
}
