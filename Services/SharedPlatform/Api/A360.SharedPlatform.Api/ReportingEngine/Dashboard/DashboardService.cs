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
    long? Revision = null,
    string? Module = null,
    List<string>? TeamRoles = null,
    List<string>? LibraryWidgets = null,
    bool? Arrange = null);

/// <summary>Access &amp; Sharing: a role's permission on a dashboard, None / View / Edit.</summary>
public sealed record DashboardRoleAccess(string Role, string Permission);

public sealed record SaveDashboardAccessRequest(List<DashboardRoleAccess>? Roles);

/// <summary>
/// A dashboard's figures, kept a short while for the same person with the same permissions (Refresh Settings › Query Cache).
/// In this instance's memory only.
/// </summary>
public sealed class DashboardCache
{
    private const int Most = 1000;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DashboardData Data, DateTime Until)> _kept = new();

    /// <summary>Everything the figures depend on: the dashboard as saved, the parameters, and who asks with which permissions.</summary>
    public static string Key(ReportDashboard dashboard, IReadOnlyDictionary<string, string?> parameters, string? widget, PlatformCaller caller)
    {
        var access = ReportAccess.Snapshot(caller);
        access.TakenAt = default;
        var text = System.Text.Json.JsonSerializer.Serialize(new { dashboard.Id, dashboard.Revision, caller.ClientId, widget, Values = parameters.OrderBy(p => p.Key), access });
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
    }

    public DashboardData? Get(string key) => _kept.TryGetValue(key, out var kept) && kept.Until > DateTime.UtcNow ? kept.Data : null;

    public void Put(string key, DashboardData data, int seconds)
    {
        if (_kept.Count >= Most)
        {
            foreach (var (old, entry) in _kept) if (entry.Until <= DateTime.UtcNow) _kept.TryRemove(old, out _);
            if (_kept.Count >= Most) return;
        }

        _kept[key] = (data, DateTime.UtcNow.AddSeconds(seconds));
    }
}

public sealed record DashboardSummary(ReportDashboard Dashboard, bool CanEdit);

/// <summary>
/// One widget's data. <c>Value</c> is the KPI figure; <c>Error</c> says why a widget is empty (report gone, no
/// permission for its data, a parameter missing), without failing the rest of the dashboard.
/// </summary>
public sealed record WidgetData(
    string Key, string? Title, string Type, string ReportCode, string? ReportName, int X, int Y, int W, int H,
    IReadOnlyList<ReportResultColumn>? Columns, IReadOnlyList<Dictionary<string, object?>>? Rows, object? Value, string? ValueLabel, ReportChart? Chart,
    bool HasMore, string? Error, int? ErrorStatus, IReadOnlyList<KpiValue>? Kpis = null);

public sealed record DashboardData(ReportDashboard Dashboard, IReadOnlyDictionary<string, string?> Parameters, IReadOnlyList<WidgetData> Widgets, DateTime GeneratedAt);

