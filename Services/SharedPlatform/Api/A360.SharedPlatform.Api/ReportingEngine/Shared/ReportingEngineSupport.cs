using System.Text.RegularExpressions;
using A360.Repository.Sequences;

namespace A360.SharedPlatform.Api.ReportingEngine.Shared;

/// <summary>Settings of the Reporting Engine (section "ReportingEngine").</summary>
public sealed class ReportingEngineSettings
{
    public const string SectionName = "ReportingEngine";

    /// <summary>Rows a report shows at most (its own row limit can be lower).</summary>
    public int MaxRows { get; set; } = 10_000;

    /// <summary>Rows an export file holds at most.</summary>
    public int MaxExportRows { get; set; } = 50_000;

    /// <summary>Rows per page of the export API at most.</summary>
    public int ApiMaxPageSize { get; set; } = 1_000;

    /// <summary>A report query is stopped after this long.</summary>
    public int QueryTimeoutSeconds { get; set; } = 30;

    /// <summary>Time zone of date filters ("today", "last 7 days") and date grouping; IANA or Windows id.</summary>
    public string TimeZone { get; set; } = "UTC";

    /// <summary>Exports need the "export" permission of the data's module (Role &amp; Access Control); viewing needs "view".</summary>
    public bool RequireExportPermission { get; set; } = true;

    /// <summary>Put the standard reports and dashboards in the database at start-up.</summary>
    public bool SeedStandard { get; set; } = true;

    /// <summary>Export files are kept this long for "Download history"; 0 keeps none.</summary>
    public int KeepExportFilesDays { get; set; } = 30;

    /// <summary>Files larger than this are not kept (MongoDB documents hold at most 16 MB).</summary>
    public int KeepExportFileMaxMb { get; set; } = 15;

    /// <summary>Rows a PDF, Word or PowerPoint file shows at most (the rest is in Excel / CSV).</summary>
    public int MaxDocumentRows { get; set; } = 2_000;

    /// <summary>Run due scheduled reports.</summary>
    public bool SchedulesEnabled { get; set; } = true;

    /// <summary>Seconds between looks for due schedules.</summary>
    public int SchedulePollSeconds { get; set; } = 60;

    /// <summary>Link in the notification of a scheduled report; {id} is the export id.</summary>
    public string DownloadLink { get; set; } = "/platform-services/reporting-engine/export-api?export={id}";

    /// <summary>Public address of the export API shown on the API Integration panel (sample request).</summary>
    public string PublicApiBaseUrl { get; set; } = "/api/reporting-engine/external/v1";

    /// <summary>Calls an API key may make in an hour, unless the client has set its own limit.</summary>
    public int ApiCallsPerHour { get; set; } = 1_000;

    /// <summary>The log of API calls is kept this long (at least 62 days, for the month before).</summary>
    public int KeepApiCallsDays { get; set; } = 90;

    /// <summary>API keys live at most this many days.</summary>
    public int MaxApiKeyDays { get; set; } = 730;
}

public static class ReportActions
{
    /// <summary>The permission-matrix action for taking data out (files, export API).</summary>
    public const string Export = "export";
}

public sealed class ReportingNumbers(INumberingService numbering)
{
    public const string Module = "Shared Platform Services";

    private static readonly NumberingDefault Report = new("platform_report", n => $"RPT-{n:D4}");
    private static readonly NumberingDefault Dashboard = new("platform_report_dashboard", n => $"DSH-{n:D3}");
    private static readonly NumberingDefault Template = new("platform_report_template", n => $"TPL-{n:D3}");
    private static readonly NumberingDefault Schedule = new("platform_report_schedule", n => $"SCH-{n:D3}");
    private static readonly NumberingDefault List = new("platform_report_distribution_list", n => $"DST-{n:D3}");
    private static readonly NumberingDefault Delivery = new("platform_report_delivery", n => $"DLV-{n:D5}");
    private static readonly NumberingDefault Export = new("platform_report_export", n => $"EXP-{n:D4}");
    private static readonly NumberingDefault Kpi = new("platform_report_kpi", n => $"KPI-{n:D3}");
    private static readonly NumberingDefault Widget = new("platform_report_widget", n => $"WGT-{n:D3}");

    private static readonly NumberingDefault Feed = new("platform_report_feed", n => $"FED-{n:D3}");

    public Task<string> FeedAsync(string? clientId, CancellationToken cancellationToken) => numbering.NextAsync(Module, "Report Data Feed", Feed, clientId, cancellationToken);
    public Task<string> TemplateAsync(string? clientId, CancellationToken cancellationToken) => numbering.NextAsync(Module, "Report Template", Template, clientId, cancellationToken);
    public Task<string> ScheduleAsync(string? clientId, CancellationToken cancellationToken) => numbering.NextAsync(Module, "Report Schedule", Schedule, clientId, cancellationToken);
    public Task<string> ListAsync(string? clientId, CancellationToken cancellationToken) => numbering.NextAsync(Module, "Report Distribution List", List, clientId, cancellationToken);
    public Task<string> DeliveryAsync(string? clientId, CancellationToken cancellationToken) => numbering.NextAsync(Module, "Report Delivery", Delivery, clientId, cancellationToken);
    public Task<string> ExportAsync(string? clientId, CancellationToken cancellationToken) => numbering.NextAsync(Module, "Report Export", Export, clientId, cancellationToken);
    public Task<string> KpiAsync(string? clientId, CancellationToken cancellationToken) => numbering.NextAsync(Module, "KPI", Kpi, clientId, cancellationToken);
    public Task<string> WidgetAsync(string? clientId, CancellationToken cancellationToken) => numbering.NextAsync(Module, "Dashboard Widget", Widget, clientId, cancellationToken);

