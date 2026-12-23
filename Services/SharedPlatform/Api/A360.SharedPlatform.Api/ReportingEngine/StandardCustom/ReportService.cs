using A360.Security;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;

namespace A360.SharedPlatform.Api.ReportingEngine.StandardCustom;

/// <summary>A report as typed in the report builder (create, change, preview).</summary>
public sealed record SaveReportCommand(
    string? Code = null,
    string? Name = null,
    string? Description = null,
    string? Category = null,
    string? Source = null,
    List<ReportColumn>? Columns = null,
    List<ReportFilter>? Filters = null,
    List<ReportParameter>? Parameters = null,
    List<string>? GroupBy = null,
    List<ReportMeasure>? Measures = null,
    List<ReportSort>? Sort = null,
    int? RowLimit = null,
    ReportChart? Chart = null,
    string? Visibility = null,
    long? Revision = null,
    string? Module = null,
    string? ReportType = null,
    List<string>? TeamRoles = null,
    string? TemplateCode = null);

public sealed record ReportSummary(ReportDefinition Report, string SourceName, string Module, bool CanRun, bool CanExport, bool CanEdit, string ReportType = ReportTypes.Tabular);

/// <summary>
/// Standard &amp; Custom reports. Anyone signed in may build private reports on data their role can view; sharing a
/// report with the client needs the Shared Platform Services "create" permission, changing someone else's shared
/// report "edit", deleting it "delete". Standard reports are read-only (copy one to change it).
/// </summary>
public sealed class ReportService(
    ReportDefinitionRepository reports,
    ReportDashboardRepository dashboards,
    ReportRunner runner,
    ReportingNumbers numbers,
    ReportingEngineSettings settings,
    ReportRunCountRepository? runs = null)
{
    public const int PreviewRows = 200;

    public async Task<IReadOnlyList<ReportSummary>> SearchAsync(
        string? kind, string? category, string? source, string? search, PlatformCaller caller, CancellationToken cancellationToken, string? module = null,
        string? reportType = null)
    {
        var more = string.IsNullOrWhiteSpace(source) ? null : MongoDB.Driver.Builders<ReportDefinition>.Filter.Eq(x => x.Source, ReportSources.Get(source).Key);
        var found = await reports.SearchAsync(ReportHttp.Viewer(caller), kind, category, search, more, cancellationToken);
        return found.Select(r => Summary(r, caller))
            .Where(r => string.IsNullOrWhiteSpace(module) || r.Module.Equals(module.Trim(), StringComparison.OrdinalIgnoreCase))
            .Where(r => string.IsNullOrWhiteSpace(reportType) || r.ReportType.Equals(reportType.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    public ReportSummary Summary(ReportDefinition report, PlatformCaller caller)
    {
        var source = ReportSources.Find(report.Source);
        return new ReportSummary(report, source?.Name ?? report.Source, ModuleOf(report.Module, source), source?.CanView(caller) == true,
            source?.CanView(caller) == true && source.CanExport(caller, settings.RequireExportPermission), CanEdit(report, caller), TypeOf(report));
    }

    public static string ModuleOf(string? module, ReportSource? source) => module ?? source?.Library ?? "";

    /// <summary>The report's type: as set, else Tabular for rows, Analytical for drawn totals, Summary for totals.</summary>
    public static string TypeOf(ReportDefinition report) =>
        report.ReportType ?? (report.GroupBy.Count == 0 && report.Measures.Count == 0 ? ReportTypes.Tabular
            : report.Chart is { } chart && chart.Type != ReportChartTypes.Table ? ReportTypes.Analytical : ReportTypes.Summary);

    public async Task<ReportDefinition> GetAsync(string idOrCode, PlatformCaller caller, CancellationToken cancellationToken) =>
        await reports.FindAsync(idOrCode, ReportHttp.Viewer(caller), cancellationToken) ?? throw PlatformException.NotFound($"Report {idOrCode} not found");

    public static bool CanEdit(IReportCatalogItem item, PlatformCaller caller) =>
        item.Kind == ReportKinds.Custom
        && (caller.Actor.FullAccess || ReportHttp.Owns(item, caller) || (item.Visibility == ReportVisibility.Shared && caller.Allows(A360Actions.Edit)));

    public async Task<ReportDefinition> CreateAsync(SaveReportCommand command, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var report = new ReportDefinition
        {
            ClientId = caller.ClientId, TenantId = caller.TenantId, Kind = ReportKinds.Custom, Status = "Active", Owner = caller.Actor.Name,
            OwnerKeys = caller.Actor.Keys.ToList(), CreatedAt = DateTime.UtcNow, CreatedBy = caller.Actor.Name, Revision = 1
        };
        Apply(report, command, caller, isNew: true);
        report.Code = await CodeAsync(command.Code, caller, null, cancellationToken);
        report.UpdatedAt = report.CreatedAt;
        await reports.CreateAsync(report, cancellationToken);
        return report;
    }

    public async Task<ReportDefinition> UpdateAsync(string id, SaveReportCommand command, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var report = await EditableAsync(id, caller, cancellationToken);
        if (command.Revision is { } revision && revision != report.Revision)
        {
            throw PlatformException.Conflict($"{report.Code} was changed by someone else (revision {report.Revision}); reload it and try again");
        }

        Apply(report, command, caller, isNew: false);
        if (!string.IsNullOrWhiteSpace(command.Code) && !command.Code.Trim().Equals(report.Code, StringComparison.OrdinalIgnoreCase))
        {
            report.Code = await CodeAsync(command.Code, caller, report.Id, cancellationToken);
        }

        return await SaveAsync(report, caller, cancellationToken);
    }

    /// <summary>Soft delete; refused while dashboards show the report unless <paramref name="force"/>.</summary>
    public async Task<ReportDefinition> DeleteAsync(string id, bool force, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var report = await GetAsync(id, caller, cancellationToken);
        if (report.Kind == ReportKinds.Standard) throw PlatformException.Conflict("Standard reports can't be deleted");
        if (!(caller.Actor.FullAccess || ReportHttp.Owns(report, caller) || (report.Visibility == ReportVisibility.Shared && caller.Allows(A360Actions.Delete))))
        {
            throw PlatformException.Forbidden($"Only the owner of {report.Code}, or someone allowed to delete in {PlatformAccess.PermissionModule}, can delete it");
        }

        var using_ = await dashboards.UsingReportAsync(report.Code, report.ClientId, cancellationToken);
        if (using_.Count > 0 && !force)
        {
            throw PlatformException.Conflict($"{report.Code} is shown on {string.Join(", ", using_.Select(d => d.Code))}; remove it there first, or delete with force=true");
        }

        report.IsDeleted = true;
        return await SaveAsync(report, caller, cancellationToken);
    }

    /// <summary>A private copy (of a standard report, to change it, or of any report one can see).</summary>
    public async Task<ReportDefinition> CopyAsync(string idOrCode, string? name, string? code, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var original = await GetAsync(idOrCode, caller, cancellationToken);
        var copy = BsonSerializer.Deserialize<ReportDefinition>(original.ToBson());
        var command = new SaveReportCommand(code, name ?? $"{original.Name} (copy)", copy.Description, copy.Category, copy.Source, copy.Columns, copy.Filters,
            copy.Parameters, copy.GroupBy, copy.Measures, copy.Sort, copy.RowLimit, copy.Chart, ReportVisibility.Private, null, copy.Module, copy.ReportType);
        var created = await CreateAsync(command, caller, cancellationToken);
        created.CopiedFrom = original.Code;
        await reports.UpdateAsync(created.Id, created, cancellationToken);
        return created;
    }

    public async Task<ReportResult> RunAsync(
        string idOrCode, IReadOnlyDictionary<string, string?>? parameters, RunOptions options, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var report = await GetAsync(idOrCode, caller, cancellationToken);
        var result = await runner.RunAsync(report, parameters, caller, options, cancellationToken);
        if (options.Skip == 0) await CountRunAsync(report.Code, caller.ClientId, cancellationToken);   // the next page is the same run
        return result;
    }

    /// <summary>A saved report was run or exported ("Runs"); dashboards and KPIs refreshing themselves don't count.</summary>
    public Task CountRunAsync(string code, string? clientId, CancellationToken cancellationToken) =>
        runs is null ? Task.CompletedTask : runs.AddAsync(clientId, code, DateTime.UtcNow, cancellationToken);

    /// <summary>Report Library rows, with how often each was run.</summary>
    public async Task<IReadOnlyList<object>> RowsAsync(IReadOnlyList<ReportSummary> found, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var counts = runs is null ? [] : await runs.OfAsync(caller.ClientId, found.Select(r => r.Report.Code), cancellationToken);
        return found.Select(r => StandardCustomEndpoints.Row(r, counts.GetValueOrDefault(r.Report.Code))).ToList();
    }

    /// <summary>Runs a report that isn't saved (the builder's preview): at most <see cref="PreviewRows"/> rows.</summary>
    public Task<ReportResult> PreviewAsync(
        SaveReportCommand command, IReadOnlyDictionary<string, string?>? parameters, bool includeTotal, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var report = Draft(command, caller);
        return runner.RunAsync(report, parameters, caller, new RunOptions(Take: Math.Min(PreviewRows, report.RowLimit), IncludeTotal: includeTotal), cancellationToken);
    }

    /// <summary>An unsaved report from the builder (preview, ad-hoc export / API query).</summary>
    public ReportDefinition Draft(SaveReportCommand command, PlatformCaller caller)
    {
        var report = new ReportDefinition { Code = "query", Name = ReportText.Clean(command.Name, 120) ?? "Query", Kind = ReportKinds.Custom, ClientId = caller.ClientId };
        Apply(report, command with { Name = report.Name, Visibility = ReportVisibility.Private }, caller, isNew: true);
        return report;
    }

    private void Apply(ReportDefinition report, SaveReportCommand command, PlatformCaller caller, bool isNew)
    {
        report.Name = ReportText.Clean(command.Name, 120) ?? (isNew ? throw PlatformException.Invalid("Name is required") : report.Name);
        report.Description = command.Description is null ? report.Description : ReportText.Clean(command.Description, 1000);
        report.Category = command.Category is null ? report.Category : ReportText.Clean(command.Category, 80);
        report.Source = command.Source ?? report.Source ?? throw PlatformException.Invalid("Choose a data source");
        report.Columns = command.Columns ?? report.Columns;
        report.Filters = command.Filters ?? report.Filters;
        report.Parameters = command.Parameters ?? report.Parameters;
        report.GroupBy = command.GroupBy ?? report.GroupBy;
        report.Measures = command.Measures ?? report.Measures;
        report.Sort = command.Sort ?? report.Sort;
        report.RowLimit = command.RowLimit ?? report.RowLimit;
        report.Chart = command.Chart ?? report.Chart;
        if (report.Chart is { } chart) chart.Type = ReportChartTypes.Parse(chart.Type) ?? chart.Type;
        if (command.TemplateCode is not null) report.TemplateCode = ReportText.Clean(command.TemplateCode, 40);

        var visibility = command.Visibility is null ? report.Visibility
            : ReportVisibility.Parse(command.Visibility) ?? throw PlatformException.Invalid($"Visibility is one of {string.Join(", ", ReportVisibility.All)}");
        if (ReportVisibility.IsShared(visibility) && visibility != report.Visibility && !caller.Allows(A360Actions.Create))
        {
            throw PlatformException.Forbidden($"Sharing a report needs the create permission of {PlatformAccess.PermissionModule}; keep it private");
        }

        report.Visibility = visibility;
        if (visibility == ReportVisibility.Team && (command.TeamRoles is not null || report.TeamRoles.Count == 0))
        {
            report.TeamRoles = ReportHttp.TeamRoles(command.TeamRoles, caller);
            if (report.TeamRoles.Count == 0) throw PlatformException.Invalid("Name the team's roles (TeamRoles); you have no role to share with");
        }

        var plan = runner.Plan(report);
        runner.RequireAccess(plan.Source, caller, export: false);

        if (command.Module is not null)
        {
            var module = ReportText.Clean(command.Module, 80);
            report.Module = module is null || module.Equals(plan.Source.Library, StringComparison.OrdinalIgnoreCase) ? null
                : ReportText.Pick(module, ReportSources.Libraries) ?? throw PlatformException.Invalid($"Module is one of {string.Join(", ", ReportSources.Libraries)}");
        }

        if (command.ReportType is not null)
        {
            report.ReportType = ReportText.Pick(command.ReportType, ReportTypes.All) ?? throw PlatformException.Invalid($"Report type is one of {string.Join(", ", ReportTypes.All)}");
        }

        CheckType(report, plan);
    }

    /// <summary>The design matches its type: Tabular lists rows, Summary groups with totals, Analytical also draws a chart.</summary>
    public static void CheckType(ReportDefinition report, ReportPlan plan)
    {
        switch (report.ReportType)
        {
            case ReportTypes.Tabular when plan.IsGrouped:
                throw PlatformException.Invalid("A Tabular report lists rows; remove the grouping and totals, or choose Summary");
            case ReportTypes.Summary or ReportTypes.Analytical when !plan.IsGrouped:
                throw PlatformException.Invalid($"A {report.ReportType} report groups rows with totals: add a Group by or a total (count, sum …)");
            case ReportTypes.Analytical when report.Chart is null || report.Chart.Type == ReportChartTypes.Table:
                report.Chart = new ReportChart { Type = plan.Groups.Count > 0 ? ReportChartTypes.Column : ReportChartTypes.Kpi };
                break;
        }
    }

    private async Task<string> CodeAsync(string? wanted, PlatformCaller caller, string? exceptId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(wanted))
        {
            return await numbers.ReportAsync(caller.ClientId, cancellationToken);
        }

        var code = wanted.Trim().ToUpperInvariant();
        if (!ReportText.IsCode(code)) throw PlatformException.Invalid("Code: letters, digits, '-', '_' and '.', up to 40");
        if (code.StartsWith("STD-", StringComparison.Ordinal)) throw PlatformException.Invalid("Codes starting with STD- are kept for standard reports");
        if (await reports.CodeTakenAsync(code, caller.ClientId, exceptId, cancellationToken)) throw PlatformException.Conflict($"Report code {code} is already used");
        return code;
    }

    private async Task<ReportDefinition> EditableAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var report = await GetAsync(id, caller, cancellationToken);
        if (report.Kind == ReportKinds.Standard) throw PlatformException.Conflict($"{report.Code} is a standard report; copy it to change it");
        return CanEdit(report, caller)
            ? report
            : throw PlatformException.Forbidden($"Only the owner of {report.Code}, or someone allowed to edit in {PlatformAccess.PermissionModule}, can change it");
    }

    private async Task<ReportDefinition> SaveAsync(ReportDefinition report, PlatformCaller caller, CancellationToken cancellationToken)
    {
        report.UpdatedAt = DateTime.UtcNow;
        report.UpdatedBy = caller.Actor.Name;
        report.Revision++;
        return await reports.ReplaceIfRevisionAsync(report, cancellationToken)
            ? report
            : throw PlatformException.Conflict($"{report.Code} was changed by someone else at the same time; reload it and try again");
    }
}
