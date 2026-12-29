using ClosedXML.Excel;
using Microsoft.OpenApi.Models;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Sequences;
using A360.ReportAnalytics.Api.Analytics;
using A360.ReportAnalytics.Api.Analytics.Pages;
using A360.ReportAnalytics.Api.Contracts;
using A360.ReportAnalytics.Api.Validation;
using A360.ReportAnalytics.Domain.Entities;
using A360.ReportAnalytics.Repository.Repositories;
using A360.Security;

namespace A360.ReportAnalytics.Api.Endpoints;

/// <summary>Save View: filters holds the page's filter names (e.g. warehouse) plus datePreset, dateFrom, dateTo (yyyy-MM-dd) and timeZone.</summary>
public sealed record SaveAnalyticsPageViewRequest(string? ViewName, bool? IsDefault, Dictionary<string, string?>? Filters);

public sealed record AnalyticsPageViewResponse(
    string ViewId, string ViewName, bool IsBuiltIn, bool IsDefault, IReadOnlyDictionary<string, string?> Filters, DateTime? UpdatedAt);

public sealed record AnalyticsKpi(string Key, string Label, KpiWidgetData Data);

/// <summary>The whole page: kpis are the headline cards, view the charts and tables.</summary>
public sealed record AnalyticsPageOverviewResponse(
    DateTime GeneratedAt,
    IReadOnlyDictionary<string, string?> Filters,
    DashboardPeriodResponse Period,
    IReadOnlyList<AnalyticsKpi> Kpis,
    object View,
    IReadOnlyList<string> Unavailable);

public sealed record AnalyticsPageComparisonResponse(
    DateTime GeneratedAt,
    IReadOnlyDictionary<string, string?> Filters,
    DashboardPeriodResponse Period,
    DashboardPeriodResponse ComparePeriod,
    IReadOnlyList<AnalyticsKpi> Kpis,
    object View,
    object CompareView);

/// <summary>
/// The endpoints Inventory, Financial, Compliance, IoT / Utilization and Predictive Analytics share: filters, saved views, overview,
/// compare-periods and export. The figures come from each page's <see cref="IAnalyticsPage"/>.
/// </summary>
public static class AnalyticsPageEndpoints
{
    internal const string EntityType = "AnalyticsPageView";
    private const string BuiltInViewId = "all";
    private const string DefaultPreset = "This year";
    private const int MaxNameLength = 100;

    /// <summary>Periods these screens offer beyond the service's shared list. They stay relative in a saved view.</summary>
    private static readonly string[] ScreenPresets = ["Last quarter", "Last 12 months"];
    private static readonly string[] DateNames = ["datePreset", "dateFrom", "dateTo", "timeZone"];

    public static IEndpointRouteBuilder MapAnalyticsPages(this IEndpointRouteBuilder routes, params IAnalyticsPage[] pages)
    {
        foreach (var page in pages)
        {
            var name = page.GetType().Name.Replace("Page", string.Empty);
            var group = routes.MapGroup($"/api/{page.Key}").WithTags(page.Title);

            group.MapGet("/filters", Handler(http => FiltersAsync(page, http))).WithName($"Get{name}Filters");
            group.MapGet("/overview", Handler(http => OverviewAsync(page, http))).WithName($"Get{name}Overview")
                .WithOpenApi(operation => Describe(operation, page));
            group.MapGet("/compare-periods", Handler(http => CompareAsync(page, http))).WithName($"Compare{name}Periods")
                .WithOpenApi(operation => Describe(operation, page, "comparePreset", "compareFrom", "compareTo"));
            group.MapGet("/export", Handler(http => ExportAsync(page, http))).WithName($"Export{name}")
                .LogsExport(EntityType, page.Title).WithOpenApi(operation => Describe(operation, page));

            group.MapGet("/views", (HttpContext http, IAssetPerformanceViewRepository views) => ViewsAsync(page, http, views)).WithName($"Get{name}Views");
            group.MapPost("/views", (SaveAnalyticsPageViewRequest request, HttpContext http, IAssetPerformanceViewRepository views, ISequenceGenerator sequences, IEventLogger log) =>
                CreateViewAsync(page, request, http, views, sequences, log)).WithName($"Create{name}View");
            group.MapPut("/views/{viewId}", (string viewId, SaveAnalyticsPageViewRequest request, HttpContext http, IAssetPerformanceViewRepository views, IEventLogger log) =>
                UpdateViewAsync(page, viewId, request, http, views, log)).WithName($"Update{name}View");
            group.MapDelete("/views/{viewId}", (string viewId, HttpContext http, IAssetPerformanceViewRepository views, IEventLogger log) =>
                DeleteViewAsync(page, viewId, http, views, log)).WithName($"Delete{name}View");
        }

        return routes;
    }

