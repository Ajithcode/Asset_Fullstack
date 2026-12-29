using A360.Security;
using A360.Wip.Api.Contracts;
using A360.Wip.Api.Operations;
using static A360.Wip.Api.Endpoints.WipScreenSupport;

namespace A360.Wip.Api.Endpoints;

/// <summary>
/// Dashboard › WIP / Operations Overview (/api/wip-dashboard). One call returns every widget; the lists behind the tables
/// are paged separately. "View All" of Alerts &amp; Actions is /api/wip-alerts/feed.
/// </summary>
public static class WipDashboardEndpoints
{
    public static IEndpointRouteBuilder MapWipDashboardEndpoints(this IEndpointRouteBuilder routes)
    {
        var g = routes.MapGroup("/api/wip-dashboard").WithTags("WipDashboard");

        g.MapGet("", GetAsync).WithName("GetWipDashboard").Produces<WipDashboardResponse>();
        g.MapGet("/filters", FiltersAsync).WithName("GetWipDashboardFilters").Produces<WipDashboardFiltersResponse>();
        g.MapGet("/job-progress", JobProgressAsync).WithName("GetWipDashboardJobProgress");
        g.MapGet("/at-risk-jobs", AtRiskJobsAsync).WithName("GetWipDashboardAtRiskJobs");

        return routes;
    }

    private static async Task<IResult> FiltersAsync(WipDashboardSites sites, ICurrentUserAccessor user, CancellationToken ct) =>
        Results.Ok(await sites.OptionsAsync(Client(user), ct));

    private static async Task<IResult> GetAsync([AsParameters] WipDashboardQuery query, WipDashboardService dashboard, WipDashboardSites sites, ICurrentUserAccessor user, CancellationToken ct)
    {
        if (query.Validate() is { } invalid) return Invalid(invalid);
        var (scope, errors) = await sites.ScopeAsync(query, Client(user), ct);
        return errors is not null ? Invalid(errors) : Results.Ok(await dashboard.GetAsync(Client(user), scope, query.Period(DateTime.UtcNow), ct));
    }

    /// <summary>All jobs being worked on now, earliest due date first. Organization and site apply; the period does not.</summary>
    private static Task<IResult> JobProgressAsync(WipDashboardService dashboard, WipDashboardSites sites, ICurrentUserAccessor user, CancellationToken ct,
        string? organizationId = null, string? siteId = null, int? page = null, int? pageSize = null) =>
        ListAsync(dashboard.ActiveJobsAsync, sites, user, organizationId, siteId, page, pageSize, ct);

    /// <summary>All open jobs that are overdue, due within 7 days or expected to miss their due date, earliest first.</summary>
    private static Task<IResult> AtRiskJobsAsync(WipDashboardService dashboard, WipDashboardSites sites, ICurrentUserAccessor user, CancellationToken ct,
        string? organizationId = null, string? siteId = null, int? page = null, int? pageSize = null) =>
        ListAsync(dashboard.AtRiskJobsAsync, sites, user, organizationId, siteId, page, pageSize, ct);

    private static async Task<IResult> ListAsync(Func<string?, WipDashboardScope, CancellationToken, Task<List<WipDashboardJob>>> load, WipDashboardSites sites, ICurrentUserAccessor user,
        string? organizationId, string? siteId, int? page, int? pageSize, CancellationToken ct)
    {
        var (scope, errors) = await sites.ScopeAsync(new WipDashboardQuery { OrganizationId = organizationId, SiteId = siteId }, Client(user), ct);
        return errors is not null ? Invalid(errors) : Results.Ok(Page(await load(Client(user), scope, ct), page, pageSize));
    }
}
