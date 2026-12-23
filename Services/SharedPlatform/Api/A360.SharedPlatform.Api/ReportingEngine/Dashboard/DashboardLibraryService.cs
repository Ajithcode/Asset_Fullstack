using System.Globalization;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.ReportingEngine.Dashboard;

public sealed record SaveKpiCommand(
    string? Name = null,
    string? Description = null,
    string? Module = null,
    string? ReportCode = null,
    string? Measure = null,
    string? OfReportCode = null,
    Dictionary<string, string>? Parameters = null,
    string? Format = null,
    string? Unit = null,
    int? Decimals = null,
    double? Target = null,
    string? Comparison = null,
    double? TolerancePercent = null,
    bool? ShowAsCard = null,
    int? CardOrder = null,
    int? TrendDays = null,
    string? Visibility = null,
    List<string>? TeamRoles = null,
    long? Revision = null);

public sealed record SaveLibraryWidgetCommand(
    string? Name = null,
    string? Description = null,
    string? Module = null,
    string? Type = null,
    string? ReportCode = null,
    string? Measure = null,
    List<string>? KpiCodes = null,
    Dictionary<string, string>? Parameters = null,
    int? MaxRows = null,
    int? W = null,
    int? H = null,
    string? Visibility = null,
    List<string>? TeamRoles = null,
    long? Revision = null);

/// <summary>A KPI's figure now: value, target, status ("On Track" / "At Risk" / "Off Track") and trend against <c>TrendDays</c> ago.</summary>
public sealed record KpiValue(
    string Code, string Name, string? Module, double? Value, string Display, double? Target, string? TargetDisplay, string Status, double? Previous,
    double? TrendPercent, string? Trend, int TrendDays, string? Error);

