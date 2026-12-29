using System.Globalization;
using A360.Dashboard.Api.Contracts;
using A360.Dashboard.Api.Scope;
using A360.Dashboard.Repository.ReportsOverview;

namespace A360.Dashboard.Api.ReportsOverview;

/// <summary>
/// Dashboard › Reports: the library, schedules, exports and activity of both reporting services (Reports &amp; Analytics and the
/// Reporting Engine) on one page. Read-only: creating, scheduling and starring stay with those services. Everything is limited
/// to the reports the person may see. A figure without data is null, never an assumed value.
/// </summary>
public sealed class ReportsOverviewService(IReportsOverviewRepository repository, DashboardScopeLoader scopes, IConfiguration configuration)
{
    public static readonly string[] Tabs = ["all", "favorites", "shared", "mine"];

    private const int WidgetRows = 5;
    private const double DefaultFreshnessTarget = 95;
    private const string NeedsReview = "Needs review";
    private const string Failed = "Failed";
    private const string BuiltIn = "System";
    private const string NoModule = "Other";

    /// <summary>A run this late was missed.</summary>
    private static readonly TimeSpan Late = TimeSpan.FromHours(1);

    private static readonly (string Key, string Name)[] Formats = [("pdf", "PDF"), ("xlsx", "Excel"), ("csv", "CSV")];

    private sealed record Item(LibraryReport Report, ReportsRow Row);

    private sealed record Data(
        List<Item> Items, List<ReportTimetable> Schedules, List<ReportExportRecord> Exports, bool IsFiltered, DashboardPeriod Period, DateTime Now);

    public async Task<ReportsFiltersResponse> GetFiltersAsync(ReportViewer viewer, CancellationToken ct)
    {
        var rows = (await LoadAsync(viewer, new ReportsOverviewQuery(), ct)).Items.Select(i => i.Row).ToList();
        static List<string> Distinct(IEnumerable<string?> values) =>
            values.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        return new ReportsFiltersResponse(Distinct(rows.Select(r => r.Module)), Distinct(rows.Select(r => r.Type)), Distinct(rows.Select(r => r.Owner)),
            [7, 30, 90], DashboardFilterQuery.DefaultDays);
    }

    public async Task<ReportsOverviewResponse> GetAsync(ReportViewer viewer, ReportsOverviewQuery query, CancellationToken ct)
    {
        var data = await LoadAsync(viewer, query, ct);
        var (period, now) = (data.Period, data.Now);
        var deliveriesTask = repository.GetDeliveriesAsync(viewer.ClientId, period.From, period.To, ct);
        var eventsTask = repository.GetEventsAsync(viewer.ClientId, period.From, period.To, ct);
        // API calls do not say which report they read, so they are left out when the reports are filtered.
        var callsTask = data.IsFiltered ? null : repository.GetApiCallsAsync(viewer.ClientId, period.From, period.To, ct);
        await Task.WhenAll([deliveriesTask, eventsTask, .. callsTask is null ? Array.Empty<Task>() : [callsTask]]);

        var engineCodes = CodesOf(data, ReportSources.Engine);
        var exports = data.Exports.Where(e => period.Contains(e.At)).ToList();
        var deliveries = deliveriesTask.Result.Where(d => engineCodes.Contains(d.ReportCode))
            .Concat(data.Schedules.Where(s => s.Source == ReportSources.Standard && s.LastStatus is not null && period.Contains(s.LastRunAt))
                .Select(s => new ReportDeliveryRecord(s.ReportCode, true, s.LastStatus!, s.LastRunAt!.Value)))
            .ToList();
        var lastRuns = data.Items.Where(i => period.Contains(i.Report.GeneratedAt)).Select(i => i.Report.GeneratedAt!.Value).ToList();
        var ids = data.Items.Select(i => i.Report.Id).ToHashSet();
        var views = eventsTask.Result.Where(e => e.Action == "Viewed" && ids.Contains(e.EntityId)).ToList();

        var rows = data.Items.Select(i => i.Row).ToList();
        var active = data.Schedules.Where(s => s.IsActive).ToList();
        var scheduled = active.Select(s => (s.Source, s.ReportCode.ToUpperInvariant())).Distinct().Count();
        var stale = active.Count(s => IsStale(s, now));
        var run = active.Count(s => s.IsRun);
        var freshness = Ratio(run - stale, run);
        var target = double.TryParse(configuration["Dashboard:ReportFreshnessTarget"], CultureInfo.InvariantCulture, out var configured) ? configured : DefaultFreshnessTarget;
        var pending = data.Items.Count(i => string.Equals(i.Report.Status, NeedsReview, StringComparison.OrdinalIgnoreCase));
        var mostViewed = rows.Where(r => r.Views > 0).OrderByDescending(r => r.Views).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).Take(WidgetRows).ToList();
        var top = mostViewed.Select(r => new ReportsMostViewed(r.Source, r.Code, r.Name, r.Views)).ToList();
        var delivery = Delivery(exports, deliveries, callsTask?.Result);
        var featured = mostViewed.FirstOrDefault() ?? Newest(rows).FirstOrDefault();

