using A360.Dashboard.Api.AssetOverview;
using A360.Dashboard.Api.Contracts;
using A360.Dashboard.Api.IotTracking;
using A360.Security;

namespace A360.Dashboard.Api.Endpoints;

/// <summary>
/// Dashboard › IoT &amp; Tracking Overview. One call returns every widget; the lists, the timeline's own period, the quick view and
/// the export are separate. Lives under /api/dashboards so the gateway's existing dashboard route forwards it.
/// </summary>
public static class IotTrackingEndpoints
{
    public static RouteGroupBuilder MapIotTrackingEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/dashboards/iot-tracking-overview").WithTags("IoT & Tracking Overview Dashboard");

        group.MapGet("", GetAsync)
            .WithName("GetIotTrackingDashboard")
            .WithSummary("Every widget of the IoT & Tracking Overview dashboard for the chosen period, site, asset type and status.")
            .Produces<IotTrackingResponse>()
            .ProducesValidationProblem();

        group.MapGet("/filters", GetFiltersAsync)
            .WithName("GetIotTrackingDashboardFilters")
            .WithSummary("The options of the period, Site, Asset Type and Status dropdowns.")
            .Produces<IotTrackingFiltersResponse>();

        group.MapGet("/timeline", GetTimelineAsync)
            .WithName("GetIotTrackingDashboardTimeline")
            .WithSummary("IoT Events Timeline for its own period dropdown.")
            .Produces<IotTimeline>()
            .ProducesValidationProblem();

        group.MapGet("/alerts", GetAlertsAsync)
            .WithName("GetIotTrackingDashboardAlerts")
            .WithSummary("Recent Alerts & Exceptions, View All: view = all (default), critical or unresolved.")
            .Produces<DashboardPage<IotAlertRow>>()
            .ProducesValidationProblem();

        group.MapGet("/sensors", GetSensorsAsync)
            .WithName("GetIotTrackingDashboardSensors")
            .WithSummary("Sensors Requiring Attention: view = attention (default) or all.")
            .Produces<DashboardPage<IotSensorRow>>()
            .ProducesValidationProblem();

        group.MapGet("/quick-view", GetQuickViewAsync)
            .WithName("GetIotTrackingDashboardQuickView")
            .WithSummary("Asset Quick View: the asset at index (from 1) of the filtered list, or the one with assetId, with its IoT / Telemetry tab.")
            .Produces<IotQuickViewResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/export", ExportAsync)
            .WithName("ExportIotTrackingDashboard")
            .WithSummary("Export Report: the dashboard, its alerts and its sensors as an Excel file.")
            .Produces(StatusCodes.Status200OK, contentType: AssetOverviewWorkbook.ContentType)
            .ProducesValidationProblem();

        return group;
    }

    private static async Task<IResult> GetFiltersAsync(IotTrackingService service, ICurrentUserAccessor user, CancellationToken cancellationToken) =>
        Results.Ok(await service.GetFiltersAsync(ClientOf(user), cancellationToken));

    private static async Task<IResult> GetAsync(
        [AsParameters] IotTrackingQuery query, IotTrackingService service, ICurrentUserAccessor user, CancellationToken cancellationToken)
    {
        if (query.Dates.Validate() is { } invalid)
        {
            return Results.ValidationProblem(invalid);
        }

        var (overview, errors) = await service.GetAsync(ClientOf(user), query, cancellationToken);
        return errors is not null ? Results.ValidationProblem(errors) : Results.Ok(overview);
    }

    private static async Task<IResult> GetTimelineAsync(
        [AsParameters] IotTrackingQuery query, IotTrackingService service, ICurrentUserAccessor user, CancellationToken cancellationToken)
    {
        if (query.Dates.Validate() is { } invalid)
        {
            return Results.ValidationProblem(invalid);
        }

        var (timeline, errors) = await service.GetTimelineAsync(ClientOf(user), query, cancellationToken);
        return errors is not null ? Results.ValidationProblem(errors) : Results.Ok(timeline);
    }

    private static Task<IResult> GetAlertsAsync(
        [AsParameters] IotTrackingQuery query, IotTrackingService service, ICurrentUserAccessor user, CancellationToken cancellationToken,
        string? view = null, int page = 1, int pageSize = 20) =>
        DashboardLists.PageAsync(query.Dates, view ?? IotTrackingService.All, IotTrackingService.AlertViews, page, pageSize,
            wanted => service.GetAlertsAsync(ClientOf(user), query, wanted, cancellationToken));

    private static Task<IResult> GetSensorsAsync(
        [AsParameters] IotTrackingQuery query, IotTrackingService service, ICurrentUserAccessor user, CancellationToken cancellationToken,
        string? view = null, int page = 1, int pageSize = 20) =>
        DashboardLists.PageAsync(query.Dates, view ?? IotTrackingService.Attention, IotTrackingService.SensorViews, page, pageSize,
            wanted => service.GetSensorsAsync(ClientOf(user), query, wanted, cancellationToken));

    private static async Task<IResult> GetQuickViewAsync(
        [AsParameters] IotTrackingQuery query, IotTrackingService service, ICurrentUserAccessor user, CancellationToken cancellationToken,
        int index = 1, string? assetId = null)
    {
        if (index < 1)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["index"] = ["index must be 1 or more."] });
        }

        var wanted = string.IsNullOrWhiteSpace(assetId) ? null : assetId.Trim();
        var (view, errors) = await service.GetQuickViewAsync(ClientOf(user), query, index, wanted, cancellationToken);
        return errors is not null ? Results.ValidationProblem(errors)
            : view is null ? Results.NotFound(new { message = $"Asset '{wanted}' was not found in this list." })
            : Results.Ok(view);
    }

    private static async Task<IResult> ExportAsync(
        [AsParameters] IotTrackingQuery query, IotTrackingService service, ICurrentUserAccessor user, CancellationToken cancellationToken)
    {
        if (query.Dates.Validate() is { } invalid)
        {
            return Results.ValidationProblem(invalid);
        }

        var (overview, alerts, sensors, errors) = await service.GetReportAsync(ClientOf(user), query, cancellationToken);
        return errors is not null
            ? Results.ValidationProblem(errors)
            : Results.File(IotTrackingWorkbook.Create(overview!, alerts!, sensors!, query), AssetOverviewWorkbook.ContentType, $"iot-tracking-overview-{DateTime.UtcNow:yyyy-MM-dd}.xlsx");
    }

    private static string? ClientOf(ICurrentUserAccessor user) => user.GetCurrentUser()?.ClientId;
}