/// <summary>
/// Dashboards: grids of report widgets. Same sharing rules as reports: private ones need only sign-in, sharing needs
/// the Shared Platform Services "create" permission; a shared dashboard shows only standard or shared reports.
/// </summary>
public sealed class DashboardService(
    ReportDashboardRepository dashboards,
    ReportDefinitionRepository reports,
    ReportRunner runner,
    ReportingNumbers numbers,
    DashboardLibraryService? library = null,
    DashboardCache? cache = null,
    ReportingClientSettingsService? clientSettings = null)
{
    public const int MaxWidgets = 24;

    /// <summary>Dashboards (?mine=true for My Dashboards; ?module= for one module, "All Modules" dashboards included).</summary>
    public async Task<IReadOnlyList<DashboardSummary>> SearchAsync(
        string? kind, string? category, string? search, PlatformCaller caller, CancellationToken cancellationToken, bool mine = false, string? module = null) =>
        (await dashboards.SearchAsync(ReportHttp.Viewer(caller), kind, category, search, null, cancellationToken))
        .Where(d => !mine || ReportHttp.Owns(d, caller))
        .Where(d => string.IsNullOrWhiteSpace(module) || module.Equals("All Modules", StringComparison.OrdinalIgnoreCase) || d.Module is null
                    || d.Module.Equals(module.Trim(), StringComparison.OrdinalIgnoreCase))
        .Select(d => new DashboardSummary(d, CanEdit(d, caller))).ToList();

    /// <summary>Its owner, people allowed to edit shared ones, and roles given Edit under Access &amp; Sharing.</summary>
    public static bool CanEdit(ReportDashboard dashboard, PlatformCaller caller) =>
        ReportService.CanEdit(dashboard, caller)
        || (dashboard.Kind == ReportKinds.Custom && dashboard.EditRoles.Intersect(caller.Actor.Roles, StringComparer.OrdinalIgnoreCase).Any());

    /// <summary>What each role may do with a dashboard: the roles named on it, and those given (User Management).</summary>
    public static IReadOnlyList<DashboardRoleAccess> Access(ReportDashboard dashboard, IEnumerable<string> roles) =>
        roles.Concat(dashboard.EditRoles).Concat(dashboard.TeamRoles).Distinct(StringComparer.OrdinalIgnoreCase).Select(role => new DashboardRoleAccess(role,
            dashboard.Kind == ReportKinds.Custom && dashboard.Visibility != ReportVisibility.Private && dashboard.EditRoles.Contains(role, StringComparer.OrdinalIgnoreCase) ? "Edit"
            : dashboard.Visibility == ReportVisibility.Shared || (dashboard.Visibility == ReportVisibility.Team && dashboard.TeamRoles.Contains(role, StringComparer.OrdinalIgnoreCase)) ? "View"
            : "None")).ToList();

    /// <summary>
    /// Saves the Access &amp; Sharing grid. Nobody left: private. Someone left out: shared with the roles that may view.
    /// Everyone may view: as it was if open to the whole organization, else shared with those roles.
    /// </summary>
    public async Task<ReportDashboard> SetAccessAsync(string id, SaveDashboardAccessRequest request, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var dashboard = await GetAsync(id, caller, cancellationToken);
        if (dashboard.Kind == ReportKinds.Standard) throw PlatformException.Conflict($"{dashboard.Code} is a standard dashboard, open to everyone; copy it to share your own");
        if (!ReportService.CanEdit(dashboard, caller)) throw PlatformException.Forbidden($"Only the owner of {dashboard.Code}, or someone allowed to edit in {PlatformAccess.PermissionModule}, can share it");
        var given = (request.Roles ?? []).Select(r => (Role: ReportText.Clean(r.Role, 80)?.ToLowerInvariant() ?? throw PlatformException.Invalid("Name the role"),
            Permission: ReportText.Pick(r.Permission, ["None", "View", "Edit"]) ?? throw PlatformException.Invalid("A permission is None, View or Edit"))).DistinctBy(r => r.Role).ToList();
        if (given.Count is 0 or > 100) throw PlatformException.Invalid("Give each role's permission (1 to 100 roles)");
        var viewers = given.Where(r => r.Permission != "None").Select(r => r.Role).ToList();
        var open = dashboard.Visibility == ReportVisibility.Shared && viewers.Count == given.Count;
        if (viewers.Count > 20 && !open) throw PlatformException.Invalid("Share with at most 20 roles, or make the dashboard public");
        dashboard.EditRoles = given.Where(r => r.Permission == "Edit").Select(r => r.Role).ToList();
        await ApplyAsync(dashboard, new SaveDashboardCommand(Visibility: open ? ReportVisibility.Shared : viewers.Count == 0 ? ReportVisibility.Private : ReportVisibility.Team,
            TeamRoles: viewers.Count == 0 || open ? null : viewers), caller, isNew: false, cancellationToken);
        return await SaveAsync(dashboard, caller, cancellationToken);
    }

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
        if (!CanEdit(dashboard, caller))
        {
            throw PlatformException.Forbidden($"Only the owner of {dashboard.Code}, or someone allowed to edit in {PlatformAccess.PermissionModule}, can change it");
        }

        if (!ReportService.CanEdit(dashboard, caller) && ((command.Visibility is not null && ReportVisibility.Parse(command.Visibility) != dashboard.Visibility) || command.TeamRoles is not null))
        {
            throw PlatformException.Forbidden($"Your role may change {dashboard.Code}, but not whom it is shared with");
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
            copy.RefreshSeconds, ReportVisibility.Private, null, copy.Module), caller, cancellationToken);
    }

    /// <summary>
    /// Every widget's data. Parameter values: the dashboard's, then those given (a filter bar), then the widget's own.
    /// </summary>
    public async Task<DashboardData> DataAsync(
        string idOrCode, IReadOnlyDictionary<string, string?> given, string? onlyWidget, PlatformCaller caller, CancellationToken cancellationToken, bool fresh = true)
    {
        var dashboard = await GetAsync(idOrCode, caller, cancellationToken);
        var widgets = dashboard.Widgets.Where(w => onlyWidget is null || w.Key.Equals(onlyWidget, StringComparison.OrdinalIgnoreCase)).ToList();
        if (onlyWidget is not null && widgets.Count == 0) throw PlatformException.NotFound($"{dashboard.Code} has no widget {onlyWidget}");

        var common = Common(dashboard, given);
        var seconds = cache is null || clientSettings is null ? 0 : (await clientSettings.GetAsync(caller.ClientId, cancellationToken)).CacheSeconds;
        var cached = seconds > 0 ? DashboardCache.Key(dashboard, common, onlyWidget, caller) : "";
        if (seconds > 0 && !fresh && cache!.Get(cached) is { } kept) return kept;

        var data = new List<WidgetData>();
        foreach (var widget in widgets)
        {
            data.Add(await WidgetAsync(widget, common, caller, cancellationToken));
        }

        var answer = new DashboardData(dashboard, common, data, DateTime.UtcNow);
        if (seconds > 0 && data.All(w => w.Error is null)) cache!.Put(cached, answer, seconds);
        return answer;
    }

    private static Dictionary<string, string?> Common(ReportDashboard dashboard, IReadOnlyDictionary<string, string?> given)
    {
        var common = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in dashboard.Parameters) common[key] = value;
        foreach (var (key, value) in given.Where(g => !string.IsNullOrWhiteSpace(g.Value))) common[key] = value;
        return common;
    }

    /// <summary>A Widget Library entry's data, for its preview on the builder's canvas.</summary>
    public async Task<WidgetData> LibraryDataAsync(string idOrCode, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (library is null) throw PlatformException.Invalid("The Widget Library isn't available");
        var entry = await library.WidgetAsync(idOrCode, caller, cancellationToken);
        return await WidgetAsync(FromLibrary(entry, entry.Code), new Dictionary<string, string?>(), caller, cancellationToken);
    }

    /// <summary>Drill-down: the records behind one bar or slice (<paramref name="value"/> of the widget's first grouping; empty for those without one).</summary>
    public async Task<ReportResult> DrillAsync(
        string idOrCode, string widgetKey, string? value, IReadOnlyDictionary<string, string?> given, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var dashboard = await GetAsync(idOrCode, caller, cancellationToken);
        var widget = dashboard.Widgets.FirstOrDefault(w => w.Key.Equals(widgetKey, StringComparison.OrdinalIgnoreCase)) ?? throw PlatformException.NotFound($"{dashboard.Code} has no widget {widgetKey}");
        var saved = await reports.GetByCodeAsync(widget.ReportCode ?? "", ReportHttp.Viewer(caller), cancellationToken) ?? throw PlatformException.Invalid($"{widget.Title ?? widget.Key} has no records to list");
        var report = BsonSerializer.Deserialize<ReportDefinition>(saved.ToBson());
        var plan = runner.Plan(report);
        if (plan.Groups.FirstOrDefault() is not { Bucket: null } group) throw PlatformException.Invalid($"{widget.Title ?? report.Name} isn't split into groups whose records can be listed");
        var values = new Dictionary<string, string?>(Common(dashboard, given), StringComparer.OrdinalIgnoreCase);
        foreach (var (name, fixedValue) in widget.Parameters) values[name] = fixedValue;
        report.Filters.Add(string.IsNullOrWhiteSpace(value)
            ? new ReportFilter { Field = group.Field.Key, Operator = ReportOperators.IsEmpty }
            : new ReportFilter { Field = group.Field.Key, Operator = ReportOperators.Equal, Value = value });
        ExportService.Detail(report, plan.Source);
        report.Columns = report.Columns.Where(c => !c.Field.Equals(group.Field.Key, StringComparison.OrdinalIgnoreCase)).Take(6).ToList();
        return await runner.RunAsync(report, values, caller, new RunOptions(Take: 20, IncludeTotal: true), cancellationToken);
    }

    private static DashboardWidget FromLibrary(LibraryWidget entry, string key) => new()
    {
        Key = key, Title = entry.Name, Type = entry.Type, ReportCode = entry.ReportCode, LibraryCode = entry.Code, KpiCodes = [.. entry.KpiCodes], Measure = entry.Measure,
        Parameters = new Dictionary<string, string>(entry.Parameters), MaxRows = entry.MaxRows, W = entry.W, H = entry.H
    };

    private async Task<WidgetData> WidgetAsync(DashboardWidget widget, IReadOnlyDictionary<string, string?> common, PlatformCaller caller, CancellationToken cancellationToken)
    {
        ReportDefinition? report = null;
        WidgetData Failed(string message, int status) => new(widget.Key, widget.Title ?? report?.Name, widget.Type ?? ReportChartTypes.Table, widget.ReportCode ?? "", report?.Name,
            widget.X, widget.Y, widget.W, widget.H, null, null, null, null, null, false, message, status);

        try
        {
            if (widget.Type == ReportChartTypes.KpiTable)
            {
                var kpiValues = library is null ? [] : await library.EvaluateAsync(widget.KpiCodes, caller, cancellationToken);
                return new WidgetData(widget.Key, widget.Title ?? "Key KPIs", widget.Type, "", null, widget.X, widget.Y, widget.W, widget.H,
                    [new("kpi", "KPI", ReportFieldTypes.Text, "group"), new("current", "Current", ReportFieldTypes.Text, "column"),
                        new("target", "Target", ReportFieldTypes.Text, "column"), new("status", "Status", ReportFieldTypes.Text, "column")],
                    kpiValues.Select(v => new Dictionary<string, object?> { ["kpi"] = v.Name, ["current"] = v.Display, ["target"] = v.TargetDisplay, ["status"] = v.Status }).ToList(),
                    null, null, null, false, null, null, kpiValues);
            }

            report = await reports.GetByCodeAsync(widget.ReportCode ?? "", ReportHttp.Viewer(caller), cancellationToken);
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
        if (command.Module is not null)
        {
            var module = ReportText.Clean(command.Module, 80);
            dashboard.Module = module is null || module.Equals("All Modules", StringComparison.OrdinalIgnoreCase) ? null : module;
        }

        var visibility = command.Visibility is null ? dashboard.Visibility
            : ReportVisibility.Parse(command.Visibility) ?? throw PlatformException.Invalid($"Visibility is one of {string.Join(", ", ReportVisibility.All)}");
        if (ReportVisibility.IsShared(visibility) && visibility != dashboard.Visibility && !caller.Allows(A360Actions.Create))
        {
            throw PlatformException.Forbidden($"Sharing a dashboard needs the create permission of {PlatformAccess.PermissionModule}; keep it private");
        }

        dashboard.Visibility = visibility;
        if (visibility == ReportVisibility.Team && (command.TeamRoles is not null || dashboard.TeamRoles.Count == 0))
        {
            dashboard.TeamRoles = ReportHttp.TeamRoles(command.TeamRoles, caller);
            if (dashboard.TeamRoles.Count == 0) throw PlatformException.Invalid("Name the team's roles (TeamRoles); you have no role to share with");
        }

        var widgets = command.Widgets ?? dashboard.Widgets;
        if (command.LibraryWidgets is { Count: > 0 } picked)
        {
            if (library is null) throw PlatformException.Invalid("The Widget Library isn't available");
            widgets = command.Widgets is null && !isNew ? [.. dashboard.Widgets] : [.. command.Widgets ?? []];
            foreach (var name in picked)
            {
                var entry = await library.WidgetAsync(name, caller, cancellationToken);
                widgets.Add(FromLibrary(entry, UniqueKey(entry.Code, widgets)));
            }

            Layout(widgets);
        }

        // A widget that names only its library entry (picked in the builder) is filled in from it, where it stands in the list.
        if (library is not null && widgets.Any(w => w is { LibraryCode: not null, ReportCode: null } && w.KpiCodes is not { Count: > 0 }))
        {
            var filled = new List<DashboardWidget>();
            var others = widgets.Where(w => w.ReportCode is not null || w.KpiCodes is { Count: > 0 }).ToList();
            foreach (var widget in widgets)
            {
                if (others.Contains(widget)) filled.Add(widget);
                else
                {
                    var entry = await library.WidgetAsync(widget.LibraryCode ?? "", caller, cancellationToken);
                    filled.Add(FromLibrary(entry, UniqueKey(entry.Code, [.. filled, .. others])));
                }
            }

            widgets = filled;
        }

        if (command.Arrange == true) Layout(widgets);
        if (isNew && widgets.Count == 0) throw PlatformException.Invalid("Choose at least one widget");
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
            widget.KpiCodes ??= [];
            if (widget.Type is not null) widget.Type = ReportChartTypes.Parse(widget.Type) ?? widget.Type;
            if (widget.Type == ReportChartTypes.KpiTable)
            {
                if (library is null) throw PlatformException.Invalid("KPI tables aren't available");
                widget.KpiCodes = await library.KpiCodesAsync(widget.KpiCodes, caller, cancellationToken);
                if (widget.KpiCodes.Count == 0) throw PlatformException.Invalid($"Widget {widget.Key}: a KPI table needs its KPIs (KpiCodes)");
                widget.ReportCode = null;
                widget.W = Math.Clamp(widget.W, 1, 12);
                widget.X = Math.Clamp(widget.X, 0, 12 - widget.W);
                widget.H = Math.Clamp(widget.H, 1, 12);
                widget.Y = Math.Clamp(widget.Y, 0, 500);
                continue;
            }

            var report = await reports.GetByCodeAsync(widget.ReportCode ?? "", ReportHttp.Viewer(caller), cancellationToken)
                         ?? throw PlatformException.Invalid($"Widget {widget.Key}: report {widget.ReportCode} not found");
            widget.ReportCode = report.Code;
            if (ReportVisibility.IsShared(visibility) && report.Kind == ReportKinds.Custom && report.Visibility == ReportVisibility.Private)
            {
                throw PlatformException.Invalid($"Widget {widget.Key}: {report.Code} is private; share it before showing it on a shared dashboard");
            }

            var plan = runner.Plan(BsonSerializer.Deserialize<ReportDefinition>(report.ToBson()));
            if (widget.Type is not null) widget.Type = CheckType(widget.Type, plan, widget.Measure, $"Widget {widget.Key}");
            else if (widget.Measure is not null) CheckType(ReportChartTypes.Table, plan, widget.Measure, $"Widget {widget.Key}");

            widget.Parameters = Values(widget.Parameters ?? [], $"Widget {widget.Key}");
            widget.MaxRows = Math.Clamp(widget.MaxRows, 0, 1000);
            widget.W = Math.Clamp(widget.W, 1, 12);
            widget.X = Math.Clamp(widget.X, 0, 12 - widget.W);
            widget.H = Math.Clamp(widget.H, 1, 12);
            widget.Y = Math.Clamp(widget.Y, 0, 500);
        }

        dashboard.Widgets = widgets;
    }

    /// <summary>A widget type that suits the report: grouped charts need groups, a KPI a total.</summary>
    public static string CheckType(string type, ReportPlan plan, string? measure, string where)
    {
        var chosen = ReportChartTypes.Parse(type) ?? throw PlatformException.Invalid($"{where}: type is one of {string.Join(", ", ReportChartTypes.All)}");
        if (chosen == ReportChartTypes.KpiTable) throw PlatformException.Invalid($"{where}: a KPI table shows KPIs, not a report");
        if (ReportChartTypes.Grouped.Contains(chosen) && plan.Groups.Count == 0) throw PlatformException.Invalid($"{where}: a {chosen} chart needs a grouped report");
        if (chosen == ReportChartTypes.Kpi && plan.Measures.Count == 0) throw PlatformException.Invalid($"{where}: a KPI needs a report with a total");
        if (measure is not null && plan.Measures.All(m => !m.Key.Equals(measure, StringComparison.OrdinalIgnoreCase)))
        {
            throw PlatformException.Invalid($"{where}: the report has no total called {measure}");
        }

        return chosen;
    }

    private static string UniqueKey(string code, List<DashboardWidget> widgets)
    {
        var stem = new string(code.Where(char.IsLetterOrDigit).ToArray());
        stem = stem.Length == 0 || !char.IsLetter(stem[0]) ? "w" + stem : stem;
        var key = stem;
        for (var i = 2; widgets.Any(w => w.Key.Equals(key, StringComparison.OrdinalIgnoreCase)); i++) key = $"{stem}_{i}";
        return key;
    }

    /// <summary>Places widgets left to right, top to bottom, on the 12-column grid (in the order picked).</summary>
    private static void Layout(List<DashboardWidget> widgets)
    {
        int x = 0, y = 0, rowHeight = 0;
        foreach (var widget in widgets)
        {
            widget.W = Math.Clamp(widget.W, 1, 12);
            if (x + widget.W > 12)
            {
                (x, y, rowHeight) = (0, y + rowHeight, 0);
            }

            (widget.X, widget.Y) = (x, y);
            x += widget.W;
            rowHeight = Math.Max(rowHeight, widget.H);
        }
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