        return new ReportsOverviewResponse(
            period.From,
            period.To,
            now,
            new ReportsCards(
                new ReportsKpi(rows.Count, null, Change(rows.Count, data.Items.Count(i => i.Report.CreatedAt is null || i.Report.CreatedAt < period.From))),
                new ReportsKpi(scheduled, Ratio(scheduled, rows.Count)),
                // Only the engine keeps earlier runs, so only its files can be compared.
                new ReportsKpi(exports.Count + lastRuns.Count, null, Change(exports.Count, data.Exports.Count(e => period.Previous.Contains(e.At)))),
                top.FirstOrDefault(),
                new ReportsFreshness(freshness, target, freshness is null ? null : freshness >= target ? "On Target" : "Below SLA", run - stale, run),
                pending),
            period.Intervals().Select(i =>
            {
                bool In(DateTime at) => at >= i.From && at < i.To;
                return new ReportsActivityPoint(i.Label, i.From, i.To,
                    exports.Count(e => In(e.At)) + lastRuns.Count(In), views.Count(e => In(e.At)), exports.Count(e => !e.IsScheduled && In(e.At)),
                    deliveries.Count(d => d.IsScheduled && In(d.At)));
            }).ToList(),
            rows.GroupBy(r => r.Module, StringComparer.OrdinalIgnoreCase)
                .Select(g => new ReportsSlice(g.Key, g.Count(), Ratio(g.Count(), rows.Count) ?? 0))
                .OrderByDescending(s => s.Count).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            Insights(pending, delivery.Total - delivery.Succeeded, active.Count, stale),
            Timetable(data).Take(WidgetRows).ToList(),
            featured is null ? null : await PreviewAsync(viewer, data, featured, ct),
            top,
            delivery,
            Activity(data, eventsTask.Result).Take(WidgetRows).ToList());
    }

    /// <summary>The Report Library: one tab, searched by name, code, description or owner; last updated first.</summary>
    public async Task<List<ReportsRow>> GetLibraryAsync(ReportViewer viewer, ReportsOverviewQuery query, string tab, string? search, CancellationToken ct)
    {
        var data = await LoadAsync(viewer, query, ct);
        var text = search?.Trim();
        return Newest(data.Items.Where(i => tab switch
            {
                "favorites" => i.Report.IsFavorite,
                "shared" => i.Report.IsShared,
                "mine" => i.Report.IsMine,
                _ => true
            })
            .Select(i => i.Row)
            .Where(r => string.IsNullOrEmpty(text) || new[] { r.Name, r.Code, r.Description, r.Owner }.Any(v => v?.Contains(text, StringComparison.OrdinalIgnoreCase) == true)))
            .ToList();
    }

    public async Task<List<ReportsScheduleRow>> GetSchedulesAsync(ReportViewer viewer, ReportsOverviewQuery query, CancellationToken ct) =>
        Timetable(await LoadAsync(viewer, query, ct)).ToList();

    public async Task<List<ReportsActivityRow>> GetActivityAsync(ReportViewer viewer, ReportsOverviewQuery query, CancellationToken ct)
    {
        var data = await LoadAsync(viewer, query, ct);
        return Activity(data, await repository.GetEventsAsync(viewer.ClientId, data.Period.From, data.Period.To, ct)).ToList();
    }

    /// <summary>One report, by code or id. Null when the person does not see such a report.</summary>
    public async Task<ReportsPreview?> GetPreviewAsync(ReportViewer viewer, string report, string? source, CancellationToken ct)
    {
        var data = await LoadAsync(viewer, new ReportsOverviewQuery(), ct);
        var row = data.Items.Select(i => i.Row).FirstOrDefault(r => (source is null || Same(r.Source, source)) && (Same(r.Code, report) || r.Id == report));
        return row is null ? null : await PreviewAsync(viewer, data, row, ct);
    }

    // ------------------------------------------------------------------ data

    private async Task<Data> LoadAsync(ReportViewer viewer, ReportsOverviewQuery query, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var period = query.Dates.Period(now);
        var reportsTask = repository.GetReportsAsync(viewer, ct);
        var schedulesTask = repository.GetEngineSchedulesAsync(viewer, ct);
        var exportsTask = repository.GetExportsAsync(viewer.ClientId, period.Previous.From, period.To, ct);
        var viewsTask = repository.CountViewsAsync(viewer.ClientId, ct);
        var runsTask = repository.CountRunsAsync(viewer.ClientId, ct);
        await Task.WhenAll(reportsTask, schedulesTask, exportsTask, viewsTask, runsTask);

        var formatOfSchedule = schedulesTask.Result.Where(s => s.Format is not null).GroupBy(s => s.ReportCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Format, StringComparer.OrdinalIgnoreCase);
        var formatOfExport = exportsTask.Result.Where(e => e.Format is not null and not "json").GroupBy(e => e.ReportCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.MaxBy(e => e.At)!.Format, StringComparer.OrdinalIgnoreCase);

        var (module, type, owner) = (Clean(query.Module), Clean(query.Type), Clean(query.Owner));
        var items = reportsTask.Result.Select(r => new Item(r, Row(r)))
            .Where(i => module is null || Same(i.Row.Module, module))
            .Where(i => type is null || Same(i.Row.Type, type))
            .Where(i => owner is null || Same(i.Row.Owner, owner))
            .ToList();
        var codes = items.Where(i => i.Report.Source == ReportSources.Engine).Select(i => i.Report.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);

        return new Data(
            items,
            items.Select(i => i.Report.Schedule).OfType<ReportTimetable>().Concat(schedulesTask.Result.Where(s => codes.Contains(s.ReportCode))).ToList(),
            exportsTask.Result.Where(e => codes.Contains(e.ReportCode)).ToList(),
            module is not null || type is not null || owner is not null, period, now);

        ReportsRow Row(LibraryReport r)
        {
            var engine = r.Source == ReportSources.Engine;
            var format = r.Schedule?.Format ?? (engine ? formatOfSchedule.GetValueOrDefault(r.Code) ?? formatOfExport.GetValueOrDefault(r.Code) : null);
            return new ReportsRow(
                r.Source, r.Id, r.Code, r.Name, r.Description, r.Module ?? NoModule, r.UpdatedAt ?? r.CreatedAt, r.Owner ?? BuiltIn, format?.ToUpperInvariant(), r.Status,
                engine ? runsTask.Result.GetValueOrDefault(r.Code) : viewsTask.Result.GetValueOrDefault(r.Id),
                r.IsFavorite, r.Source == ReportSources.Custom, r.IsMine);
        }
    }

    private static HashSet<string> CodesOf(Data data, string source) =>
        data.Items.Where(i => i.Report.Source == source).Select(i => i.Report.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<ReportsRow> Newest(IEnumerable<ReportsRow> rows) =>
        rows.OrderByDescending(r => r.LastUpdated).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Id, StringComparer.Ordinal);

    // ------------------------------------------------------------------ schedules

    private static bool IsStale(ReportTimetable s, DateTime now) => s is { IsActive: true, IsRun: true } && (Same(s.LastStatus, Failed) || s.NextRunAt < now - Late);

    /// <summary>Active ones first, by their next run.</summary>
    private static IEnumerable<ReportsScheduleRow> Timetable(Data data) => data.Schedules
        .OrderByDescending(s => s.IsActive).ThenBy(s => s.NextRunAt ?? DateTime.MaxValue).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
        .Select(s => new ReportsScheduleRow(
            s.Source, s.Id, s.ReportCode, s.Name, Describe(s), s.Recipients, s.IsActive ? s.NextRunAt : null, s.IsActive, s.LastRunAt, s.LastStatus, IsStale(s, data.Now), s.IsRun));

    private static string Describe(ReportTimetable s)
    {
        var days = string.Join(", ", s.Days.Select(d => d == "31" ? "the last day" : int.TryParse(d, out _) ? $"day {d}" : d));
        var when = s.Frequency?.ToLowerInvariant() switch
        {
            "daily" => "Every day",
            "weekdays" => "Monday to Friday",
            "weekly" => days.Length == 0 ? "Every week" : $"Every {days}",
            "monthly" => days.Length == 0 ? "Every month" : $"Every month on {days}",
            "quarterly" => days.Length == 0 ? "Every quarter" : $"Every quarter on {days}",
            "once" => "Once",
            _ => s.Frequency ?? "Scheduled"
        };
        return s.Time is null ? when : $"{when} at {s.Time} ({s.TimeZone ?? "UTC"})";
    }

    // ------------------------------------------------------------------ widgets

    private static ReportsDelivery Delivery(List<ReportExportRecord> exports, List<ReportDeliveryRecord> deliveries, (int Calls, int Succeeded)? calls)
    {
        var tried = deliveries.Where(d => d.Outcome is "Sent" or Failed).ToList();
        var sent = tried.Count(d => d.Outcome == "Sent");
        var files = exports.Where(e => e.Format is not null && e.Channel != "Api").ToList();
        var channels = Formats.Select(f => (f.Key, f.Name)).Concat(files.Select(e => e.Format!).Distinct().Except(Formats.Select(f => f.Key)).Order().Select(f => (Key: f, Name: f.ToUpperInvariant())))
            .Select(f => new ReportsChannel(f.Key, f.Name, files.Count(e => e.Format == f.Key), null, null)).ToList();
        if (calls is { } api) channels.Add(new ReportsChannel("api", "API", api.Calls, api.Succeeded, Ratio(api.Succeeded, api.Calls)));
        channels.Add(new ReportsChannel("email", "Email", tried.Count, sent, Ratio(sent, tried.Count)));
        return new ReportsDelivery(Ratio(sent, tried.Count), sent, tried.Count, channels);
    }

    /// <summary>Only those with a count.</summary>
    private static List<ReportsInsight> Insights(int pending, int failed, int active, int stale)
    {
        static string N(int count, string one, string many) => $"{count} {(count == 1 ? one : many)}";
        return new List<ReportsInsight>
        {
            new("pending-approval", "Warning", pending, N(pending, "report is awaiting review", "reports are awaiting review")),
            new("failed-deliveries", "Critical", failed, N(failed, "report delivery failed", "report deliveries failed")),
            new("active-schedules", "Info", active, N(active, "schedule is active", "schedules are active")),
            new("stale-data", "Warning", stale, N(stale, "scheduled report has stale data", "scheduled reports have stale data"))
        }.Where(i => i.Count > 0).ToList();
    }

    /// <summary>Only what concerns a report, schedule or export the person may see.</summary>
    private static IEnumerable<ReportsActivityRow> Activity(Data data, IReadOnlyList<ReportEvent> events)
    {
        var names = data.Items.ToDictionary(i => i.Report.Id, i => i.Report.Name);
        foreach (var schedule in data.Schedules) names.TryAdd(schedule.Id, schedule.Name);
        foreach (var export in data.Exports) names.TryAdd(export.Id, export.ReportName ?? export.ReportCode);

        return events.Where(e => names.ContainsKey(e.EntityId)).Select(e =>
        {
            var action = e is { EntityType: "Report Schedule", Action: "Created" } ? "Scheduled" : e.Action;
            return new ReportsActivityRow(e.By, action, $"{action} \"{names[e.EntityId]}\"", e.At);
        });
    }

    private async Task<ReportsPreview> PreviewAsync(ReportViewer viewer, Data data, ReportsRow row, CancellationToken ct)
    {
        ReportsAssetHeadline? headline = null;
        if (Same(row.Module, "Assets") || Same(row.Module, "Asset"))
        {
            var (_, assets, _) = await scopes.LoadAsync(viewer.ClientId, new DashboardFilterQuery(), ct);
            headline = new ReportsAssetHeadline(assets.Count, Ratio(assets.Count(a => Same(a.Status, "Active")), assets.Count), assets.Count(a => Same(a.Criticality, "Critical")));
        }

        var report = data.Items.First(i => i.Row == row).Report;
        var generated = row.Source == ReportSources.Engine
            ? data.Exports.Where(e => Same(e.ReportCode, row.Code)).Select(e => (DateTime?)e.At).Max()
            : report.GeneratedAt;
        var code = Uri.EscapeDataString(row.Code);
        var (view, download) = row.Source switch
        {
            ReportSources.Standard => ($"/api/standard-reports/{code}/details", (string?)null),
            ReportSources.Custom => ($"/api/custom-reports/{code}/preview", $"/api/custom-reports/{code}/export"),
            _ => ($"/api/reporting-engine/reports/{code}/data", $"/api/reporting-engine/exports/reports/{code}")
        };
        return new ReportsPreview(row, generated, headline, view, download);
    }

    // ------------------------------------------------------------------ maths

    private static double? Ratio(int part, int total) => total == 0 ? null : Math.Round(100d * part / total, 1);

    private static double? Change(int current, int before) => before == 0 ? null : Math.Round(100d * (current - before) / before, 1);

    private static string? Clean(string? value) => AssetOverviewQuery.Clean(value);

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
