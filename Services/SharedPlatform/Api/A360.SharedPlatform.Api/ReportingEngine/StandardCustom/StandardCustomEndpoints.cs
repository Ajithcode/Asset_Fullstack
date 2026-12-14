using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.ReportingEngine.StandardCustom;

public sealed record RunReportRequest(Dictionary<string, string?>? Parameters, int? Skip, int? Take, bool? IncludeTotal);

public sealed record PreviewReportRequest(SaveReportCommand Report, Dictionary<string, string?>? Parameters, bool? IncludeTotal);

public sealed record CopyReportRequest(string? Name, string? Code);

/// <summary>
/// Standard &amp; Custom: the data sources, the report list (standard and custom), the report builder (create, change,
/// copy, delete, preview) and running reports.
/// </summary>
public static class StandardCustomEndpoints
{
    private const string Entity = "Report";
    private static readonly string[] RunReserved = ["skip", "take", "total"];

    public static void MapStandardCustomEndpoints(this IEndpointRouteBuilder routes)
    {
        var root = routes.MapGroup("/api/reporting-engine").WithTags("Reporting Engine · Standard & Custom");
        root.MapGet("/options", Options).WithName("GetReportingOptions");
        root.MapGet("/sources", SourcesAsync).WithName("GetReportSources");
        root.MapGet("/sources/{key}", SourceAsync).WithName("GetReportSource");

        var group = routes.MapGroup("/api/reporting-engine/reports").WithTags("Reporting Engine · Standard & Custom");
        group.MapGet("", SearchAsync).WithName("GetReports");
        group.MapPost("/preview", PreviewAsync).WithName("PreviewReport");
        group.MapGet("/{idOrCode}", GetAsync).WithName("GetReport");
        group.MapPost("", CreateAsync).WithName("CreateReport");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateReport");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteReport");
        group.MapPost("/{idOrCode}/copy", CopyAsync).WithName("CopyReport");
        group.MapGet("/{idOrCode}/data", DataAsync).WithName("GetReportData");
        group.MapPost("/{idOrCode}/run", RunAsync).WithName("RunReport");
    }

    private static IResult Options(ReportingEngineSettings settings) => Results.Ok(new
    {
        Kinds = ReportKinds.All,
        Visibilities = ReportVisibility.All,
        FieldTypes = ReportFieldTypes.All,
        Operators = ReportFieldTypes.All.ToDictionary(t => t, ReportOperators.For),
        NoValueOperators = ReportOperators.NoValue,
        Functions = ReportFunctions.All,
        DateBuckets = ReportDateBuckets.All,
        ChartTypes = ReportChartTypes.All,
        DateValues = new[] { "2026-12-31", "2026-12-31T08:00:00Z", "today", "today-7", "today+30", "now" },
        Limits = new
        {
            settings.MaxRows, settings.MaxExportRows, settings.ApiMaxPageSize, ReportService.PreviewRows, ReportDefinitions.MaxColumns,
            ReportDefinitions.MaxFilters, ReportDefinitions.MaxGroups, ReportDefinitions.MaxMeasures, ReportDefinitions.MaxParameters
        },
        settings.TimeZone
    });

    /// <summary>The data sources the caller's role can read, with their fields.</summary>
    private static Task<IResult> SourcesAsync(HttpContext context, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, caller =>
            Task.FromResult(Results.Ok(ReportSources.All.Where(s => s.CanView(caller)).Select(Describe))));

    private static Task<IResult> SourceAsync(
        string key, HttpContext context, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, caller =>
        {
            var source = ReportSources.Find(key);
            return Task.FromResult(source is not null && source.CanView(caller) ? Results.Ok(Describe(source)) : Results.NotFound(new { message = $"Data source {key} not found" }));
        });

    public static object Describe(ReportSource source) => new
    {
        source.Key, source.Name, source.Module, source.Description,
        Fields = source.Fields.Select(f => new { f.Key, f.Label, f.Type, f.Groupable, f.IsList, f.Values, Operators = ReportOperators.For(f.Type) })
    };

    private static Task<IResult> SearchAsync(
        string? kind, string? category, string? source, string? search, HttpContext context, ReportService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await service.SearchAsync(kind, category, source, search, caller, cancellationToken)));

    private static Task<IResult> GetAsync(
        string idOrCode, HttpContext context, ReportService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(service.Summary(await service.GetAsync(idOrCode, caller, cancellationToken), caller)));

    private static Task<IResult> CreateAsync(
        SaveReportCommand command, HttpContext context, ReportService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var report = await service.CreateAsync(command, caller, cancellationToken);
            await eventLogger.LogAsync(Entity, report.Id, $"{report.Code} {report.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/reporting-engine/reports/{report.Id}", service.Summary(report, caller));
        });

    private static Task<IResult> UpdateAsync(
        string id, SaveReportCommand command, HttpContext context, ReportService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var report = await service.UpdateAsync(id, command, caller, cancellationToken);
            await eventLogger.LogAsync(Entity, report.Id, $"{report.Code} {report.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(service.Summary(report, caller));
        });

    private static Task<IResult> DeleteAsync(
        string id, bool? force, HttpContext context, ReportService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var report = await service.DeleteAsync(id, force == true, caller, cancellationToken);
            await eventLogger.LogAsync(Entity, report.Id, $"{report.Code} {report.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        });

    private static Task<IResult> CopyAsync(
        string idOrCode, CopyReportRequest? request, HttpContext context, ReportService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var report = await service.CopyAsync(idOrCode, request?.Name, request?.Code, caller, cancellationToken);
            await eventLogger.LogAsync(Entity, report.Id, $"{report.Code} {report.Name} (copy of {report.CopiedFrom})", EventAction.Created, cancellationToken);
            return Results.Created($"/api/reporting-engine/reports/{report.Id}", service.Summary(report, caller));
        });

    /// <summary>Runs a report with its parameters in the query string (?from=today-7&amp;status=Received&amp;skip=0&amp;take=100&amp;total=true).</summary>
    private static Task<IResult> DataAsync(
        string idOrCode, int? skip, int? take, bool? total, HttpContext context, ReportService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await service.RunAsync(idOrCode, ReportHttp.Parameters(context, RunReserved), new RunOptions(skip ?? 0, take, total == true), caller, cancellationToken)));

    private static Task<IResult> RunAsync(
        string idOrCode, RunReportRequest? request, HttpContext context, ReportService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await service.RunAsync(idOrCode, request?.Parameters, new RunOptions(request?.Skip ?? 0, request?.Take, request?.IncludeTotal == true), caller,
                cancellationToken)));

    private static Task<IResult> PreviewAsync(
        PreviewReportRequest request, HttpContext context, ReportService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await service.PreviewAsync(request.Report, request.Parameters, request.IncludeTotal == true, caller, cancellationToken)));
}