/// <summary>
/// KPIs (KPI tab) and the Widget Library. Values come from reports, run as the caller (their data permissions); a value
/// is kept for the trend only from callers who see the whole client.
/// </summary>
public sealed class DashboardLibraryService(
    ReportKpiRepository kpis,
    KpiSnapshotRepository snapshots,
    LibraryWidgetRepository widgets,
    ReportDefinitionRepository reports,
    ReportRunner runner,
    ReportingNumbers numbers,
    ReportingEngineSettings settings)
{
    // ── KPIs ────────────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<ReportKpi>> KpisAsync(string? kind, string? module, string? search, bool cardsOnly, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var found = await kpis.SearchAsync(ReportHttp.Viewer(caller), kind, null, search,
            string.IsNullOrWhiteSpace(module) ? null : ReportKpiRepository.ModuleIs(module), cancellationToken);
        return found.Where(k => !cardsOnly || k.ShowAsCard).OrderBy(k => cardsOnly ? k.CardOrder : 0).ThenBy(k => k.Code).ToList();
    }

    public async Task<ReportKpi> KpiAsync(string idOrCode, PlatformCaller caller, CancellationToken cancellationToken) =>
        await kpis.FindAsync(idOrCode, ReportHttp.Viewer(caller), cancellationToken) ?? throw PlatformException.NotFound($"KPI {idOrCode} not found");

    public async Task<ReportKpi> SaveKpiAsync(string? id, SaveKpiCommand command, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var kpi = id is null
            ? new ReportKpi
            {
                ClientId = caller.ClientId, TenantId = caller.TenantId, Kind = ReportKinds.Custom, Status = "Active", Owner = caller.Actor.Name,
                OwnerKeys = caller.Actor.Keys.ToList(), CreatedAt = now, CreatedBy = caller.Actor.Name, Revision = 1, Visibility = ReportVisibility.Private
            }
            : await EditableAsync(await KpiAsync(id, caller, cancellationToken), caller);
        if (id is not null && command.Revision is { } revision && revision != kpi.Revision)
        {
            throw PlatformException.Conflict($"{kpi.Code} was changed by someone else (revision {kpi.Revision}); reload it and try again");
        }

        kpi.Name = ReportText.Clean(command.Name, 120) ?? (id is null ? throw PlatformException.Invalid("Name is required") : kpi.Name);
        if (command.Description is not null) kpi.Description = ReportText.Clean(command.Description, 500);
        if (command.ReportCode is not null || id is null)
        {
            var report = await ReportAsync(command.ReportCode, "Report", caller, cancellationToken);
            var plan = runner.Plan(report);
            if (plan.Measures.Count == 0) throw PlatformException.Invalid($"{report.Code} has no total (count, sum …) to show as a KPI");
            kpi.ReportCode = report.Code;
            kpi.Module ??= ReportService.ModuleOf(report.Module, plan.Source);
        }

        if (command.Measure is not null || command.ReportCode is not null)
        {
            var plan = runner.Plan(await ReportAsync(kpi.ReportCode, "Report", caller, cancellationToken));
            kpi.Measure = command.Measure is null ? kpi.Measure
                : plan.Measures.FirstOrDefault(m => m.Key.Equals(command.Measure.Trim(), StringComparison.OrdinalIgnoreCase))?.Key
                  ?? throw PlatformException.Invalid($"{kpi.ReportCode} has no total called {command.Measure} ({string.Join(", ", plan.Measures.Select(m => m.Key))})");
        }

        if (command.OfReportCode is not null)
        {
            kpi.OfReportCode = command.OfReportCode.Length == 0 ? null : (await ReportAsync(command.OfReportCode, "Of report", caller, cancellationToken)).Code;
        }

        if (command.Module is not null) kpi.Module = ReportText.Clean(command.Module, 80);
        if (command.Parameters is not null) kpi.Parameters = Values(command.Parameters);
        if (command.Format is not null) kpi.Format = ReportText.Pick(command.Format, KpiFormats.All) ?? throw PlatformException.Invalid($"Format is one of {string.Join(", ", KpiFormats.All)}");
        if (kpi.OfReportCode is not null && command.Format is null) kpi.Format = KpiFormats.Percent;
        if (command.Unit is not null) kpi.Unit = ReportText.Clean(command.Unit, 20);
        if (command.Decimals is not null) kpi.Decimals = Math.Clamp(command.Decimals.Value, 0, 4);
        if (command.Target is not null) kpi.Target = double.IsFinite(command.Target.Value) ? command.Target : throw PlatformException.Invalid("Target must be a number");
        if (command.Comparison is not null) kpi.Comparison = KpiComparisons.Parse(command.Comparison) ?? throw PlatformException.Invalid("Comparison is gte (≥), lte (≤) or eq (=)");
        if (command.TolerancePercent is not null) kpi.TolerancePercent = Math.Clamp(command.TolerancePercent.Value, 0, 100);
        if (command.ShowAsCard is not null) kpi.ShowAsCard = command.ShowAsCard.Value;
        if (command.CardOrder is not null) kpi.CardOrder = command.CardOrder.Value;
        if (command.TrendDays is not null) kpi.TrendDays = command.TrendDays is >= 1 and <= 366 ? command.TrendDays.Value : throw PlatformException.Invalid("Trend period is 1 to 366 days");
        SetVisibility(kpi, command.Visibility, command.TeamRoles, caller);

        kpi.UpdatedAt = now;
        kpi.UpdatedBy = caller.Actor.Name;
        if (id is null)
        {
            kpi.Code = await numbers.KpiAsync(caller.ClientId, cancellationToken);
            await kpis.CreateAsync(kpi, cancellationToken);
            return kpi;
        }

        kpi.Revision++;
        return await kpis.ReplaceIfRevisionAsync(kpi, cancellationToken) ? kpi : throw PlatformException.Conflict($"{kpi.Code} was changed by someone else; reload it");
    }

    public async Task<ReportKpi> DeleteKpiAsync(string id, PlatformCaller caller, ReportingDatabase holder, CancellationToken cancellationToken)
    {
        var kpi = await EditableAsync(await KpiAsync(id, caller, cancellationToken), caller, A360Actions.Delete);
        if (await kpis.UsedByAsync(kpi.Code, kpi.ClientId, holder.Database, cancellationToken)) throw PlatformException.Conflict($"{kpi.Code} is shown on a dashboard; remove it there first");
        kpi.IsDeleted = true;
        kpi.Revision++;
        await kpis.ReplaceIfRevisionAsync(kpi, cancellationToken);
        return kpi;
    }

    /// <summary>The KPI's value now, as the caller sees it.</summary>
    public async Task<KpiValue> EvaluateAsync(ReportKpi kpi, PlatformCaller caller, CancellationToken cancellationToken)
    {
        try
        {
            var value = await MeasureAsync(kpi.ReportCode, kpi.Measure, kpi.Parameters, caller, cancellationToken);
            if (kpi.OfReportCode is not null)
            {
                var of = await MeasureAsync(kpi.OfReportCode, null, kpi.Parameters, caller, cancellationToken);
                value = of == 0 ? 0 : value / of * 100;
            }

            var zone = ReportText.Zone(settings.TimeZone).Zone;
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone));
            var previous = await snapshots.OnOrBeforeAsync(caller.ClientId, kpi.Code, Day(today.AddDays(-kpi.TrendDays)), cancellationToken);
            if (ReportAccess.SeesWholeClient(caller)) await snapshots.PutAsync(caller.ClientId, kpi.Code, Day(today), value, DateTime.UtcNow, cancellationToken);
            double? trend = previous is null || previous.Value == 0 ? null : Math.Round((value - previous.Value) / Math.Abs(previous.Value) * 100, 1);
            return new KpiValue(kpi.Code, kpi.Name, kpi.Module, value, Display(kpi, value), kpi.Target,
                kpi.Target is { } target ? $"{KpiComparisons.Symbol(kpi.Comparison)} {Display(kpi, target)}" : null, StatusOf(kpi, value), previous?.Value, trend,
                trend is null ? null : $"{(trend >= 0 ? "+" : "")}{trend.Value.ToString("0.0", CultureInfo.InvariantCulture)}%", kpi.TrendDays, null);
        }
        catch (PlatformException refusal)
        {
            return new KpiValue(kpi.Code, kpi.Name, kpi.Module, null, "—", kpi.Target, null, KpiStatuses.NoTarget, null, null, null, kpi.TrendDays, refusal.Message);
        }
    }

    public async Task<IReadOnlyList<KpiValue>> EvaluateAsync(IEnumerable<string> codes, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var values = new List<KpiValue>();
        foreach (var code in codes)
        {
            var kpi = await kpis.GetByCodeAsync(code, ReportHttp.Viewer(caller), cancellationToken);
            values.Add(kpi is null
                ? new KpiValue(code, code, null, null, "—", null, null, KpiStatuses.NoTarget, null, null, null, 0, $"KPI {code} was deleted or isn't shared with you")
                : await EvaluateAsync(kpi, caller, cancellationToken));
        }

        return values;
    }

    public Task<IReadOnlyList<KpiSnapshot>> HistoryAsync(ReportKpi kpi, int days, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var zone = ReportText.Zone(settings.TimeZone).Zone;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone));
        return snapshots.HistoryAsync(caller.ClientId, kpi.Code, Day(today.AddDays(-Math.Clamp(days, 1, 366))), cancellationToken);
    }

    public static string StatusOf(ReportKpi kpi, double value)
    {
        if (kpi.Target is not { } target) return KpiStatuses.NoTarget;
        var met = kpi.Comparison switch
        {
            KpiComparisons.AtMost => value <= target,
            KpiComparisons.Equal => Math.Abs(value - target) < 1e-9,
            _ => value >= target
        };
        if (met) return KpiStatuses.OnTrack;
        var gap = target == 0 ? double.PositiveInfinity : Math.Abs(value - target) / Math.Abs(target) * 100;
        return gap <= kpi.TolerancePercent ? KpiStatuses.AtRisk : KpiStatuses.OffTrack;
    }

    public static string Display(ReportKpi kpi, double value)
    {
        // Decimals is fixed (98 at one decimal reads 98.0%); a percent with none set may still show one if it has it.
        var optional = Math.Max(0, (kpi.Format == KpiFormats.Percent ? 1 : 0) - kpi.Decimals);
        var number = value.ToString("#,0." + new string('0', kpi.Decimals) + new string('#', optional), CultureInfo.InvariantCulture);
        return kpi.Format switch
        {
            KpiFormats.Percent => number + "%",
            _ => kpi.Unit is { Length: > 0 } unit ? $"{number} {unit}" : number
        };
    }

    private async Task<double> MeasureAsync(string reportCode, string? measure, Dictionary<string, string> parameters, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var report = await reports.GetByCodeAsync(reportCode, ReportHttp.Viewer(caller), cancellationToken)
                     ?? throw PlatformException.NotFound($"Report {reportCode} was deleted or isn't shared with you");
        var result = await runner.RunAsync(report, parameters.ToDictionary(p => p.Key, p => (string?)p.Value), caller, new RunOptions(Take: 1000), cancellationToken);
        var column = result.Columns.FirstOrDefault(c => c.Role == "measure" && (measure is null || c.Key.Equals(measure, StringComparison.OrdinalIgnoreCase)))
                     ?? throw PlatformException.Invalid($"{reportCode} has no total {measure}");
        // Grouped reports: the KPI is the sum of the groups (counts, sums).
        return result.Rows.Select(r => r.GetValueOrDefault(column.Key)).OfType<IConvertible>().Sum(v => v.ToDouble(CultureInfo.InvariantCulture));
    }

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // ── Widget Library ──────────────────────────────────────────────────────

    public async Task<IReadOnlyList<LibraryWidget>> WidgetsAsync(string? kind, string? module, string? type, string? search, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var found = await widgets.SearchAsync(ReportHttp.Viewer(caller), kind, null, search, null, cancellationToken);
        return found
            .Where(w => string.IsNullOrWhiteSpace(module) || module.Equals("All Modules", StringComparison.OrdinalIgnoreCase) || (w.Module ?? "").Equals(module.Trim(), StringComparison.OrdinalIgnoreCase))
            .Where(w => string.IsNullOrWhiteSpace(type) || w.Type.Equals(ReportChartTypes.Parse(type) ?? type, StringComparison.OrdinalIgnoreCase))
            .OrderBy(w => w.Kind).ThenBy(w => w.Code).ToList();
    }

    public async Task<LibraryWidget> WidgetAsync(string idOrCode, PlatformCaller caller, CancellationToken cancellationToken) =>
        await widgets.FindAsync(idOrCode, ReportHttp.Viewer(caller), cancellationToken)
        ?? (await widgets.SearchAsync(ReportHttp.Viewer(caller), null, null, null, null, cancellationToken))
            .FirstOrDefault(w => w.Name.Equals(idOrCode.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? throw PlatformException.NotFound($"Widget {idOrCode} isn't in the Widget Library");

    public async Task<LibraryWidget> SaveWidgetAsync(string? id, SaveLibraryWidgetCommand command, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var widget = id is null
            ? new LibraryWidget
            {
                ClientId = caller.ClientId, TenantId = caller.TenantId, Kind = ReportKinds.Custom, Status = "Active", Owner = caller.Actor.Name,
                OwnerKeys = caller.Actor.Keys.ToList(), CreatedAt = now, CreatedBy = caller.Actor.Name, Revision = 1, Visibility = ReportVisibility.Private
            }
            : await EditableAsync(await WidgetAsync(id, caller, cancellationToken), caller);
        if (id is not null && command.Revision is { } revision && revision != widget.Revision)
        {
            throw PlatformException.Conflict($"{widget.Code} was changed by someone else (revision {widget.Revision}); reload it and try again");
        }

        widget.Name = ReportText.Clean(command.Name, 120) ?? (id is null ? throw PlatformException.Invalid("Name is required") : widget.Name);
        if (command.Description is not null) widget.Description = ReportText.Clean(command.Description, 500);
        if (command.Type is not null || id is null)
        {
            widget.Type = ReportChartTypes.Parse(command.Type) ?? throw PlatformException.Invalid($"Type is one of {string.Join(", ", ReportChartTypes.All)}");
        }

        if (command.KpiCodes is not null) widget.KpiCodes = await KpiCodesAsync(command.KpiCodes, caller, cancellationToken);
        if (command.ReportCode is not null) widget.ReportCode = command.ReportCode.Length == 0 ? null : (await ReportAsync(command.ReportCode, "Report", caller, cancellationToken)).Code;
        if (command.Measure is not null) widget.Measure = ReportText.Clean(command.Measure, 60);
        if (command.Parameters is not null) widget.Parameters = Values(command.Parameters);
        if (command.MaxRows is not null) widget.MaxRows = Math.Clamp(command.MaxRows.Value, 0, 1000);
        if (command.W is not null) widget.W = Math.Clamp(command.W.Value, 1, 12);
        if (command.H is not null) widget.H = Math.Clamp(command.H.Value, 1, 12);
        if (widget.Type == ReportChartTypes.KpiTable)
        {
            if (widget.KpiCodes.Count == 0) throw PlatformException.Invalid("A KPI table needs its KPIs (KpiCodes)");
            widget.ReportCode = null;
        }
        else
        {
            var report = await ReportAsync(widget.ReportCode, "Report", caller, cancellationToken);
            var plan = runner.Plan(report);
            DashboardService.CheckType(widget.Type, plan, widget.Measure, "Widget");
            widget.Module ??= ReportService.ModuleOf(report.Module, plan.Source);
        }

        if (command.Module is not null) widget.Module = ReportText.Clean(command.Module, 80);
        SetVisibility(widget, command.Visibility, command.TeamRoles, caller);
        widget.UpdatedAt = now;
        widget.UpdatedBy = caller.Actor.Name;
        if (id is null)
        {
            widget.Code = await numbers.WidgetAsync(caller.ClientId, cancellationToken);
            await widgets.CreateAsync(widget, cancellationToken);
            return widget;
        }

        widget.Revision++;
        return await widgets.ReplaceIfRevisionAsync(widget, cancellationToken) ? widget : throw PlatformException.Conflict($"{widget.Code} was changed by someone else; reload it");
    }

    public async Task<LibraryWidget> DeleteWidgetAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var widget = await EditableAsync(await WidgetAsync(id, caller, cancellationToken), caller, A360Actions.Delete);
        widget.IsDeleted = true;
        widget.Revision++;
        await widgets.ReplaceIfRevisionAsync(widget, cancellationToken);
        return widget;
    }

    /// <summary>KPI codes the caller can see, in the order given.</summary>
    public async Task<List<string>> KpiCodesAsync(IEnumerable<string> codes, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var result = new List<string>();
        foreach (var code in codes.Select(c => c?.Trim()).OfType<string>().Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(20))
        {
            var kpi = await kpis.GetByCodeAsync(code, ReportHttp.Viewer(caller), cancellationToken) ?? throw PlatformException.Invalid($"KPI {code} not found");
            result.Add(kpi.Code);
        }

        return result;
    }

    private async Task<ReportDefinition> ReportAsync(string? code, string what, PlatformCaller caller, CancellationToken cancellationToken) =>
        await reports.GetByCodeAsync(code?.Trim() ?? throw PlatformException.Invalid($"{what}: choose a report"), ReportHttp.Viewer(caller), cancellationToken)
        ?? throw PlatformException.Invalid($"{what}: report {code} not found");

    private static Dictionary<string, string> Values(Dictionary<string, string> values)
    {
        if (values.Count > 30 || values.Any(v => !ReportText.IsKey(v.Key) || v.Value?.Length > 500)) throw PlatformException.Invalid("Parameters: at most 30, valid names, short values");
        return values.Where(v => !string.IsNullOrWhiteSpace(v.Value)).ToDictionary(v => v.Key, v => v.Value.Trim(), StringComparer.OrdinalIgnoreCase);
    }

    private static void SetVisibility(IReportCatalogItem item, string? visibility, List<string>? teamRoles, PlatformCaller caller)
    {
        if (visibility is null && teamRoles is null) return;
        var chosen = visibility is null ? item.Visibility
            : ReportVisibility.Parse(visibility) ?? throw PlatformException.Invalid($"Visibility is one of {string.Join(", ", ReportVisibility.All)}");
        if (ReportVisibility.IsShared(chosen) && chosen != item.Visibility && !caller.Allows(A360Actions.Create))
        {
            throw PlatformException.Forbidden($"Sharing needs the create permission of {PlatformAccess.PermissionModule}; keep it private");
        }

        item.Visibility = chosen;
        if (chosen == ReportVisibility.Team)
        {
            item.TeamRoles = ReportHttp.TeamRoles(teamRoles, caller);
            if (item.TeamRoles.Count == 0) throw PlatformException.Invalid("Name the team's roles (TeamRoles)");
        }
    }

    private static Task<T> EditableAsync<T>(T item, PlatformCaller caller, string action = A360Actions.Edit) where T : IReportCatalogItem
    {
        if (item.Kind == ReportKinds.Standard) throw PlatformException.Conflict($"{item.Code} is built in and can't be changed");
        var allowed = caller.Actor.FullAccess || ReportHttp.Owns(item, caller) || (ReportVisibility.IsShared(item.Visibility) && caller.Allows(action));
        return allowed ? Task.FromResult(item) : throw PlatformException.Forbidden($"Only the owner of {item.Code}, or someone allowed to {action} in {PlatformAccess.PermissionModule}, can do that");
    }
}

