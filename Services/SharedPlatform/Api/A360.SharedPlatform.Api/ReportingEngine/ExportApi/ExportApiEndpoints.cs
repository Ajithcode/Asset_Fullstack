using A360.Security;

namespace A360.SharedPlatform.Api.ReportingEngine.ExportApi;

public sealed record ExportReportRequest(string? Format, Dictionary<string, string?>? Parameters);

public sealed record ExportQueryRequest(string? Format, SaveReportCommand Report, Dictionary<string, string?>? Parameters);

public sealed record ApiQueryRequest(SaveReportCommand Report, Dictionary<string, string?>? Parameters, int? Page, int? PageSize, bool? IncludeTotal);

/// <summary>
/// Export API: report files (/api/reporting-engine/exports) and a versioned, paged JSON API for other systems
/// (/api/reporting-engine/v1), with the export log. Callers are signed-in people or services (service token).
/// </summary>
public static class ExportApiEndpoints
{
    private static readonly string[] FileReserved = ["format"];
    private static readonly string[] PageReserved = ["page", "pageSize", "total"];

    public static void MapExportApiEndpoints(this IEndpointRouteBuilder routes)
    {
        var exports = routes.MapGroup("/api/reporting-engine/exports").WithTags("Reporting Engine · Export API");
        exports.MapGet("/formats", () => Results.Ok(new { Formats = ExportFormats.All, Channels = ExportChannels.All })).WithName("GetExportFormats");
        exports.MapGet("/reports/{idOrCode}", ReportFileGetAsync).WithName("ExportReport");
        exports.MapPost("/reports/{idOrCode}", ReportFilePostAsync).WithName("ExportReportWithParameters");
        exports.MapPost("/query", QueryFileAsync).WithName("ExportQuery");
        exports.MapGet("/history", HistoryAsync).WithName("GetExportHistory");

        var api = routes.MapGroup("/api/reporting-engine/v1").WithTags("Reporting Engine · Export API");
        api.MapGet("/sources", SourcesAsync).WithName("ExportApiSources");
        api.MapGet("/reports", CatalogAsync).WithName("ExportApiReports");
        api.MapGet("/reports/{idOrCode}/schema", SchemaAsync).WithName("ExportApiReportSchema");
        api.MapGet("/reports/{idOrCode}/rows", RowsAsync).WithName("ExportApiReportRows");
        api.MapPost("/query", QueryRowsAsync).WithName("ExportApiQuery");
    }

    private static string? Ip(HttpContext context) =>
        context.Request.Headers["X-Forwarded-For"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault()
        ?? context.Connection.RemoteIpAddress?.ToString();

    private static IResult File(HttpContext context, ExportFile file)
    {
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["Cache-Control"] = "private, no-store";
        context.Response.Headers["X-Report-Rows"] = file.Rows.ToString(System.Globalization.CultureInfo.InvariantCulture);
        context.Response.Headers["X-Report-Limit-Reached"] = file.LimitReached ? "true" : "false";
        return Results.File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>Downloads a report; parameters in the query string (?format=xlsx&amp;from=today-30).</summary>
    private static Task<IResult> ReportFileGetAsync(
        string idOrCode, string? format, HttpContext context, ExportService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            File(context, await service.ReportFileAsync(idOrCode, format, ReportHttp.Parameters(context, FileReserved), caller, Ip(context), cancellationToken)));

    private static Task<IResult> ReportFilePostAsync(
        string idOrCode, ExportReportRequest? request, HttpContext context, ExportService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            File(context, await service.ReportFileAsync(idOrCode, request?.Format, request?.Parameters, caller, Ip(context), cancellationToken)));

    private static Task<IResult> QueryFileAsync(
        ExportQueryRequest request, HttpContext context, ExportService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            File(context, await service.QueryFileAsync(request.Report, request.Format, request.Parameters, caller, Ip(context), cancellationToken)));

    private static Task<IResult> HistoryAsync(
        bool? mine, string? report, string? channel, DateTime? from, DateTime? to, int? limit, HttpContext context, ExportService service,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await service.HistoryAsync(mine == true, report, channel, from, to, limit, caller, cancellationToken)));

    private static Task<IResult> SourcesAsync(HttpContext context, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, caller =>
            Task.FromResult(Results.Ok(ReportSources.All.Where(s => s.CanView(caller)).Select(StandardCustomEndpoints.Describe))));

    /// <summary>The reports the caller may take out through the API, with their columns and parameters.</summary>
    private static Task<IResult> CatalogAsync(
        string? source, string? search, HttpContext context, ReportService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var found = await service.SearchAsync(null, null, source, search, caller, cancellationToken);
            return Results.Ok(found.Where(r => r.CanExport).Select(r => Schema(r.Report, r.SourceName)));
        });

    private static Task<IResult> SchemaAsync(
        string idOrCode, HttpContext context, ReportService service, ReportRunner runner, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var report = await service.GetAsync(idOrCode, caller, cancellationToken);
            var plan = runner.Plan(report);
            return Results.Ok(new { Report = Schema(report, plan.Source.Name), Columns = plan.Output });
        });

    private static object Schema(ReportDefinition report, string sourceName) => new
    {
        report.Id, report.Code, report.Name, report.Description, report.Kind, report.Category, report.Source, SourceName = sourceName, report.RowLimit,
        Parameters = report.Parameters.Select(p => new { p.Name, p.Label, p.Type, p.Required, p.Default, p.Options }),
        RowsUrl = $"/api/reporting-engine/v1/reports/{report.Code}/rows"
    };

    /// <summary>A page of a report's rows (?page=1&amp;pageSize=500&amp;total=true plus the report's parameters).</summary>
    private static Task<IResult> RowsAsync(
        string idOrCode, int? page, int? pageSize, bool? total, HttpContext context, ExportService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await service.ReportPageAsync(idOrCode, page, pageSize, total == true, ReportHttp.Parameters(context, PageReserved), caller, Ip(context),
                cancellationToken)));

    /// <summary>An ad-hoc query (same shape as a custom report, not saved), paged.</summary>
    private static Task<IResult> QueryRowsAsync(
        ApiQueryRequest request, HttpContext context, ExportService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await service.QueryPageAsync(request.Report, request.Page, request.PageSize, request.IncludeTotal == true, request.Parameters, caller,
                Ip(context), cancellationToken)));
}
