using A360.Dashboard.Api.Contracts;
using A360.Dashboard.Api.Executive;
using A360.Dashboard.Api.Scope;
using A360.Security;

namespace A360.Dashboard.Api.Endpoints;

/// <summary>
/// Dashboard › Executive Dashboard. One call returns every widget. Lives under /api/dashboards so the gateway's existing
/// dashboard route forwards it.
/// </summary>
public static class ExecutiveDashboardEndpoints
{
    private const int MaxPageSize = 100;

    public static RouteGroupBuilder MapExecutiveDashboardEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/dashboards/executive").WithTags("Executive Dashboard");

        group.MapGet("", GetAsync)
            .WithName("GetExecutiveDashboard")
            .WithSummary("Every widget of the Executive Dashboard for the chosen organization, site and period.")
            .Produces<ExecutiveDashboardResponse>()
            .ProducesValidationProblem();

        group.MapGet("/filters", GetFiltersAsync)
            .WithName("GetExecutiveDashboardFilters")
            .WithSummary("The options of the Organization, Site and period dropdowns.")
            .Produces<DashboardFiltersResponse>();

        group.MapGet("/alerts", GetAlertsAsync)
            .WithName("GetExecutiveDashboardAlerts")
            .WithSummary("Alerts & Notifications (View All): the counted alerts, newest first. priority = High, Medium or Low.")
            .Produces<ExecutiveAlertsPage>()
            .ProducesValidationProblem();

        return group;
    }

    private static async Task<IResult> GetFiltersAsync(DashboardScopeLoader service, ICurrentUserAccessor user, CancellationToken cancellationToken) =>
        Results.Ok(await service.GetFiltersAsync(user.GetCurrentUser()?.ClientId, cancellationToken));

    private static async Task<IResult> GetAsync(
        [AsParameters] DashboardFilterQuery query, ExecutiveDashboardService service, ICurrentUserAccessor user, CancellationToken cancellationToken)
    {
        if (query.Validate() is { } invalid)
        {
            return Results.ValidationProblem(invalid);
        }

        var (dashboard, errors) = await service.GetAsync(user.GetCurrentUser()?.ClientId, query, cancellationToken);
        return errors is not null ? Results.ValidationProblem(errors) : Results.Ok(dashboard);
    }

    private static async Task<IResult> GetAlertsAsync(
        [AsParameters] DashboardFilterQuery query,
        ExecutiveDashboardService service,
        ICurrentUserAccessor user,
        CancellationToken cancellationToken,
        string? priority = null,
        int page = 1,
        int pageSize = 20)
    {
        var invalid = query.Validate() ?? [];
        var wanted = string.IsNullOrWhiteSpace(priority) || priority.Trim().Equals("all", StringComparison.OrdinalIgnoreCase) ? null : priority.Trim();
        if (wanted is not null && !ExecutiveDashboardService.Priorities.Contains(wanted, StringComparer.OrdinalIgnoreCase))
        {
            invalid["priority"] = ["priority must be High, Medium or Low."];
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

        var (alerts, errors) = await service.GetAlertsAsync(user.GetCurrentUser()?.ClientId, query, cancellationToken);
        if (errors is not null)
        {
            return Results.ValidationProblem(errors);
        }

        var matching = alerts!.Where(alert => wanted is null || alert.Priority.Equals(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        return Results.Ok(new ExecutiveAlertsPage(matching.Skip((page - 1) * pageSize).Take(pageSize).ToList(), page, pageSize, matching.Count));
    }
}
