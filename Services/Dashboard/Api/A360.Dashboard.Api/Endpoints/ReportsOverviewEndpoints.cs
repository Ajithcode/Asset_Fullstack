using System.Security.Claims;
using A360.Dashboard.Api.AssetOverview;
using A360.Dashboard.Api.Contracts;
using A360.Dashboard.Api.ReportsOverview;
using A360.Dashboard.Repository.ReportsOverview;
using A360.Security;

namespace A360.Dashboard.Api.Endpoints;

/// <summary>
/// Dashboard › Reports. One call returns every widget; the library, the lists, a report's preview and the export are separate.
/// Lives under /api/dashboards so the gateway's existing dashboard route forwards it.
/// </summary>
public static class ReportsOverviewEndpoints
{
    public static RouteGroupBuilder MapReportsOverviewEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/dashboards/reports").WithTags("Reports Dashboard");

        group.MapGet("", GetAsync)
            .WithName("GetReportsDashboard")
            .WithSummary("Every widget of the Reports dashboard for the chosen period, module, file type and owner; the library is separate.")
            .Produces<ReportsOverviewResponse>()
            .ProducesValidationProblem();

        group.MapGet("/filters", GetFiltersAsync)
            .WithName("GetReportsDashboardFilters")
            .WithSummary("The options of the period, Module, Report Type and Owner dropdowns.")
            .Produces<ReportsFiltersResponse>();

        group.MapGet("/library", GetLibraryAsync)
            .WithName("GetReportsDashboardLibrary")
            .WithSummary("Report Library: tab = all (default), favorites, shared or mine; search looks in the name, id, description and owner.")
            .Produces<DashboardPage<ReportsRow>>()
            .ProducesValidationProblem();

        group.MapGet("/schedules", GetSchedulesAsync)
            .WithName("GetReportsDashboardSchedules")
            .WithSummary("Scheduled Reports, View All.")
            .Produces<DashboardPage<ReportsScheduleRow>>()
            .ProducesValidationProblem();

        group.MapGet("/activity", GetActivityAsync)
            .WithName("GetReportsDashboardActivity")
            .WithSummary("Recent Activity, View All: what was done to reports in the period, newest first.")
            .Produces<DashboardPage<ReportsActivityRow>>()
            .ProducesValidationProblem();

        group.MapGet("/preview", GetPreviewAsync)
            .WithName("GetReportsDashboardPreview")
            .WithSummary("Report Preview of one report: reportId is its code or id; source tells reports with the same code apart.")
            .Produces<ReportsPreview>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/export", ExportAsync)
            .WithName("ExportReportsDashboard")
            .WithSummary("Export: the dashboard, the report library and the schedules as an Excel file.")
            .Produces(StatusCodes.Status200OK, contentType: AssetOverviewWorkbook.ContentType)
            .ProducesValidationProblem();

        return group;
    }

    private static async Task<IResult> GetFiltersAsync(ReportsOverviewService service, ICurrentUserAccessor user, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        Results.Ok(await service.GetFiltersAsync(ViewerOf(user, principal), cancellationToken));

    private static async Task<IResult> GetAsync(
        [AsParameters] ReportsOverviewQuery query, ReportsOverviewService service, ICurrentUserAccessor user, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        query.Dates.Validate() is { } invalid
            ? Results.ValidationProblem(invalid)
            : Results.Ok(await service.GetAsync(ViewerOf(user, principal), query, cancellationToken));

    private static Task<IResult> GetLibraryAsync(
        [AsParameters] ReportsOverviewQuery query, ReportsOverviewService service, ICurrentUserAccessor user, ClaimsPrincipal principal, CancellationToken cancellationToken,
        string? tab = null, string? search = null, int page = 1, int pageSize = 20)
    {
        var wanted = tab?.Trim().ToLowerInvariant() ?? "all";
        return !ReportsOverviewService.Tabs.Contains(wanted)
            ? Task.FromResult(Results.ValidationProblem(new Dictionary<string, string[]> { ["tab"] = [$"tab must be one of: {string.Join(", ", ReportsOverviewService.Tabs)}."] }))
            : ListAsync(query, page, pageSize, () => service.GetLibraryAsync(ViewerOf(user, principal), query, wanted, search, cancellationToken));
    }

    private static Task<IResult> GetSchedulesAsync(
        [AsParameters] ReportsOverviewQuery query, ReportsOverviewService service, ICurrentUserAccessor user, ClaimsPrincipal principal, CancellationToken cancellationToken,
        int page = 1, int pageSize = 20) =>
        ListAsync(query, page, pageSize, () => service.GetSchedulesAsync(ViewerOf(user, principal), query, cancellationToken));

    private static Task<IResult> GetActivityAsync(
        [AsParameters] ReportsOverviewQuery query, ReportsOverviewService service, ICurrentUserAccessor user, ClaimsPrincipal principal, CancellationToken cancellationToken,
        int page = 1, int pageSize = 20) =>
        ListAsync(query, page, pageSize, () => service.GetActivityAsync(ViewerOf(user, principal), query, cancellationToken));

    private static async Task<IResult> GetPreviewAsync(
        ReportsOverviewService service, ICurrentUserAccessor user, ClaimsPrincipal principal, CancellationToken cancellationToken, string? reportId = null, string? source = null)
    {
        if (string.IsNullOrWhiteSpace(reportId))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["reportId"] = ["reportId is required."] });
        }

        var preview = await service.GetPreviewAsync(ViewerOf(user, principal), reportId.Trim(), AssetOverviewQuery.Clean(source), cancellationToken);
        return preview is null ? Results.NotFound(new { message = $"Report '{reportId.Trim()}' was not found." }) : Results.Ok(preview);
    }

    private static async Task<IResult> ExportAsync(
        [AsParameters] ReportsOverviewQuery query, ReportsOverviewService service, ICurrentUserAccessor user, ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        if (query.Dates.Validate() is { } invalid)
        {
            return Results.ValidationProblem(invalid);
        }

        var viewer = ViewerOf(user, principal);
        var overview = await service.GetAsync(viewer, query, cancellationToken);
        var library = await service.GetLibraryAsync(viewer, query, "all", null, cancellationToken);
        var schedules = await service.GetSchedulesAsync(viewer, query, cancellationToken);
        return Results.File(ReportsOverviewWorkbook.Create(overview, library, schedules), AssetOverviewWorkbook.ContentType, $"reports-{DateTime.UtcNow:yyyy-MM-dd}.xlsx");
    }

    private static Task<IResult> ListAsync<T>(ReportsOverviewQuery query, int page, int pageSize, Func<Task<List<T>>> load) =>
        DashboardLists.PageAsync<T>(query.Dates, "all", ["all"], page, pageSize, async _ => (await load(), null));

    private static ReportViewer ViewerOf(ICurrentUserAccessor accessor, ClaimsPrincipal principal)
    {
        var user = accessor.GetCurrentUser();
        static List<string> Clean(IEnumerable<string?> values) =>
            values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim().ToLowerInvariant()).Distinct().ToList();
        return new ReportViewer(
            user?.ClientId,
            Clean([user?.Id, user?.UserId, user?.UserName, principal.FindFirst(A360ClaimTypes.Email)?.Value]),
            Clean(principal.FindAll(A360ClaimTypes.Role).Select(c => c.Value)));
    }
}