    /// <summary>As a Delegate the returned result is written; a bare HttpContext lambda would bind to RequestDelegate, which discards it.</summary>
    internal static Delegate Handler(Func<HttpContext, Task<IResult>> handler) => handler;

    private static async Task<IResult> FiltersAsync(IAnalyticsPage page, HttpContext http)
    {
        var (context, problem) = await ContextAsync(page, http, ignoreFilters: true);
        return context is null ? problem! : Results.Ok(new { datePresets = InteractiveDashboardOptions.DatePresets.All.Concat(ScreenPresets), filters = await page.FilterOptionsAsync(context), lookups = await page.LookupsAsync(context) });
    }

    private static async Task<IResult> OverviewAsync(IAnalyticsPage page, HttpContext http)
    {
        var (context, problem) = await ContextAsync(page, http);
        if (context is null)
        {
            return problem!;
        }

        var current = await page.BuildAsync(context);
        var previous = await page.BuildAsync(context.Previous());
        return Results.Ok(new AnalyticsPageOverviewResponse(
            context.UtcNow, context.Filters, DashboardPeriodResponse.FromPeriod(context.Period), Kpis(current, previous), current.View, current.Unavailable));
    }

    /// <summary>The selected period against comparePreset or compareFrom / compareTo; without either, the previous period of the same length.</summary>
    private static async Task<IResult> CompareAsync(IAnalyticsPage page, HttpContext http)
    {
        var (context, problem) = await ContextAsync(page, http);
        if (context is null)
        {
            return problem!;
        }

        var query = http.Request.Query;
        var other = context.Previous();
        if (new[] { "comparePreset", "compareFrom", "compareTo" }.Any(name => !string.IsNullOrWhiteSpace(query[name])))
        {
            var errors = new Dictionary<string, string[]>();
            var period = ReadPeriod(query["comparePreset"], query["compareFrom"], query["compareTo"], context.Period.TimeZone, context.UtcNow, errors);
            if (period is null)
            {
                return Results.ValidationProblem(errors);
            }

            other = context.For(period);
        }

        var current = await page.BuildAsync(context);
        var compared = await page.BuildAsync(other);
        return Results.Ok(new AnalyticsPageComparisonResponse(
            context.UtcNow, context.Filters, DashboardPeriodResponse.FromPeriod(context.Period), DashboardPeriodResponse.FromPeriod(other.Period),
            Kpis(current, compared), current.View, compared.View));
    }

