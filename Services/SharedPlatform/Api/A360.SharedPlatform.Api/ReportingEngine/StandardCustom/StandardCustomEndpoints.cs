using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.ReportingEngine.StandardCustom;

public sealed record RunReportRequest(Dictionary<string, string?>? Parameters, int? Skip, int? Take, bool? IncludeTotal);

public sealed record PreviewReportRequest(SaveReportCommand Report, Dictionary<string, string?>? Parameters, bool? IncludeTotal);

public sealed record CopyReportRequest(string? Name, string? Code);

/// <summary>
/// The builder's "Generate Report": runs the report as typed; with <c>Save</c> it is saved first (and scheduled when
/// <c>Schedule</c> is given, step 7 "Schedule &amp; Share").
/// </summary>
public sealed record GenerateReportRequest(SaveReportCommand Report, Dictionary<string, string?>? Parameters, bool? Save, SaveScheduleCommand? Schedule, int? Take);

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
        root.MapGet("/summary", SummaryAsync).WithName("GetReportingSummary");
        root.MapGet("/modules", ModulesAsync).WithName("GetReportingModules");
        root.MapGet("/builder", BuilderAsync).WithName("GetReportBuilder");

        var group = routes.MapGroup("/api/reporting-engine/reports").WithTags("Reporting Engine · Standard & Custom");
        group.MapGet("", SearchAsync).WithName("GetReports");
        group.MapPost("/preview", PreviewAsync).WithName("PreviewReport");
        group.MapPost("/generate", GenerateAsync).WithName("GenerateReport");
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
        ReportTypes = ReportTypes.All,
        Modules = ReportSources.Libraries,
        Visibilities = ReportVisibility.All,
        FieldTypes = ReportFieldTypes.All,
        Operators = ReportFieldTypes.All.ToDictionary(t => t, ReportOperators.For),
        NoValueOperators = ReportOperators.NoValue,
        Functions = ReportFunctions.All,
        DateBuckets = ReportDateBuckets.All,
        ChartTypes = ReportChartTypes.All,
        DateValues = new[] { "2026-12-31", "2026-12-31T08:00:00Z", "today", "today-7", "today+30", "now", "monthStart", "yearStart", "lastQuarterStart", "lastQuarterEnd" },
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
        source.Key, source.Name, source.Module, LibraryModule = source.Library, source.DateField, source.Description,
        Fields = source.Fields.Select(f => new { f.Key, f.Label, f.Type, f.Groupable, f.IsList, f.Values, Operators = ReportOperators.For(f.Type) })
    };

    /// <summary>
    /// The Report Library: ?kind=Standard|Custom&amp;module=Assets&amp;search=…; with page / pageSize a page with
    /// counts per kind ("Standard Reports (68)", "Custom Reports (56)"), else every match as a list.
    /// </summary>
    private static Task<IResult> SearchAsync(
        string? kind, string? category, string? source, string? module, string? type, string? search, int? page, int? pageSize, HttpContext context,
        ReportService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = await service.SearchAsync(null, category, source, search, caller, cancellationToken, module, type);
            var found = string.IsNullOrWhiteSpace(kind) ? all : all.Where(r => r.Report.Kind.Equals(kind.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            if (page is null && pageSize is null) return Results.Ok(found);
            var (number, size, skip) = ReportPaging.Of(page, pageSize, 6);
            return Results.Ok(new
            {
                Counts = new { Standard = all.Count(r => r.Report.Kind == ReportKinds.Standard), Custom = all.Count(r => r.Report.Kind == ReportKinds.Custom) },
                Result = ReportPaging.Page(await service.RowsAsync(found.Skip(skip).Take(size).ToList(), caller, cancellationToken), found.Count, number, size)
            });
        });

    /// <summary>A Report Library row: name, module badge, type badge, and what the caller may do.</summary>
    public static object Row(ReportSummary r, long runs = 0) => new
    {
        r.Report.Id, r.Report.Code, r.Report.Name, r.Report.Description, r.Module, Type = r.Report.Kind, r.ReportType, r.SourceName, r.Report.Category,
        r.Report.Visibility, r.Report.Owner, r.Report.UpdatedAt, r.CanRun, r.CanExport, r.CanEdit, Chart = r.Report.Chart?.Type, Runs = runs,
        ViewUrl = $"/api/reporting-engine/reports/{r.Report.Code}/data"
    };

    /// <summary>The cards: Total Reports, Standard, Custom, Scheduled Reports (active), Active Subscriptions.</summary>
    private static Task<IResult> SummaryAsync(
        HttpContext context, ReportService service, ReportScheduleRepository schedules, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = await service.SearchAsync(null, null, null, null, caller, cancellationToken);
            var everyone = caller.Actor.FullAccess || caller.Allows(A360Actions.View);
            var scheduled = await schedules.CountAsync(new ScheduleQuery(caller.ClientId, everyone ? null : caller.Actor.Keys, ReportScheduleStatus.Active, null, null, null, null),
                cancellationToken);
            return Results.Ok(new
            {
                TotalReports = all.Count, StandardReports = all.Count(r => r.Report.Kind == ReportKinds.Standard),
                CustomReports = all.Count(r => r.Report.Kind == ReportKinds.Custom), ScheduledReports = scheduled,
                ActiveSubscriptions = await schedules.ActiveRecipientsAsync(caller.ClientId, cancellationToken)
            });
        });

    /// <summary>The All Modules filter: library modules the caller can read, with their data sources.</summary>
    private static Task<IResult> ModulesAsync(HttpContext context, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, caller =>
            Task.FromResult(Results.Ok(ReportSources.All.Where(s => s.CanView(caller)).GroupBy(s => s.Library)
                .Select(g => new { Module = g.Key, Sources = g.Select(s => new { s.Key, s.Name }) }))));

    /// <summary>The Custom Report – Builder: its seven steps and the choices of each.</summary>
    private static Task<IResult> BuilderAsync(HttpContext context, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, caller => Task.FromResult(Results.Ok(new
        {
            Steps = new[]
            {
                new { Step = 1, Title = "Report Details", Fields = "Name*, Description, Module*, ReportType* (Tabular / Summary / Analytical)" },
                new { Step = 2, Title = "Data Source", Fields = "Source* (GET /api/reporting-engine/sources)" },
                new { Step = 3, Title = "Select Fields", Fields = "Columns [{ Field, Label }]" },
                new { Step = 4, Title = "Filters & Conditions", Fields = "Filters [{ Field, Operator, Value, ValueTo, Values, Parameter }], Parameters" },
                new { Step = 5, Title = "Grouping & Summary", Fields = "GroupBy [field, or dateField:month], Measures [{ Function, Field }], Sort" },
                new { Step = 6, Title = "Visualization", Fields = "Chart { Type, X, Y }" },
                new { Step = 7, Title = "Schedule & Share", Fields = "Visibility (Private / Team / Shared), Schedule (POST /reports/generate with Save and Schedule)" }
            },
            Modules = ReportSources.All.Where(s => s.CanView(caller)).Select(s => s.Library).Distinct(),
            Sources = ReportSources.All.Where(s => s.CanView(caller)).Select(Describe),
            ReportTypes = ReportTypes.All, ChartTypes = ReportChartTypes.All.Where(t => t != ReportChartTypes.KpiTable),
            Functions = ReportFunctions.All, DateBuckets = ReportDateBuckets.All, Visibilities = ReportVisibility.All,
            Frequencies = ScheduleFrequencies.All, Formats = ExportFormats.Cards.Select(c => new { c.Format, c.Label, c.Extension })
        })));

    private static Task<IResult> GenerateAsync(
        GenerateReportRequest request, HttpContext context, ReportService service, ReportScheduleService schedules, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (request.Save != true)
            {
                if (request.Schedule is not null) throw PlatformException.Invalid("Save the report to schedule it (Save: true)");
                var preview = await service.PreviewAsync(request.Report, request.Parameters, true, caller, cancellationToken);
                return Results.Ok(new { Report = (object?)null, Schedule = (object?)null, Result = preview });
            }

            var report = await service.CreateAsync(request.Report, caller, cancellationToken);
            await eventLogger.LogAsync(Entity, report.Id, $"{report.Code} {report.Name}", EventAction.Created, cancellationToken);
            ReportSchedule? schedule = null;
            if (request.Schedule is not null)
            {
                schedule = await schedules.CreateAsync(request.Schedule with { Report = report.Code }, caller, cancellationToken);
                await eventLogger.LogAsync("Report Schedule", schedule.Id, $"{schedule.Code} {schedule.Name}", EventAction.Created, cancellationToken);
            }

            var result = await service.RunAsync(report.Code, request.Parameters, new RunOptions(Take: Math.Clamp(request.Take ?? ReportService.PreviewRows, 1, 1000),
                IncludeTotal: true), caller, cancellationToken);
            return Results.Created($"/api/reporting-engine/reports/{report.Id}",
                new { Report = service.Summary(report, caller), Schedule = schedule is null ? null : ReportScheduleService.View(schedule), Result = result });
        });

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
