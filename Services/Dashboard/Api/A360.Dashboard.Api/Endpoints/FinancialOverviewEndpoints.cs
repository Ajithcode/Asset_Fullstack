using A360.Dashboard.Api.Contracts;
using A360.Dashboard.Api.FinancialOverview;
using A360.Security;

namespace A360.Dashboard.Api.Endpoints;

/// <summary>
/// Dashboard › Financial Overview. One call returns every widget; the lists behind them are paged separately. Lives under
/// /api/dashboards so the gateway's existing dashboard route forwards it.
/// </summary>
public static class FinancialOverviewEndpoints
{
    public static RouteGroupBuilder MapFinancialOverviewEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/dashboards/financial-overview").WithTags("Financial Overview Dashboard");

        group.MapGet("", GetAsync)
            .WithName("GetFinancialOverviewDashboard")
            .WithSummary("Every widget of the Financial Overview dashboard for the chosen organization, site and period.")
            .Produces<FinancialOverviewResponse>()
            .ProducesValidationProblem();

        group.MapGet("/filters", GetFiltersAsync)
            .WithName("GetFinancialOverviewDashboardFilters")
            .WithSummary("The options of the Organization, Site and period dropdowns.")
            .Produces<FinancialFiltersResponse>();

        group.MapGet("/costs", GetCostsAsync)
            .WithName("GetFinancialOverviewDashboardCosts")
            .WithSummary("The costs behind the figures: view = all (default), maintenance, operations, inventory, compliance, contracts or other.")
            .Produces<DashboardPage<FinancialCostRow>>()
            .ProducesValidationProblem();

        group.MapGet("/assets", GetAssetsAsync)
            .WithName("GetFinancialOverviewDashboardAssets")
            .WithSummary("The assets behind an alert: view = over-budget or end-of-life.")
            .Produces<DashboardPage<FinancialAssetRow>>()
            .ProducesValidationProblem();

        group.MapGet("/disposals", GetDisposalsAsync)
            .WithName("GetFinancialOverviewDashboardDisposals")
            .WithSummary("Disposal requests awaiting approval or execution.")
            .Produces<DashboardPage<FinancialDisposalRow>>()
            .ProducesValidationProblem();

        return group;
    }

    private static async Task<IResult> GetFiltersAsync(FinancialOverviewService service, ICurrentUserAccessor user, CancellationToken cancellationToken) =>
        Results.Ok(await service.GetFiltersAsync(ClientOf(user), cancellationToken));

    private static async Task<IResult> GetAsync(
        [AsParameters] FinancialOverviewQuery query, FinancialOverviewService service, ICurrentUserAccessor user, CancellationToken cancellationToken)
    {
        if (query.Validate() is { } invalid)
        {
            return Results.ValidationProblem(invalid);
        }

        var (overview, errors) = await service.GetAsync(ClientOf(user), query, cancellationToken);
        return errors is not null ? Results.ValidationProblem(errors) : Results.Ok(overview);
    }

    private static Task<IResult> GetCostsAsync(
        [AsParameters] FinancialOverviewQuery query, FinancialOverviewService service, ICurrentUserAccessor user, CancellationToken cancellationToken,
        string? view = null, int page = 1, int pageSize = 20) =>
        ListAsync(query, view ?? "all", FinancialOverviewService.CostViews, page, pageSize, wanted => service.GetCostsAsync(ClientOf(user), query, wanted, cancellationToken));

    private static Task<IResult> GetAssetsAsync(
        [AsParameters] FinancialOverviewQuery query, FinancialOverviewService service, ICurrentUserAccessor user, CancellationToken cancellationToken,
        string? view = null, int page = 1, int pageSize = 20) =>
        ListAsync(query, view, FinancialOverviewService.AssetViews, page, pageSize, wanted => service.GetAssetsAsync(ClientOf(user), query, wanted, cancellationToken));

    private static Task<IResult> GetDisposalsAsync(
        [AsParameters] FinancialOverviewQuery query, FinancialOverviewService service, ICurrentUserAccessor user, CancellationToken cancellationToken,
        int page = 1, int pageSize = 20) =>
        ListAsync(query, "all", ["all"], page, pageSize, _ => service.GetDisposalsAsync(ClientOf(user), query, cancellationToken));

    private static Task<IResult> ListAsync<T>(
        FinancialOverviewQuery query, string? view, string[] views, int page, int pageSize, Func<string, Task<(List<T>? Rows, Dictionary<string, string[]>? Errors)>> load) =>
        query.Validate() is { } invalid
            ? Task.FromResult(Results.ValidationProblem(invalid))
            : DashboardLists.PageAsync(query.Filter(DateTime.UtcNow), view, views, page, pageSize, load);

    private static string? ClientOf(ICurrentUserAccessor user) => user.GetCurrentUser()?.ClientId;
}
