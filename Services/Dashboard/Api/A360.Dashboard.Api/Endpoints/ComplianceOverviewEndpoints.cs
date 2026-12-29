using A360.Dashboard.Api.ComplianceOverview;
using A360.Dashboard.Api.Contracts;
using A360.Dashboard.Api.Scope;
using A360.Security;

namespace A360.Dashboard.Api.Endpoints;

/// <summary>
/// Dashboard › Compliance Overview. One call returns every widget; the lists behind them are paged separately. Lives under
/// /api/dashboards so the gateway's existing dashboard route forwards it.
/// </summary>
public static class ComplianceOverviewEndpoints
{
    public static RouteGroupBuilder MapComplianceOverviewEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/dashboards/compliance-overview").WithTags("Compliance Overview Dashboard");

        group.MapGet("", GetAsync)
            .WithName("GetComplianceOverviewDashboard")
            .WithSummary("Every widget of the Compliance Overview dashboard for the chosen organization, site and period.")
            .Produces<ComplianceOverviewResponse>()
            .ProducesValidationProblem();

        group.MapGet("/filters", GetFiltersAsync)
            .WithName("GetComplianceOverviewDashboardFilters")
            .WithSummary("The options of the Organization, Site and period dropdowns.")
            .Produces<DashboardFiltersResponse>();

        group.MapGet("/items", GetItemsAsync)
            .WithName("GetComplianceOverviewDashboardItems")
            .WithSummary("The items behind a widget: view = all (default), compliant, non-compliance, minor, major, overdue or due.")
            .Produces<DashboardPage<ComplianceItemRow>>()
            .ProducesValidationProblem();

        group.MapGet("/certificates", GetCertificatesAsync)
            .WithName("GetComplianceOverviewDashboardCertificates")
            .WithSummary("Certifications and permits: view = all (default), valid, expiring (within 30 days) or expired.")
            .Produces<DashboardPage<ComplianceCertificateRow>>()
            .ProducesValidationProblem();

        return group;
    }

    private static async Task<IResult> GetFiltersAsync(DashboardScopeLoader scopes, ICurrentUserAccessor user, CancellationToken cancellationToken) =>
        Results.Ok(await scopes.GetFiltersAsync(ClientOf(user), cancellationToken));

    private static async Task<IResult> GetAsync(
        [AsParameters] DashboardFilterQuery query, ComplianceOverviewService service, ICurrentUserAccessor user, CancellationToken cancellationToken)
    {
        if (query.Validate() is { } invalid)
        {
            return Results.ValidationProblem(invalid);
        }

        var (overview, errors) = await service.GetAsync(ClientOf(user), query, cancellationToken);
        return errors is not null ? Results.ValidationProblem(errors) : Results.Ok(overview);
    }

    private static Task<IResult> GetItemsAsync(
        [AsParameters] DashboardFilterQuery query, ComplianceOverviewService service, ICurrentUserAccessor user, CancellationToken cancellationToken,
        string? view = null, int page = 1, int pageSize = 20) =>
        DashboardLists.PageAsync(query, view ?? "all", ComplianceOverviewService.ItemViews, page, pageSize,
            wanted => service.GetItemsAsync(ClientOf(user), query, wanted, cancellationToken));

    private static Task<IResult> GetCertificatesAsync(
        [AsParameters] DashboardFilterQuery query, ComplianceOverviewService service, ICurrentUserAccessor user, CancellationToken cancellationToken,
        string? view = null, int page = 1, int pageSize = 20) =>
        DashboardLists.PageAsync(query, view ?? "all", ComplianceOverviewService.CertificateViews, page, pageSize,
            wanted => service.GetCertificatesAsync(ClientOf(user), query, wanted, cancellationToken));

    private static string? ClientOf(ICurrentUserAccessor user) => user.GetCurrentUser()?.ClientId;
}
