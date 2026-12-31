using System.Globalization;
using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.ComplianceManagement.Shared;
using A360.AuditCompliance.Domain.ComplianceManagement;
using A360.AuditCompliance.Domain.Reports;
using A360.Repository.Activity;

namespace A360.AuditCompliance.Api.Reports;

/// <summary>The Generate Report dialog; Name is needed.</summary>
/// <param name="Group">The category's key or its short name; Compliance when left out.</param>
/// <param name="From">24 days back when left out.</param>
/// <param name="To">Today when left out.</param>
public sealed record ReportRequest(string? Name, string? Group, string? Type, string? From, string? To);

/// <summary>Generate now; a period left out stays as it was.</summary>
public sealed record GenerateRequest(string? From, string? To);

/// <summary>The Schedule Report dialog; NextDue and Recipients are needed.</summary>
/// <param name="Recipients">Email addresses, separated by commas or semicolons.</param>
public sealed record ReportScheduleRequest(string? Frequency, string? NextDue, string? Recipients);

/// <summary>The Settings dialog; what is left out stays as it is.</summary>
public sealed record ReportSettingsRequest(string? Format, bool? Logo, bool? EmailOnGenerate, string? Keep);

/// <param name="Tab">library (default), scheduled or mine.</param>
/// <param name="Group">A category's key, or all.</param>
public sealed record ReportFilter(string? Tab, string? Group, string? Search, string? Status);

/// <summary>The report library, its schedules, templates and settings. Schedules are kept; nothing runs or emails them yet.</summary>
public static class ReportEndpoints
{
    private static readonly string[] Tabs = ["library", "scheduled", "mine"];
    private static readonly string[] Headers = ["Report ID", "Report Name", "Category", "Type", "Last Generated", "Status", "Schedule", "Next Due", "Owner"];

    public static void MapReports(this RouteGroupBuilder module)
    {
        module.MapGet("", ListAsync);
        module.MapGet("/summary", SummaryAsync);
        // Me: whose reports the My Reports tab shows.
        module.MapGet("/options", (ReportLibrary library) => new { Me = library.Store.Caller.UserName, Groups = ReportRules.Groups.Select(g => new { g.Key, g.Label, g.Tag }), ReportRules.Statuses, ReportRules.Types, ReportRules.Frequencies, ReportRules.Formats, ReportRules.Keeps });
        module.MapGet("/templates", () => ReportRules.Templates);
        module.MapGet("/export", ExportAsync).LogsExport(nameof(ComplianceReport), "Report list");
        module.MapGet("/settings", async (ReportLibrary library, CancellationToken token) => Settings(await library.Store.SettingsAsync(token)));
        module.MapPut("/settings", async (ReportSettingsRequest request, ReportLibrary library, CancellationToken token) => Settings(await library.Store.SaveSettingsAsync((settings, form) =>
        {
            settings.ReportFormat = form.Pick(request.Format, "Format", "Default export format", ReportRules.Formats, settings.ReportFormat);
            settings.ReportKeep = form.Pick(request.Keep, "Keep", "Keep generated files for", ReportRules.Keeps, settings.ReportKeep);
            settings.ReportLogo = request.Logo ?? settings.ReportLogo;
            settings.ReportEmail = request.EmailOnGenerate ?? settings.ReportEmail;
        }, token)));

        module.MapPost("", CreateAsync);
        module.MapGet("/{key}", async (string key, ReportLibrary library, CancellationToken token) => Show(await library.GetAsync(key, token)));
        module.MapDelete("/{key}", async (string key, ReportLibrary library, CancellationToken token) =>
        {
            await library.DeleteAsync(key, token);
            return Results.NoContent();
        });
        module.MapGet("/{key}/download", DownloadAsync).LogsExport(nameof(ComplianceReport), "Report");
        module.MapPost("/{key}/generate", async (string key, GenerateRequest? request, ReportLibrary library, CancellationToken token) =>
        {
            var report = await library.GetAsync(key, token);
            var form = new Form();
            Period(form, report, form.Day(request?.From, "From") ?? report.From, form.Day(request?.To, "To") ?? report.To);
            form.Check();
            await library.GenerateAsync(report, token);
            return Show(report);
        });
        module.MapPut("/{key}/schedule", ScheduleAsync);
        module.MapDelete("/{key}/schedule", async (string key, ReportLibrary library, CancellationToken token) =>
        {
            var report = await library.GetAsync(key, token);
            if (report.Schedule is null) return Show(report);
            (report.Schedule, report.NextDue, report.FirstDue, report.Recipients, report.Status) = (null, null, null, [], ReportRules.Generated);
            await library.Store.SaveAsync(report, "Schedule removed", token);
            return Show(report);
        });
    }