    public Task<string> ReportAsync(string? clientId, CancellationToken cancellationToken) => numbering.NextAsync(Module, "Report", Report, clientId, cancellationToken);
    public Task<string> DashboardAsync(string? clientId, CancellationToken cancellationToken) => numbering.NextAsync(Module, "Dashboard", Dashboard, clientId, cancellationToken);
}

public static partial class ReportText
{
    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]{0,40}$")]
    private static partial Regex KeyPattern();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_.-]{0,39}$")]
    private static partial Regex CodePattern();

    public static bool IsKey(string? value) => value is not null && KeyPattern().IsMatch(value);

    public static bool IsCode(string? value) => value is not null && CodePattern().IsMatch(value);

    /// <summary>Trimmed, without control characters, at most <paramref name="max"/> characters; null when empty.</summary>
    public static string? Clean(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var text = new string(value.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return text.Length == 0 ? null : text.Length > max ? text[..max] : text;
    }

    public static string? Pick(string? value, IEnumerable<string> allowed) =>
        value is null ? null : allowed.FirstOrDefault(a => a.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The IANA id of a time zone (MongoDB date functions take IANA ids only).</summary>
    public static (TimeZoneInfo Zone, string Iana) Zone(string? id)
    {
        try
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(string.IsNullOrWhiteSpace(id) ? "UTC" : id.Trim());
            var iana = zone.HasIanaId ? zone.Id : TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var converted) ? converted : "UTC";
            return (zone, iana);
        }
        catch (TimeZoneNotFoundException)
        {
            return (TimeZoneInfo.Utc, "UTC");
        }
    }
}

/// <summary>Permissions kept for later (scheduled runs, API keys), and the caller rebuilt from them.</summary>
public static class ReportAccess
{
    public static ReportAccessSnapshot Snapshot(PlatformCaller caller) => new()
    {
        User = caller.Actor.Name, Keys = caller.Actor.Keys.ToList(), Roles = caller.Actor.Roles.ToList(), FullAccess = caller.Actor.FullAccess,
        Modules = (caller.Access?.Modules ?? []).Select(m => new ReportModuleAccess { Module = m.Module, Actions = m.Actions ?? [] }).ToList(),
        Sites = caller.Access?.Scope?.Sites, Categories = caller.Access?.Scope?.Categories, TakenAt = DateTime.UtcNow
    };

    /// <summary>
    /// A caller acting with the kept permissions. <paramref name="keys"/> are the keys it is known by (the owner's for a
    /// schedule, so it sees their private reports; "apikey:{id}" for a key, so it sees only shared ones).
    /// </summary>
    public static PlatformCaller Caller(ReportAccessSnapshot snapshot, string name, IReadOnlyList<string> keys, string? clientId, string? tenantId, bool asOwner = true)
    {
        var access = new A360.Security.CallerAccess(null, snapshot.FullAccess,
            snapshot.Modules.Select(m => new A360.Security.ModuleAccess(m.Module, m.Actions.ToList())).ToList(), snapshot.Roles.ToList(),
            snapshot.Sites is null && snapshot.Categories is null ? null : new A360.Security.CallerScope(snapshot.Sites, snapshot.Categories));
        // An API key never acts as an administrator in the catalogue (it sees only standard and shared items), even when its creator was one.
        return new PlatformCaller(new PlatformActor(name, keys, snapshot.Roles, asOwner && snapshot.FullAccess, false), access, clientId, tenantId);
    }

    /// <summary>Sees every row of the client (no site limit): KPI values from such a caller are kept for trends.</summary>
    public static bool SeesWholeClient(PlatformCaller caller) =>
        caller.Actor.FullAccess || caller.Access?.Scope?.Sites is not { Count: > 0 };
}

/// <summary>Paging of the screens' lists ("Showing 1 – 6 of 28").</summary>
public static class ReportPaging
{
    public static (int Page, int Size, int Skip) Of(int? page, int? pageSize, int defaultSize = 10)
    {
        var size = Math.Clamp(pageSize ?? defaultSize, 1, 200);
        var number = Math.Max(1, page ?? 1);
        return (number, size, (number - 1) * size);
    }

    public static object Page<T>(IReadOnlyList<T> items, long total, int page, int size) => new
    {
        Items = items, Total = total, Page = page, PageSize = size, Pages = (int)Math.Ceiling(total / (double)size),
        Showing = total == 0 ? "Showing 0 of 0" : $"Showing {(page - 1) * size + 1} \u2013 {Math.Min(total, (long)page * size)} of {total}"
    };
}
