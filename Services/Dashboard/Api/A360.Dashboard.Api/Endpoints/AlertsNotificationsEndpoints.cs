using A360.Dashboard.Api.AlertsNotifications;
using A360.Dashboard.Api.Contracts;
using A360.Security;

namespace A360.Dashboard.Api.Endpoints;

/// <summary>
/// Dashboard › Alerts &amp; Notifications. One call returns every widget; the alert list is paged separately. Lives under
/// /api/dashboards so the gateway's existing dashboard route forwards it.
/// </summary>
public static class AlertsNotificationsEndpoints
{
    public static RouteGroupBuilder MapAlertsNotificationsEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/dashboards/alerts-notifications").WithTags("Alerts & Notifications Dashboard");

        group.MapGet("", GetAsync)
            .WithName("GetAlertsNotificationsDashboard")
            .WithSummary("Every widget of the Alerts & Notifications dashboard for the chosen organization, site and period (default: last 7 days).")
            .Produces<AlertsNotificationsResponse>()
            .ProducesValidationProblem();

        group.MapGet("/filters", GetFiltersAsync)
            .WithName("GetAlertsNotificationsDashboardFilters")
            .WithSummary("The options of the Organization, Site and period dropdowns.")
            .Produces<DashboardFiltersResponse>();

        group.MapGet("/alerts", GetAlertsAsync)
            .WithName("GetAlertsNotificationsDashboardAlerts")
            .WithSummary("Top Active Alerts, View All: view = active (default, whatever the period), or all, critical, high, medium or low of the period.")
            .Produces<DashboardPage<AlertsRow>>()
            .ProducesValidationProblem();

        return group;
    }

    private static async Task<IResult> GetFiltersAsync(AlertsNotificationsService service, ICurrentUserAccessor user, CancellationToken cancellationToken) =>
        Results.Ok(await service.GetFiltersAsync(ClientOf(user), cancellationToken));

    private static async Task<IResult> GetAsync(
        [AsParameters] DashboardFilterQuery query, AlertsNotificationsService service, ICurrentUserAccessor user, CancellationToken cancellationToken)
    {
        if (query.Validate() is { } invalid)
        {
            return Results.ValidationProblem(invalid);
        }

        var (dashboard, errors) = await service.GetAsync(ClientOf(user), AlertsNotificationsService.WithDefault(query), cancellationToken);
        return errors is not null ? Results.ValidationProblem(errors) : Results.Ok(dashboard);
    }

    private static Task<IResult> GetAlertsAsync(
        [AsParameters] DashboardFilterQuery query, AlertsNotificationsService service, ICurrentUserAccessor user, CancellationToken cancellationToken,
        string? view = null, int page = 1, int pageSize = 20) =>
        DashboardLists.PageAsync(query, view ?? AlertsNotificationsService.Active, AlertsNotificationsService.Views, page, pageSize,
            wanted => service.GetAlertsAsync(ClientOf(user), AlertsNotificationsService.WithDefault(query), wanted, cancellationToken));

    private static string? ClientOf(ICurrentUserAccessor user) => user.GetCurrentUser()?.ClientId;
}
