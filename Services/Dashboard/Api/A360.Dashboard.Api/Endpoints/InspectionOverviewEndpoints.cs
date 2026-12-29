using A360.Dashboard.Api.Contracts;
using A360.Dashboard.Api.InspectionOverview;
using A360.Dashboard.Api.Scope;
using A360.Security;

namespace A360.Dashboard.Api.Endpoints;

/// <summary>
/// Dashboard › Inspection Overview. One call returns every widget; the lists behind them are paged separately. Lives under
/// /api/dashboards so the gateway's existing dashboard route forwards it.
/// </summary>
public static class InspectionOverviewEndpoints
{
    public static RouteGroupBuilder MapInspectionOverviewEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/dashboards/inspection-overview").WithTags("Inspection Overview Dashboard");

        group.MapGet("", GetAsync)
            .WithName("GetInspectionOverviewDashboard")
            .WithSummary("Every widget of the Inspection Overview dashboard for the chosen organization, site and period.")
            .Produces<InspectionOverviewResponse>()
            .ProducesValidationProblem();

        group.MapGet("/filters", GetFiltersAsync)
            .WithName("GetInspectionOverviewDashboardFilters")
            .WithSummary("The options of the Organization, Site and period dropdowns.")
            .Produces<DashboardFiltersResponse>();

        group.MapGet("/inspections", GetInspectionsAsync)
            .WithName("GetInspectionOverviewDashboardInspections")
            .WithSummary("The inspections behind a widget: view = upcoming (next 7 days, View All), overdue, failed-pending, in-progress or all (default).")
            .Produces<DashboardPage<InspectionRow>>()
            .ProducesValidationProblem();

        return group;
    }

    private static async Task<IResult> GetFiltersAsync(DashboardScopeLoader scopes, ICurrentUserAccessor user, CancellationToken cancellationToken) =>
        Results.Ok(await scopes.GetFiltersAsync(ClientOf(user), cancellationToken));

    private static async Task<IResult> GetAsync(
        [AsParameters] DashboardFilterQuery query, InspectionOverviewService service, ICurrentUserAccessor user, CancellationToken cancellationToken)
    {
        if (query.Validate() is { } invalid)
        {
            return Results.ValidationProblem(invalid);
        }

        var (overview, errors) = await service.GetAsync(ClientOf(user), query, cancellationToken);
        return errors is not null ? Results.ValidationProblem(errors) : Results.Ok(overview);
    }

    private static Task<IResult> GetInspectionsAsync(
        [AsParameters] DashboardFilterQuery query, InspectionOverviewService service, ICurrentUserAccessor user, CancellationToken cancellationToken,
        string? view = null, int page = 1, int pageSize = 20) =>
        DashboardLists.PageAsync(query, view ?? InspectionOverviewService.All, InspectionOverviewService.Views, page, pageSize,
            wanted => service.GetInspectionsAsync(ClientOf(user), query, wanted, cancellationToken));

    private static string? ClientOf(ICurrentUserAccessor user) => user.GetCurrentUser()?.ClientId;
}