    private static async Task<IResult> CreateAsync(ReportRequest request, ReportLibrary library, CancellationToken cancellationToken)
    {
        var today = library.Store.Clock.Today;
        var form = new Form();
        var report = new ComplianceReport { Status = ReportRules.Generated, Name = form.Need(request.Name, "Name", "Report name", 200) };
        var group = AuditText.Clean(request.Group) is { } wanted ? ReportRules.Groups.FirstOrDefault(g => AuditText.Same(g.Key, wanted) || AuditText.Same(g.Tag, wanted)) : ReportRules.GroupOf(ReportRules.Compliance);
        if (group is null) form.Error("Group", $"Category must be one of {string.Join(", ", ReportRules.Groups.Select(g => g.Key))}");
        report.Group = group?.Key ?? "";
        report.Type = form.Pick(request.Type, "Type", "Type", ReportRules.Types, ReportRules.Summary);
        Period(form, report, form.Day(request.From, "From") ?? today.AddDays(-24), form.Day(request.To, "To") ?? today);
        form.Check();
        await library.CreateAsync(report, cancellationToken);
        return Results.Created($"{ReportsModule.Route}/{report.Id}", Show(report));
    }

    private static void Period(Form form, ComplianceReport report, DateTime from, DateTime to)
    {
        if (from > to) form.Error("To", "Period To can't be before Period From");
        (report.From, report.To) = (from, to);
    }

    private static async Task<object> ScheduleAsync(string key, ReportScheduleRequest request, ReportLibrary library, CancellationToken cancellationToken)
    {
        var report = await library.GetAsync(key, cancellationToken);
        var form = new Form();
        var frequency = form.Pick(request.Frequency, "Frequency", "Frequency", ReportRules.Frequencies, report.Schedule ?? "Weekly");
        var due = form.NeedDay(request.NextDue, "NextDue", "Next run");
        if (due != default && due < library.Store.Clock.Today) form.Error("NextDue", "Next run can't be in the past");
        var recipients = form.Emails(request.Recipients, "Recipients", "Recipients");
        form.Check();
        (report.Schedule, report.NextDue, report.FirstDue, report.Recipients, report.Status) = (frequency, due, due, recipients, ReportRules.Scheduled);
        await library.Store.SaveAsync(report, $"Scheduled {frequency.ToLowerInvariant()} from {AuditText.Day(due)}", cancellationToken);
        return Show(report);
    }

    private static IEnumerable<ComplianceReport> OfTab(IEnumerable<ComplianceReport> reports, string? tab, string user)
    {
        var form = new Form();
        var wanted = form.Pick(tab, "Tab", "Tab", Tabs, "library");
        form.Check();
        return reports.Where(r => wanted switch { "scheduled" => r.Schedule is not null, "mine" => r.CreatedBy == user, _ => true });
    }

    private static bool Fits(ComplianceReport r, ReportFilter filter) =>
        ComplianceText.Is(filter.Group, r.Group) && ComplianceText.Is(filter.Status, r.Status) && ComplianceText.Has(filter.Search, r.Name, r.Code, ReportRules.GroupOf(r.Group).Tag, r.Type);

    /// <summary>Newest first, with how many reports each category has on this tab.</summary>
    private static async Task<object> ListAsync([AsParameters] ReportFilter filter, int? page, int? pageSize, ReportLibrary library, CancellationToken cancellationToken)
    {
        var tab = OfTab(await library.ListAsync(cancellationToken), filter.Tab, library.Store.Caller.UserName).ToList();
        var found = tab.FindAll(r => Fits(r, filter));
        var (rows, current, size) = AuditText.Page(found, page, pageSize, 8);
        return new { Rows = rows.Select(Show), Total = found.Count, Page = current, PageSize = size, All = tab.Count, Groups = ReportRules.Groups.Select(g => new { g.Key, Count = tab.Count(r => r.Group == g.Key) }) };
    }

