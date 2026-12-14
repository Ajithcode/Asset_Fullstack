using A360.Security;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;

namespace A360.SharedPlatform.Api.ReportingEngine.Dashboard;

public sealed record SaveDashboardCommand(
    string? Code = null,
    string? Name = null,
    string? Description = null,
    string? Category = null,
    List<DashboardWidget>? Widgets = null,
    Dictionary<string, string>? Parameters = null,
    int? RefreshSeconds = null,
    string? Visibility = null,
    long? Revision = null);

public sealed record DashboardSummary(ReportDashboard Dashboard, bool CanEdit);

/// <summary>
/// One widget's data. <c>Value</c> is the KPI figure; <c>Error</c> says why a widget is empty (report gone, no
/// permission for its data, a parameter missing), without failing the rest of the dashboard.
/// </summary>
public sealed record WidgetData(
    string Key, string? Title, string Type, string ReportCode, string? ReportName, int X, int Y, int W, int H,
    IReadOnlyList<ReportResultColumn>? Columns, IReadOnlyList<Dictionary<string, object?>>? Rows, object? Value, string? ValueLabel, ReportChart? Chart,
    bool HasMore, string? Error, int? ErrorStatus);

public sealed record DashboardData(ReportDashboard Dashboard, IReadOnlyDictionary<string, string?> Parameters, IReadOnlyList<WidgetData> Widgets, DateTime GeneratedAt);

