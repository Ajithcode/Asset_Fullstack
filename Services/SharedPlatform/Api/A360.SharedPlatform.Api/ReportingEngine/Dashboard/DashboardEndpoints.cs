using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.ReportingEngine.Dashboard;

/// <summary>Dashboard: dashboards of report widgets (KPIs, charts, tables), their data, and building them.</summary>
public static class DashboardEndpoints
{
    private const string Entity = "Dashboard";

    public static void MapDashboardEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/reporting-engine/dashboards").WithTags("Reporting Engine · Dashboard");
        group.MapGet("", SearchAsync).WithName("GetDashboards");
        group.MapGet("/options", OptionsAsync).WithName("GetDashboardOptions");
        group.MapGet("/summary", SummaryAsync).WithName("GetDashboardSummary");
        group.MapGet("/{idOrCode}", GetAsync).WithName("GetDashboard");
        group.MapGet("/{idOrCode}/data", DataAsync).WithName("GetDashboardData");
        group.MapGet("/{idOrCode}/widgets/{key}/data", WidgetDataAsync).WithName("GetDashboardWidgetData");
        group.MapPost("", CreateAsync).WithName("CreateDashboard");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateDashboard");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteDashboard");
        group.MapPost("/{idOrCode}/copy", CopyAsync).WithName("CopyDashboard");
    }

    /// <summary>Dashboards (tab Dashboards) or ?mine=true (My Dashboards); ?module= filters.</summary>
    private static Task<IResult> SearchAsync(
        string? kind, string? category, string? module, string? search, bool? mine, HttpContext context, DashboardService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await service.SearchAsync(kind, category, search, caller, cancellationToken, mine == true, module)));

    /// <summary>The Create Dashboard panel: modules (with "All Modules"), visibilities and the Widget Library checklist.</summary>
    private static Task<IResult> OptionsAsync(
        string? module, HttpContext context, DashboardLibraryService library, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(new
        {
            Modules = new[] { "All Modules" }.Concat(ReportSources.All.Where(s => s.CanView(caller)).Select(s => s.Library).Distinct()),
            Visibilities = new[]
            {
                new { Value = ReportVisibility.Private, Label = "Only me" }, new { Value = ReportVisibility.Team, Label = "Team" },
                new { Value = ReportVisibility.Shared, Label = "Organization" }
            },
            Widgets = (await library.WidgetsAsync(null, module, null, null, caller, cancellationToken))
                .Select(w => new { w.Code, w.Name, w.Type, w.Module, Label = $"{w.Name} ({DashboardLibraryEndpoints.Label(w.Type)})" }),
            RefreshSeconds = new[] { 0, 60, 300, 900, 1800, 3600 }
        }));

    /// <summary>The figure cards on top (KPIs marked as cards) with trend, and when they were refreshed.</summary>
    private static Task<IResult> SummaryAsync(
        string? module, HttpContext context, DashboardLibraryService library, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var cards = await library.KpisAsync(null, string.IsNullOrWhiteSpace(module) || module == "All Modules" ? null : module, null, true, caller, cancellationToken);
            return Results.Ok(new { Cards = await library.EvaluateAsync(cards.Select(c => c.Code), caller, cancellationToken), RefreshedAt = DateTime.UtcNow, RefreshSeconds = 300 });
        });

    private static Task<IResult> GetAsync(
        string idOrCode, HttpContext context, DashboardService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var dashboard = await service.GetAsync(idOrCode, caller, cancellationToken);
            return Results.Ok(new DashboardSummary(dashboard, ReportService.CanEdit(dashboard, caller)));
        });

    /// <summary>All widgets' data; report parameters in the query string apply to every widget (?from=today-30&amp;to=today).</summary>
    private static Task<IResult> DataAsync(
        string idOrCode, HttpContext context, DashboardService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await service.DataAsync(idOrCode, ReportHttp.Parameters(context), null, caller, cancellationToken)));

    private static Task<IResult> WidgetDataAsync(
        string idOrCode, string key, HttpContext context, DashboardService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await service.DataAsync(idOrCode, ReportHttp.Parameters(context), key, caller, cancellationToken)).Widgets[0]));

    private static Task<IResult> CreateAsync(
        SaveDashboardCommand command, HttpContext context, DashboardService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var dashboard = await service.CreateAsync(command, caller, cancellationToken);
            await eventLogger.LogAsync(Entity, dashboard.Id, $"{dashboard.Code} {dashboard.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/reporting-engine/dashboards/{dashboard.Id}", new DashboardSummary(dashboard, true));
        });

    private static Task<IResult> UpdateAsync(
        string id, SaveDashboardCommand command, HttpContext context, DashboardService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var dashboard = await service.UpdateAsync(id, command, caller, cancellationToken);
            await eventLogger.LogAsync(Entity, dashboard.Id, $"{dashboard.Code} {dashboard.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(new DashboardSummary(dashboard, true));
        });

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, DashboardService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var dashboard = await service.DeleteAsync(id, caller, cancellationToken);
            await eventLogger.LogAsync(Entity, dashboard.Id, $"{dashboard.Code} {dashboard.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        });

    private static Task<IResult> CopyAsync(
        string idOrCode, CopyReportRequest? request, HttpContext context, DashboardService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var dashboard = await service.CopyAsync(idOrCode, request?.Name, request?.Code, caller, cancellationToken);
            await eventLogger.LogAsync(Entity, dashboard.Id, $"{dashboard.Code} {dashboard.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/reporting-engine/dashboards/{dashboard.Id}", new DashboardSummary(dashboard, true));
        });
}