    /// <summary>The figures at the top. Overdue items are scheduled reports whose day has passed without being generated.</summary>
    private static async Task<object> SummaryAsync(ReportLibrary library, CancellationToken cancellationToken)
    {
        var reports = await library.ListAsync(cancellationToken);
        var today = library.Store.Clock.Today;
        return new
        {
            Total = reports.Count, Scheduled = reports.Count(r => r.Schedule is not null), GeneratedThisMonth = reports.Count(r => r.LastGenerated >= today.AddDays(1 - today.Day)),
            Overdue = reports.Count(r => r.NextDue < today), NextDue = Day(reports.Where(r => r.NextDue >= today).Min(r => r.NextDue))
        };
    }

    private static async Task<IResult> ExportAsync([AsParameters] ReportFilter filter, string? codes, ReportLibrary library, CancellationToken cancellationToken)
    {
        var rows = ComplianceText.Ticked(OfTab(await library.ListAsync(cancellationToken), filter.Tab, library.Store.Caller.UserName).Where(r => Fits(r, filter)), codes, r => r.Code);
        return AuditText.Csv("audit-compliance-reports", Headers, rows.Select(r => (IReadOnlyList<object?>)[r.Code, r.Name, ReportRules.GroupOf(r.Group).Tag, r.Type, r.LastGenerated, r.Status, r.Schedule, r.NextDue, r.CreatedBy]));
    }

    /// <param name="format">PDF, Excel or CSV; the settings' default when left out.</param>
    private static async Task<IResult> DownloadAsync(string key, string? format, ReportLibrary library, CancellationToken cancellationToken)
    {
        var report = await library.GetAsync(key, cancellationToken);
        var form = new Form();
        var chosen = form.Pick(format, "Format", "Format", ReportRules.Formats, (await library.Store.SettingsAsync(cancellationToken)).ReportFormat);
        form.Check();
        var table = await library.TableAsync(report, cancellationToken);
        var group = ReportRules.GroupOf(report.Group);
        List<(string, string)> details =
        [
            ("Report ID", report.Code), ("Category", group.Tag), ("Type", report.Type), group.Dated ? ("Period", PeriodOf(report)) : ("As of", Long(report.LastGenerated)),
            ("Last generated", $"{library.Store.Clock.Local(report.GeneratedAt):yyyy-MM-dd HH:mm}"), ("Owner", report.CreatedBy ?? "–"), ("Compliant", $"{report.Compliant}"), ("In Progress", $"{report.InProgress}"),
            ("Non-Compliant", $"{report.NonCompliant}"), ("Not Applicable", $"{report.NotApplicable}"), ("Compliance rate", ReportRules.PercentOf(report.Compliant, report.NonCompliant) is { } percent ? $"{percent}%" : "–"),
            ("Compliance trend", string.Join(", ", report.Trend.Select(t => $"{t.Month}: {(t.Percent is { } p ? p.ToString("0.#", CultureInfo.InvariantCulture) + "%" : "–")}")))
        ];
        if (report.LimitedTo is { } maker) details.Add(("Covers", $"Only the sites and categories {maker} may see"));
        if (table.Total > table.Rows.Count) details.Add(("Rows", $"The first {table.Rows.Count} of {table.Total}"));
        var name = string.Join('-', new string([.. report.Name.Select(c => char.IsLetterOrDigit(c) ? c : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return ReportFiles.Write(chosen, name.Length == 0 ? report.Code : name, report.Name, details, table);
    }

    private static object Show(ComplianceReport r) => new
    {
        Key = r.Id, Id = r.Code, r.Name, r.Group, r.Type, LastGenerated = AuditText.Day(r.LastGenerated), r.Status, r.Schedule, NextDue = Day(r.NextDue), Recipients = string.Join(", ", r.Recipients), Owner = r.CreatedBy,
        Period = PeriodOf(r), From = AuditText.Day(r.From), To = AuditText.Day(r.To), PeriodApplies = ReportRules.GroupOf(r.Group).Dated, r.LimitedTo,
        Preview = new { r.Compliant, r.InProgress, r.NonCompliant, Na = r.NotApplicable, Percent = ReportRules.PercentOf(r.Compliant, r.NonCompliant) }, Trend = r.Trend.Select(t => new { t.Month, t.Percent })
    };

    private static string? Day(DateTime? date) => date is { } day ? AuditText.Day(day) : null;

    private static string Long(DateTime date) => date.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);

    private static string PeriodOf(ComplianceReport r) => $"{Long(r.From)} – {Long(r.To)}";

    private static object Settings(ComplianceSettings s) => new { Format = s.ReportFormat, Logo = s.ReportLogo, EmailOnGenerate = s.ReportEmail, Keep = s.ReportKeep };
}