/// <summary>
/// Dashboards: grids of report widgets. Same sharing rules as reports: private ones need only sign-in, sharing needs
/// the Shared Platform Services "create" permission; a shared dashboard shows only standard or shared reports.
/// </summary>
public sealed class DashboardService(
    ReportDashboardRepository dashboards,
    ReportDefinitionRepository reports,
    ReportRunner runner,
    ReportingNumbers numbers)
{
    public const int MaxWidgets = 24;

    public async Task<IReadOnlyList<DashboardSummary>> SearchAsync(string? kind, string? category, string? search, PlatformCaller caller, CancellationToken cancellationToken) =>
        (await dashboards.SearchAsync(ReportHttp.Viewer(caller), kind, category, search, null, cancellationToken))
        .Select(d => new DashboardSummary(d, ReportService.CanEdit(d, caller))).ToList();

    public async Task<ReportDashboard> GetAsync(string idOrCode, PlatformCaller caller, CancellationToken cancellationToken) =>
        await dashboards.FindAsync(idOrCode, ReportHttp.Viewer(caller), cancellationToken) ?? throw PlatformException.NotFound($"Dashboard {idOrCode} not found");

    public async Task<ReportDashboard> CreateAsync(SaveDashboardCommand command, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var dashboard = new ReportDashboard
        {
            ClientId = caller.ClientId, TenantId = caller.TenantId, Kind = ReportKinds.Custom, Status = "Active", Owner = caller.Actor.Name,
            OwnerKeys = caller.Actor.Keys.ToList(), CreatedAt = DateTime.UtcNow, CreatedBy = caller.Actor.Name, Revision = 1
        };
        await ApplyAsync(dashboard, command, caller, isNew: true, cancellationToken);
        dashboard.Code = await CodeAsync(command.Code, caller, null, cancellationToken);
        dashboard.UpdatedAt = dashboard.CreatedAt;
        await dashboards.CreateAsync(dashboard, cancellationToken);
        return dashboard;
    }

    public async Task<ReportDashboard> UpdateAsync(string id, SaveDashboardCommand command, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var dashboard = await GetAsync(id, caller, cancellationToken);
        if (dashboard.Kind == ReportKinds.Standard) throw PlatformException.Conflict($"{dashboard.Code} is a standard dashboard; copy it to change it");
        if (!ReportService.CanEdit(dashboard, caller))
        {
            throw PlatformException.Forbidden($"Only the owner of {dashboard.Code}, or someone allowed to edit in {PlatformAccess.PermissionModule}, can change it");
        }

        if (command.Revision is { } revision && revision != dashboard.Revision)
        {
            throw PlatformException.Conflict($"{dashboard.Code} was changed by someone else (revision {dashboard.Revision}); reload it and try again");
        }

        await ApplyAsync(dashboard, command, caller, isNew: false, cancellationToken);
        if (!string.IsNullOrWhiteSpace(command.Code) && !command.Code.Trim().Equals(dashboard.Code, StringComparison.OrdinalIgnoreCase))
        {
            dashboard.Code = await CodeAsync(command.Code, caller, dashboard.Id, cancellationToken);
        }

        return await SaveAsync(dashboard, caller, cancellationToken);
    }

    public async Task<ReportDashboard> DeleteAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var dashboard = await GetAsync(id, caller, cancellationToken);
        if (dashboard.Kind == ReportKinds.Standard) throw PlatformException.Conflict("Standard dashboards can't be deleted");
        if (!(caller.Actor.FullAccess || ReportHttp.Owns(dashboard, caller) || (dashboard.Visibility == ReportVisibility.Shared && caller.Allows(A360Actions.Delete))))
        {
            throw PlatformException.Forbidden($"Only the owner of {dashboard.Code}, or someone allowed to delete in {PlatformAccess.PermissionModule}, can delete it");
        }

        dashboard.IsDeleted = true;
        return await SaveAsync(dashboard, caller, cancellationToken);
    }

    public async Task<ReportDashboard> CopyAsync(string idOrCode, string? name, string? code, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var original = await GetAsync(idOrCode, caller, cancellationToken);
        var copy = BsonSerializer.Deserialize<ReportDashboard>(original.ToBson());
        return await CreateAsync(new SaveDashboardCommand(code, name ?? $"{original.Name} (copy)", copy.Description, copy.Category, copy.Widgets, copy.Parameters,
            copy.RefreshSeconds, ReportVisibility.Private), caller, cancellationToken);
    }

    /// <summary>
    /// Every widget's data. Parameter values: the dashboard's, then those given (a filter bar), then the widget's own.
    /// </summary>
    public async Task<DashboardData> DataAsync(
        string idOrCode, IReadOnlyDictionary<string, string?> given, string? onlyWidget, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var dashboard = await GetAsync(idOrCode, caller, cancellationToken);
        var widgets = dashboard.Widgets.Where(w => onlyWidget is null || w.Key.Equals(onlyWidget, StringComparison.OrdinalIgnoreCase)).ToList();
        if (onlyWidget is not null && widgets.Count == 0) throw PlatformException.NotFound($"{dashboard.Code} has no widget {onlyWidget}");

        var common = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in dashboard.Parameters) common[key] = value;
        foreach (var (key, value) in given.Where(g => !string.IsNullOrWhiteSpace(g.Value))) common[key] = value;

        var data = new List<WidgetData>();
        foreach (var widget in widgets)
        {
            data.Add(await WidgetAsync(widget, common, caller, cancellationToken));
        }

        return new DashboardData(dashboard, common, data, DateTime.UtcNow);
    }

    private async Task<WidgetData> WidgetAsync(DashboardWidget widget, IReadOnlyDictionary<string, string?> common, PlatformCaller caller, CancellationToken cancellationToken)
    {
        ReportDefinition? report = null;
        WidgetData Failed(string message, int status) => new(widget.Key, widget.Title ?? report?.Name, widget.Type ?? ReportChartTypes.Table, widget.ReportCode, report?.Name,
            widget.X, widget.Y, widget.W, widget.H, null, null, null, null, null, false, message, status);

        try
        {
            report = await reports.GetByCodeAsync(widget.ReportCode, ReportHttp.Viewer(caller), cancellationToken);
            if (report is null)
            {
                return Failed($"Report {widget.ReportCode} was deleted or isn't shared with you", StatusCodes.Status404NotFound);
            }

            var values = new Dictionary<string, string?>(common, StringComparer.OrdinalIgnoreCase);
            foreach (var (name, fixedValue) in widget.Parameters) values[name] = fixedValue;
            var result = await runner.RunAsync(report, values, caller, new RunOptions(Take: widget.MaxRows > 0 ? widget.MaxRows : null), cancellationToken);
            var type = widget.Type ?? report.Chart?.Type ?? (result.Columns.Any(c => c.Role == "group") ? ReportChartTypes.Bar : ReportChartTypes.Table);
            object? value = null;
            string? valueLabel = null;
            if (type == ReportChartTypes.Kpi)
            {
                var measure = result.Columns.FirstOrDefault(c => c.Role == "measure" && (widget.Measure is null || c.Key.Equals(widget.Measure, StringComparison.OrdinalIgnoreCase)))
                              ?? result.Columns.FirstOrDefault(c => c.Role == "measure");
                value = measure is null ? null : result.Rows.Count == 0 ? 0 : result.Rows[0][measure.Key];
                valueLabel = measure?.Label;
            }

            return new WidgetData(widget.Key, widget.Title ?? report.Name, type, report.Code, report.Name, widget.X, widget.Y, widget.W, widget.H, result.Columns, result.Rows,
                value, valueLabel, report.Chart, result.HasMore || result.LimitReached, null, null);
        }
        catch (PlatformException refusal)
        {
            return Failed(refusal.Message, refusal.StatusCode);
        }
    }

    private async Task ApplyAsync(ReportDashboard dashboard, SaveDashboardCommand command, PlatformCaller caller, bool isNew, CancellationToken cancellationToken)
    {
        dashboard.Name = ReportText.Clean(command.Name, 120) ?? (isNew ? throw PlatformException.Invalid("Name is required") : dashboard.Name);
        dashboard.Description = command.Description is null ? dashboard.Description : ReportText.Clean(command.Description, 1000);
        dashboard.Category = command.Category is null ? dashboard.Category : ReportText.Clean(command.Category, 80);
        dashboard.RefreshSeconds = command.RefreshSeconds is { } refresh
            ? refresh == 0 ? 0 : refresh is >= 30 and <= 86_400 ? refresh : throw PlatformException.Invalid("Refresh every 30 seconds to 24 hours, or 0 for never")
            : dashboard.RefreshSeconds;
        if (command.Parameters is not null) dashboard.Parameters = Values(command.Parameters, "Dashboard");

        var visibility = command.Visibility is null ? dashboard.Visibility
            : ReportText.Pick(command.Visibility, ReportVisibility.All) ?? throw PlatformException.Invalid($"Visibility is one of {string.Join(", ", ReportVisibility.All)}");
        if (visibility == ReportVisibility.Shared && dashboard.Visibility != ReportVisibility.Shared && !caller.Allows(A360Actions.Create))
        {
            throw PlatformException.Forbidden($"Sharing a dashboard needs the create permission of {PlatformAccess.PermissionModule}; keep it private");
        }

        dashboard.Visibility = visibility;
        var widgets = command.Widgets ?? dashboard.Widgets;
        if (widgets.Count > MaxWidgets) throw PlatformException.Invalid($"At most {MaxWidgets} widgets");
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var index = 0;
        foreach (var widget in widgets)
        {
            index++;
            widget.Key = string.IsNullOrWhiteSpace(widget.Key) ? $"w{index}" : widget.Key.Trim();
            if (!ReportText.IsKey(widget.Key)) throw PlatformException.Invalid($"Widget key '{widget.Key}': letters, digits and _ only, starting with a letter");
            if (!keys.Add(widget.Key)) throw PlatformException.Invalid($"Two widgets are called {widget.Key}");
            widget.Title = ReportText.Clean(widget.Title, 120);
            var report = await reports.GetByCodeAsync(widget.ReportCode ?? "", ReportHttp.Viewer(caller), cancellationToken)
                         ?? throw PlatformException.Invalid($"Widget {widget.Key}: report {widget.ReportCode} not found");
            widget.ReportCode = report.Code;
            if (visibility == ReportVisibility.Shared && report.Kind == ReportKinds.Custom && report.Visibility != ReportVisibility.Shared)
            {
                throw PlatformException.Invalid($"Widget {widget.Key}: {report.Code} is private; share it before showing it on a shared dashboard");
            }

            var plan = runner.Plan(BsonSerializer.Deserialize<ReportDefinition>(report.ToBson()));
            if (widget.Type is not null)
            {
                widget.Type = ReportText.Pick(widget.Type, ReportChartTypes.All) ?? throw PlatformException.Invalid($"Widget {widget.Key}: type is one of {string.Join(", ", ReportChartTypes.All)}");
                if (ReportChartTypes.Grouped.Contains(widget.Type) && plan.Groups.Count == 0) throw PlatformException.Invalid($"Widget {widget.Key}: a {widget.Type} chart needs a grouped report");
                if (widget.Type == ReportChartTypes.Kpi && plan.Measures.Count == 0) throw PlatformException.Invalid($"Widget {widget.Key}: a KPI needs a report with a total");
            }

            if (widget.Measure is not null && plan.Measures.All(m => !m.Key.Equals(widget.Measure, StringComparison.OrdinalIgnoreCase)))
            {
                throw PlatformException.Invalid($"Widget {widget.Key}: {report.Code} has no total called {widget.Measure}");
            }

            widget.Parameters = Values(widget.Parameters ?? [], $"Widget {widget.Key}");
            widget.MaxRows = Math.Clamp(widget.MaxRows, 0, 1000);
            widget.W = Math.Clamp(widget.W, 1, 12);
            widget.X = Math.Clamp(widget.X, 0, 12 - widget.W);
            widget.H = Math.Clamp(widget.H, 1, 12);
            widget.Y = Math.Clamp(widget.Y, 0, 500);
        }

        dashboard.Widgets = widgets;
    }

    private static Dictionary<string, string> Values(Dictionary<string, string> values, string where)
    {
        if (values.Count > 30) throw PlatformException.Invalid($"{where}: at most 30 parameter values");
        foreach (var (key, value) in values)
        {
            if (!ReportText.IsKey(key)) throw PlatformException.Invalid($"{where}: parameter '{key}' is not a valid name");
            if (value?.Length > 500) throw PlatformException.Invalid($"{where}: the value of {key} is too long");
        }

        return values.Where(v => !string.IsNullOrWhiteSpace(v.Value)).ToDictionary(v => v.Key, v => v.Value.Trim(), StringComparer.OrdinalIgnoreCase);
    }

    private async Task<string> CodeAsync(string? wanted, PlatformCaller caller, string? exceptId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(wanted))
        {
            return await numbers.DashboardAsync(caller.ClientId, cancellationToken);
        }

        var code = wanted.Trim().ToUpperInvariant();
        if (!ReportText.IsCode(code)) throw PlatformException.Invalid("Code: letters, digits, '-', '_' and '.', up to 40");
        if (code.StartsWith("STD-", StringComparison.Ordinal)) throw PlatformException.Invalid("Codes starting with STD- are kept for standard dashboards");
        if (await dashboards.CodeTakenAsync(code, caller.ClientId, exceptId, cancellationToken)) throw PlatformException.Conflict($"Dashboard code {code} is already used");
        return code;
    }

    private async Task<ReportDashboard> SaveAsync(ReportDashboard dashboard, PlatformCaller caller, CancellationToken cancellationToken)
    {
        dashboard.UpdatedAt = DateTime.UtcNow;
        dashboard.UpdatedBy = caller.Actor.Name;
        dashboard.Revision++;
        return await dashboards.ReplaceIfRevisionAsync(dashboard, cancellationToken)
            ? dashboard
            : throw PlatformException.Conflict($"{dashboard.Code} was changed by someone else at the same time; reload it and try again");
    }
}