    private static async Task<IResult> ExportAsync(IAnalyticsPage page, HttpContext http)
    {
        var (context, problem) = await ContextAsync(page, http);
        if (context is null)
        {
            return problem!;
        }

        var current = await page.BuildAsync(context);
        var kpis = Kpis(current, await page.BuildAsync(context.Previous()));
        using var workbook = new XLWorkbook();
        AddSheet(workbook, new AnalyticsTable("Summary", ["Item", "Value", "Previous Period", "Change", "Change Unit"],
        [
            ["Period", $"{context.Period.From:dd MMM yyyy} – {context.Period.To:dd MMM yyyy}", null, null, null],
            .. context.Filters.Select(filter => (object?[])[filter.Key, filter.Value ?? "All", null, null, null]),
            .. kpis.Select(kpi => (object?[])[kpi.Label, kpi.Data.Value, kpi.Data.PreviousValue, kpi.Data.Change, kpi.Data.ChangeUnit]),
            .. current.Unavailable.Select(note => (object?[])["Not available", note, null, null, null])
        ]));
        foreach (var table in current.Tables)
        {
            AddSheet(workbook, table);
        }

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return Results.File(stream.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{page.Key}-{context.UtcNow:yyyyMMddHHmmss}.xlsx");
    }

    // ----- Saved views (private to their owner) -----

    private static async Task<IResult> ViewsAsync(IAnalyticsPage page, HttpContext http, IAssetPerformanceViewRepository views)
    {
        var user = User(http);
        var owner = CustomReportAccess.ViewerId(user);
        IReadOnlyList<AssetPerformanceView> saved = owner is null ? [] : await views.GetOwnedAsync(page.Key, owner, user?.TenantId, user?.ClientId, http.RequestAborted);
        var builtIn = new AnalyticsPageViewResponse(BuiltInViewId, $"All {page.Title}", true, saved.All(view => !view.IsDefault),
            FilterMap(page, null, DefaultPreset, null, null, ReportPeriods.DefaultTimeZone), null);
        return Results.Ok(saved.Select(view => ToResponse(page, view)).Prepend(builtIn).ToList());
    }

    private static async Task<IResult> CreateViewAsync(
        IAnalyticsPage page, SaveAnalyticsPageViewRequest request, HttpContext http, IAssetPerformanceViewRepository views, ISequenceGenerator sequences, IEventLogger log)
    {
        var user = User(http);
        if (CustomReportAccess.ViewerId(user) is not { } owner)
        {
            return Results.Unauthorized();
        }

        var view = new AssetPerformanceView
        {
            Page = page.Key, OwnerId = owner, OwnerName = user?.UserName, Status = "Active", TenantId = user?.TenantId, ClientId = user?.ClientId,
            CreatedBy = user?.UserName, CreatedAt = DateTime.UtcNow
        };
        if (await ApplyAsync(page, request, view, views, http) is { } errors)
        {
            return Results.ValidationProblem(errors);
        }

        view.ViewId = $"{page.ViewPrefix}-{await sequences.GetNextValueAsync($"{page.Key.Replace('-', '_')}_view", http.RequestAborted):D4}";
        await views.CreateAsync(view, http.RequestAborted);
        await SavedAsync(view, views, log, EventAction.Created, http);
        return Results.Created($"/api/{page.Key}/views/{view.ViewId}", ToResponse(page, view));
    }

    private static async Task<IResult> UpdateViewAsync(
        IAnalyticsPage page, string viewId, SaveAnalyticsPageViewRequest request, HttpContext http, IAssetPerformanceViewRepository views, IEventLogger log)
    {
        if (await OwnViewAsync(page, viewId, http, views) is not { } view)
        {
            return Results.NotFound();
        }

        if (await ApplyAsync(page, request, view, views, http) is { } errors)
        {
            return Results.ValidationProblem(errors);
        }

        if (!await views.UpdateAsync(view.Id, view, http.RequestAborted))
        {
            return Results.NotFound();
        }

        await SavedAsync(view, views, log, EventAction.Updated, http);
        return Results.Ok(ToResponse(page, view));
    }

    private static async Task<IResult> DeleteViewAsync(IAnalyticsPage page, string viewId, HttpContext http, IAssetPerformanceViewRepository views, IEventLogger log)
    {
        if (await OwnViewAsync(page, viewId, http, views) is not { } view || !await views.DeleteAsync(view.Id, http.RequestAborted))
        {
            return Results.NotFound();
        }

        await log.LogAsync(EntityType, view.Id, view.ViewName, EventAction.Deleted, http.RequestAborted);
        return Results.NoContent();
    }

    private static async Task<Dictionary<string, string[]>?> ApplyAsync(
        IAnalyticsPage page, SaveAnalyticsPageViewRequest request, AssetPerformanceView view, IAssetPerformanceViewRepository views, HttpContext http)
    {
        var errors = new Dictionary<string, string[]>();
        var name = request.ViewName?.Trim() ?? string.Empty;
        if (name.Length is 0 or > MaxNameLength)
        {
            errors["ViewName"] = [name.Length == 0 ? "ViewName is required" : $"ViewName must be {MaxNameLength} characters or fewer"];
        }
        else if (AnalyticsPageContext.Same(name, $"All {page.Title}")
                 || (await views.GetOwnedAsync(page.Key, view.OwnerId, view.TenantId, view.ClientId, http.RequestAborted))
                     .Any(other => other.Id != view.Id && AnalyticsPageContext.Same(other.ViewName, name)))
        {
            errors["ViewName"] = ["You already have a view with this name"];
        }

        var given = new Dictionary<string, string?>(request.Filters ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var unknown in given.Keys.Where(key => !DateNames.Concat(page.FilterNames).Contains(key, StringComparer.OrdinalIgnoreCase)))
        {
            errors[$"Filters.{unknown}"] = [$"Use one of: {string.Join(", ", page.FilterNames.Concat(DateNames))}"];
        }

        var period = ReadPeriod(given.GetValueOrDefault("datePreset"), given.GetValueOrDefault("dateFrom"), given.GetValueOrDefault("dateTo"),
            given.GetValueOrDefault("timeZone"), DateTime.UtcNow, errors);
        if (errors.Count > 0 || period is null)
        {
            return errors;
        }

        var custom = period.Preset == InteractiveDashboardOptions.CustomDatePreset;
        view.ViewName = name;
        view.IsDefault = request.IsDefault ?? view.IsDefault;
        view.UpdatedBy = User(http)?.UserName;
        view.UpdatedAt = DateTime.UtcNow;
        view.Filters = new AssetPerformanceFilters
        {
            PageFilters = page.FilterNames
                .Select(key => (Key: key, Value: InteractiveDashboardMappings.FilterValue(given.GetValueOrDefault(key))))
                .Where(filter => filter.Value is not null)
                .ToDictionary(filter => filter.Key, filter => filter.Value!),
            DatePreset = period.Preset,
            DateFrom = custom ? period.From.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc) : null,
            DateTo = custom ? period.To.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc) : null,
            TimeZone = period.TimeZone
        };
        return null;
    }

    private static async Task SavedAsync(AssetPerformanceView view, IAssetPerformanceViewRepository views, IEventLogger log, string action, HttpContext http)
    {
        if (view.IsDefault)
        {
            await views.ClearDefaultAsync(view.Page!, view.OwnerId, view.TenantId, view.ClientId, view.Id, http.RequestAborted);
        }

        await log.LogAsync(EntityType, view.Id, view.ViewName, action, http.RequestAborted);
    }

    private static async Task<AssetPerformanceView?> OwnViewAsync(IAnalyticsPage page, string viewId, HttpContext http, IAssetPerformanceViewRepository views)
    {
        var user = User(http);
        var view = await views.GetByViewIdAsync(viewId, http.RequestAborted);
        return view is not null && view.Page == page.Key && view.OwnerId is not null && view.OwnerId == CustomReportAccess.ViewerId(user)
               && view.TenantId == user?.TenantId && view.ClientId == user?.ClientId
            ? view
            : null;
    }

    private static AnalyticsPageViewResponse ToResponse(IAnalyticsPage page, AssetPerformanceView view) => new(
        view.ViewId, view.ViewName, false, view.IsDefault,
        FilterMap(page, view.Filters.PageFilters, view.Filters.DatePreset, view.Filters.DateFrom, view.Filters.DateTo, view.Filters.TimeZone), view.UpdatedAt);

    private static Dictionary<string, string?> FilterMap(
        IAnalyticsPage page, IReadOnlyDictionary<string, string>? values, string? preset, DateTime? from, DateTime? to, string? timeZone)
    {
        var map = page.FilterNames.ToDictionary(name => name, name => values?.GetValueOrDefault(name));
        map["datePreset"] = preset ?? DefaultPreset;
        map["dateFrom"] = from?.ToString("yyyy-MM-dd");
        map["dateTo"] = to?.ToString("yyyy-MM-dd");
        map["timeZone"] = timeZone ?? ReportPeriods.DefaultTimeZone;
        return map;
    }

    // ----- Request -----

    /// <summary>The saved view (viewId), then the query values over it ("all" clears one). Tenant and client come from the sign-in.</summary>
    internal static async Task<(AnalyticsPageContext? Context, IResult? Problem)> ContextAsync(IAnalyticsPage page, HttpContext http, bool ignoreFilters = false)
    {
        var services = http.RequestServices;
        var query = http.Request.Query;
        var user = User(http);
        AssetPerformanceFilters? saved = null;
        var viewId = query["viewId"].ToString();
        if (!ignoreFilters && viewId.Length > 0 && !AnalyticsPageContext.Same(viewId, BuiltInViewId))
        {
            var view = await OwnViewAsync(page, viewId, http, services.GetRequiredService<IAssetPerformanceViewRepository>());
            if (view is null)
            {
                return (null, Results.ValidationProblem(new Dictionary<string, string[]> { ["ViewId"] = [$"View '{viewId}' was not found"] }));
            }

            saved = view.Filters;
        }

        var filters = page.FilterNames.ToDictionary(
            name => name,
            name => ignoreFilters ? null : query.ContainsKey(name) ? InteractiveDashboardMappings.FilterValue(query[name]) : saved?.PageFilters?.GetValueOrDefault(name));

        var errors = new Dictionary<string, string[]>();
        var utcNow = DateTime.UtcNow;
        var dated = new[] { "datePreset", "from", "to" }.Any(name => !string.IsNullOrWhiteSpace(query[name]));
        var zone = string.IsNullOrWhiteSpace(query["timeZone"]) ? saved?.TimeZone : query["timeZone"].ToString();
        var period = dated || saved is null
            ? ReadPeriod(query["datePreset"], query["from"], query["to"], zone, utcNow, errors)
            : ReadPeriod(saved.DatePreset, saved.DateFrom?.ToString("yyyy-MM-dd"), saved.DateTo?.ToString("yyyy-MM-dd"), zone, utcNow, errors);
        if (period is null)
        {
            return (null, Results.ValidationProblem(errors));
        }

        return (new AnalyticsPageContext(
            services.GetRequiredService<IAnalyticsSourceRepository>(), services.GetRequiredService<IDashboardDataRepository>(),
            user?.TenantId, user?.ClientId, filters, period, utcNow, http.RequestAborted), null);
    }

    internal static DashboardPeriod? ReadPeriod(string? preset, string? from, string? to, string? timeZone, DateTime utcNow, Dictionary<string, string[]> errors)
    {
        DateOnly? Read(string name, string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            if (DateOnly.TryParseExact(value.Trim(), "yyyy-MM-dd", out var date))
            {
                return date;
            }

            errors[name] = [$"{name} must be a date such as 2026-01-31"];
            return null;
        }

        var start = Read("From", from);
        var end = Read("To", to);
        if (string.IsNullOrWhiteSpace(preset))
        {
            preset = string.IsNullOrWhiteSpace(from) && string.IsNullOrWhiteSpace(to) ? DefaultPreset : InteractiveDashboardOptions.CustomDatePreset;
        }

        ReportPeriods.TryGetTimeZone(timeZone, out var zone);
        var zoneName = string.IsNullOrWhiteSpace(timeZone) ? ReportPeriods.DefaultTimeZone : timeZone.Trim();
        var relative = ScreenPresets.FirstOrDefault(name => AnalyticsPageContext.Same(name, preset));
        if (AnalyticsPageContext.Same(preset, "Year to date"))
        {
            preset = DefaultPreset;
        }
        else if (relative is not null)
        {
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcNow, zone));
            var quarter = new DateOnly(today.Year, (today.Month - 1) / 3 * 3 + 1, 1);
            (preset, start, end) = relative == "Last quarter"
                ? (InteractiveDashboardOptions.CustomDatePreset, quarter.AddMonths(-3), quarter.AddDays(-1))
                : (InteractiveDashboardOptions.CustomDatePreset, new DateOnly(today.Year, today.Month, 1).AddMonths(-11), today);
        }

        if (errors.Count == 0)
        {
            new DashboardFiltersRequest(null, null, null, preset, start, end, timeZone).ValidateFilters(errors, "Filters");
        }

        if (errors.Count > 0)
        {
            return null;
        }

        var period = DashboardPeriods.Resolve(InteractiveDashboardOptions.DatePresets.Normalize(preset)!, start, end, zone, zoneName, utcNow);
        return relative is null ? period : period with { Preset = relative };
    }

    internal static CurrentUser? User(HttpContext http) => http.RequestServices.GetRequiredService<ICurrentUserAccessor>().GetCurrentUser();

    private static List<AnalyticsKpi> Kpis(AnalyticsPageResult current, AnalyticsPageResult previous) => current.Metrics
        .Select(metric => new AnalyticsKpi(metric.Key, metric.Label, DashboardWidgetCalculator.Kpi(
            metric.Value, previous.Metrics.FirstOrDefault(other => other.Key == metric.Key)?.Value, metric.Format, metric.PercentChange)))
        .ToList();

    private static void AddSheet(XLWorkbook workbook, AnalyticsTable table)
    {
        var sheet = workbook.AddWorksheet(table.Name);
        for (var column = 0; column < table.Headers.Count; column++)
        {
            sheet.Cell(1, column + 1).Value = table.Headers[column];
        }

        sheet.Row(1).Style.Font.Bold = true;
        var row = 2;
        foreach (var values in table.Rows)
        {
            for (var column = 0; column < values.Length; column++)
            {
                sheet.Cell(row, column + 1).Value = XLCellValue.FromObject(values[column]);
            }

            row++;
        }

        sheet.Columns().AdjustToContents(1, Math.Min(row, 500));
    }

    private static OpenApiOperation Describe(OpenApiOperation operation, IAnalyticsPage page, params string[] more)
    {
        foreach (var name in new[] { "viewId", "datePreset", "from", "to", "timeZone" }.Concat(page.FilterNames).Concat(more))
        {
            operation.Parameters.Add(new OpenApiParameter { Name = name, In = ParameterLocation.Query, Schema = new OpenApiSchema { Type = "string" } });
        }

        return operation;
    }
}