/// <summary>The database, for the rare check across collections.</summary>
public sealed class ReportingDatabase(MongoDB.Driver.IMongoDatabase database)
{
    public MongoDB.Driver.IMongoDatabase Database { get; } = database;
}

/// <summary>KPI tab (/api/reporting-engine/kpis) and Widget Library (/api/reporting-engine/widgets).</summary>
public static class DashboardLibraryEndpoints
{
    public static void MapDashboardLibraryEndpoints(this IEndpointRouteBuilder routes)
    {
        var kpis = routes.MapGroup("/api/reporting-engine/kpis").WithTags("Reporting Engine · Dashboard");
        kpis.MapGet("/options", () => Results.Ok(new
        {
            Formats = KpiFormats.All, Comparisons = KpiComparisons.All.Select(c => new { Value = c, Symbol = KpiComparisons.Symbol(c) }),
            Statuses = new[] { KpiStatuses.OnTrack, KpiStatuses.AtRisk, KpiStatuses.OffTrack, KpiStatuses.NoTarget }
        })).WithName("GetKpiOptions");
        kpis.MapGet("", KpisAsync).WithName("GetKpis");
        kpis.MapGet("/values", ValuesAsync).WithName("GetKpiValues");
        kpis.MapGet("/{idOrCode}", KpiAsync).WithName("GetKpi");
        kpis.MapGet("/{idOrCode}/history", HistoryAsync).WithName("GetKpiHistory");
        kpis.MapPost("", (SaveKpiCommand command, HttpContext c, DashboardLibraryService s, IEventLogger e, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            SaveKpiAsync(null, command, c, s, e, u, a, t)).WithName("CreateKpi");
        kpis.MapPut("/{id}", (string id, SaveKpiCommand command, HttpContext c, DashboardLibraryService s, IEventLogger e, ICurrentUserAccessor u, ICallerAccessProvider a,
            CancellationToken t) => SaveKpiAsync(id, command, c, s, e, u, a, t)).WithName("UpdateKpi");
        kpis.MapDelete("/{id}", DeleteKpiAsync).WithName("DeleteKpi");

        var widgets = routes.MapGroup("/api/reporting-engine/widgets").WithTags("Reporting Engine · Dashboard");
        widgets.MapGet("", WidgetsAsync).WithName("GetLibraryWidgets");
        widgets.MapGet("/{idOrCode}", WidgetAsync).WithName("GetLibraryWidget");
        widgets.MapGet("/{idOrCode}/data", (string idOrCode, HttpContext c, DashboardService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async caller => Results.Ok(await s.LibraryDataAsync(idOrCode, caller, t)))).WithName("GetLibraryWidgetData");
        widgets.MapPost("", (SaveLibraryWidgetCommand command, HttpContext c, DashboardLibraryService s, IEventLogger e, ICurrentUserAccessor u, ICallerAccessProvider a,
            CancellationToken t) => SaveWidgetAsync(null, command, c, s, e, u, a, t)).WithName("CreateLibraryWidget");
        widgets.MapPut("/{id}", (string id, SaveLibraryWidgetCommand command, HttpContext c, DashboardLibraryService s, IEventLogger e, ICurrentUserAccessor u,
            ICallerAccessProvider a, CancellationToken t) => SaveWidgetAsync(id, command, c, s, e, u, a, t)).WithName("UpdateLibraryWidget");
        widgets.MapDelete("/{id}", DeleteWidgetAsync).WithName("DeleteLibraryWidget");
    }

    private static Task<IResult> KpisAsync(
        string? kind, string? module, string? search, bool? cards, HttpContext context, DashboardLibraryService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await service.KpisAsync(kind, module, search, cards == true, caller, cancellationToken)));

