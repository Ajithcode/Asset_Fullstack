using A360.Dashboard.Api.Contracts;
using A360.Dashboard.Api.KpisInsights;
using A360.Security;

namespace A360.Dashboard.Api.Endpoints;

/// <summary>
/// Dashboard › KPIs &amp; Insights. One call returns every widget. Lives under /api/dashboards so the gateway's existing
/// dashboard route forwards it.
/// </summary>
public static class KpisInsightsEndpoints
{
    public static RouteGroupBuilder MapKpisInsightsEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/dashboards/kpis-insights").WithTags("KPIs & Insights Dashboard");

        group.MapGet("", GetAsync)
            .WithName("GetKpisInsightsDashboard")
            .WithSummary("Every widget of the KPIs & Insights dashboard for the chosen organization, site and period.")
            .Produces<KpisInsightsResponse>()
            .ProducesValidationProblem();

        group.MapGet("/filters", GetFiltersAsync)
            .WithName("GetKpisInsightsDashboardFilters")
            .WithSummary("The options of the Organization, Site and period dropdowns.")
            .Produces<DashboardFiltersResponse>();

        return group;
    }

    private static async Task<IResult> GetFiltersAsync(KpisInsightsService service, ICurrentUserAccessor user, CancellationToken cancellationToken) =>
        Results.Ok(await service.GetFiltersAsync(user.GetCurrentUser()?.ClientId, cancellationToken));

    private static async Task<IResult> GetAsync(
        [AsParameters] DashboardFilterQuery query, KpisInsightsService service, ICurrentUserAccessor user, CancellationToken cancellationToken)
    {
        if (query.Validate() is { } invalid)
        {
            return Results.ValidationProblem(invalid);
        }

        var (dashboard, errors) = await service.GetAsync(user.GetCurrentUser()?.ClientId, query, cancellationToken);
        return errors is not null ? Results.ValidationProblem(errors) : Results.Ok(dashboard);
    }
}