    /// <summary>KPI values (the "Key KPIs" table): ?codes=STD-KPI-001,STD-KPI-002, or ?module=, or every KPI the caller sees.</summary>
    private static Task<IResult> ValuesAsync(
        string? codes, string? module, bool? cards, HttpContext context, DashboardLibraryService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var list = string.IsNullOrWhiteSpace(codes)
                ? (await service.KpisAsync(null, module, null, cards == true, caller, cancellationToken)).Select(k => k.Code).ToList()
                : codes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(30).ToList();
            return Results.Ok(new { Kpis = await service.EvaluateAsync(list, caller, cancellationToken), GeneratedAt = DateTime.UtcNow });
        });

    private static Task<IResult> KpiAsync(
        string idOrCode, HttpContext context, DashboardLibraryService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var kpi = await service.KpiAsync(idOrCode, caller, cancellationToken);
            return Results.Ok(new { Kpi = kpi, Value = await service.EvaluateAsync(kpi, caller, cancellationToken) });
        });

    private static Task<IResult> HistoryAsync(
        string idOrCode, int? days, HttpContext context, DashboardLibraryService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var kpi = await service.KpiAsync(idOrCode, caller, cancellationToken);
            return Results.Ok((await service.HistoryAsync(kpi, days ?? 90, caller, cancellationToken)).Select(s => new { s.Day, s.Value }));
        });

    private static Task<IResult> SaveKpiAsync(
        string? id, SaveKpiCommand command, HttpContext context, DashboardLibraryService service, IEventLogger eventLogger, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var kpi = await service.SaveKpiAsync(id, command, caller, cancellationToken);
            await eventLogger.LogAsync("KPI", kpi.Id, $"{kpi.Code} {kpi.Name}", id is null ? EventAction.Created : EventAction.Updated, cancellationToken);
            return id is null ? Results.Created($"/api/reporting-engine/kpis/{kpi.Id}", kpi) : Results.Ok(kpi);
        });

    private static Task<IResult> DeleteKpiAsync(
        string id, HttpContext context, DashboardLibraryService service, ReportingDatabase holder, IEventLogger eventLogger, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var kpi = await service.DeleteKpiAsync(id, caller, holder, cancellationToken);
            await eventLogger.LogAsync("KPI", kpi.Id, $"{kpi.Code} {kpi.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        });

    /// <summary>The Widget Library (and the Create Dashboard checklist): ?module=Assets&amp;type=Donut&amp;search=.</summary>
    private static Task<IResult> WidgetsAsync(
        string? kind, string? module, string? type, string? search, HttpContext context, DashboardLibraryService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await service.WidgetsAsync(kind, module, type, search, caller, cancellationToken)).Select(w => new
            {
                w.Id, w.Code, w.Name, w.Description, w.Kind, w.Module, w.Type, Label = $"{w.Name} ({Label(w.Type)})", w.ReportCode, w.KpiCodes, w.W, w.H,
                w.Visibility, CanEdit = ReportService.CanEdit(w, caller)
            })));

    public static string Label(string type) => type switch
    {
        ReportChartTypes.Column => "Column chart",
        ReportChartTypes.Bar or ReportChartTypes.HorizontalBar => "Bar chart",
        ReportChartTypes.Line => "Line chart",
        ReportChartTypes.Area => "Area chart",
        ReportChartTypes.KpiTable => "KPI table",
        ReportChartTypes.Kpi => "KPI",
        _ => type
    };

    private static Task<IResult> WidgetAsync(
        string idOrCode, HttpContext context, DashboardLibraryService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(await service.WidgetAsync(idOrCode, caller, cancellationToken)));

    private static Task<IResult> SaveWidgetAsync(
        string? id, SaveLibraryWidgetCommand command, HttpContext context, DashboardLibraryService service, IEventLogger eventLogger, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var widget = await service.SaveWidgetAsync(id, command, caller, cancellationToken);
            await eventLogger.LogAsync("Dashboard Widget", widget.Id, $"{widget.Code} {widget.Name}", id is null ? EventAction.Created : EventAction.Updated, cancellationToken);
            return id is null ? Results.Created($"/api/reporting-engine/widgets/{widget.Id}", widget) : Results.Ok(widget);
        });

    private static Task<IResult> DeleteWidgetAsync(
        string id, HttpContext context, DashboardLibraryService service, IEventLogger eventLogger, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var widget = await service.DeleteWidgetAsync(id, caller, cancellationToken);
            await eventLogger.LogAsync("Dashboard Widget", widget.Id, $"{widget.Code} {widget.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        });
}
