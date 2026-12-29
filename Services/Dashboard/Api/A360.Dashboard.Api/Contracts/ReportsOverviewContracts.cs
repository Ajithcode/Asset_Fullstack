using Microsoft.AspNetCore.Mvc;

namespace A360.Dashboard.Api.Contracts;

/// <summary>
/// The filter bar of the Reports dashboard. Empty or "all" means no filter. The period is the last <c>days</c> whole UTC days
/// ending today (default 30), or <c>from</c> … <c>to</c> (both included). There is no site: reports do not belong to one.
/// </summary>
public sealed class ReportsOverviewQuery
{
    [FromQuery(Name = "days")]
    public int? Days { get; init; }

    [FromQuery(Name = "from")]
    public DateTime? From { get; init; }

    [FromQuery(Name = "to")]
    public DateTime? To { get; init; }

    [FromQuery(Name = "module")]
    public string? Module { get; init; }

    /// <summary>The file type: pdf, xlsx or csv.</summary>
    [FromQuery(Name = "type")]
    public string? Type { get; init; }

    [FromQuery(Name = "owner")]
    public string? Owner { get; init; }

    public DashboardFilterQuery Dates => new() { Days = Days, From = From, To = To };
}

public sealed record ReportsFiltersResponse(
    IReadOnlyList<string> Modules, IReadOnlyList<string> Types, IReadOnlyList<string> Owners, IReadOnlyList<int> Days, int DefaultDays);

/// <param name="Value">Null when there is no data to work it out from.</param>
/// <param name="Change">Against the previous period, in percent; null when that has no data.</param>
public sealed record ReportsKpi(double? Value, double? Percent = null, double? Change = null);

public sealed record ReportsMostViewed(string Source, string Code, string Name, int Views);

/// <param name="Value">Percent of the active schedules whose last run succeeded and whose next one is not late.</param>
/// <param name="Status">On Target or Below SLA; null without a value.</param>
public sealed record ReportsFreshness(double? Value, double Target, string? Status, int Fresh, int Schedules);

/// <param name="TotalReports">Now; the change is against those that existed when the period started.</param>
/// <param name="ScheduledReports">Reports with an active schedule, and their share of all.</param>
/// <param name="ReportsGenerated">See <see cref="ReportsActivityPoint"/>.</param>
/// <param name="PendingApprovals">Standard reports whose status is Needs review.</param>
public sealed record ReportsCards(
    ReportsKpi TotalReports, ReportsKpi ScheduledReports, ReportsKpi ReportsGenerated, ReportsMostViewed? MostViewed, ReportsFreshness DataFreshness, int PendingApprovals);

/// <param name="Generated">Files the Reporting Engine made. Of a standard report only the last run is recorded, so it counts once.</param>
/// <param name="Viewed">Standard and custom reports opened; the engine records no date per view.</param>
/// <param name="Exported">Generated files a person or another system took out.</param>
/// <param name="Scheduled">Runs of a schedule, also failed ones.</param>
public sealed record ReportsActivityPoint(string Label, DateTime From, DateTime To, int Generated, int Viewed, int Exported, int Scheduled);

public sealed record ReportsSlice(string Name, int Count, double Percent);

/// <param name="Key">pending-approval, failed-deliveries, active-schedules or stale-data.</param>
public sealed record ReportsInsight(string Key, string Severity, int Count, string Message);

/// <param name="Source">standard, custom or engine: which service holds it.</param>
/// <param name="Type">PDF, XLSX or CSV: of its schedule, else of its last export in the period; null when it has neither.</param>
/// <param name="Views">Ever: opened, or for engine reports run or exported.</param>
/// <param name="CanFavorite">Only custom reports can be starred (PUT /api/custom-reports/{code}/favorite).</param>
public sealed record ReportsRow(
    string Source, string Id, string Code, string Name, string? Description, string Module, DateTime? LastUpdated, string Owner, string? Type, string? Status, int Views,
    bool IsFavorite, bool CanFavorite, bool IsMine);

/// <param name="Schedule">e.g. "Every Monday at 08:00 (Asia/Kolkata)".</param>
/// <param name="Id">For the engine, pause and resume it with POST /api/reporting-engine/schedules/{id}/pause or /resume.</param>
/// <param name="IsRun">False for custom reports: their schedule is saved, but no service runs it.</param>
public sealed record ReportsScheduleRow(
    string Source, string Id, string ReportCode, string Name, string Schedule, int Recipients, DateTime? NextRunAt, bool IsActive, DateTime? LastRunAt, string? LastStatus,
    bool IsStale, bool IsRun);

/// <param name="SuccessRate">Null when nothing was sent, or when failures are not recorded (file exports).</param>
public sealed record ReportsChannel(string Key, string Name, int Count, int? Succeeded, double? SuccessRate);

/// <summary>Reports sent to their recipients. A standard report keeps only its last run.</summary>
public sealed record ReportsDelivery(double? SuccessRate, int Succeeded, int Total, IReadOnlyList<ReportsChannel> Channels);

/// <param name="Message">e.g. Created "Asset Register".</param>
public sealed record ReportsActivityRow(string? User, string Action, string Message, DateTime At);

/// <summary>The headline of an asset report: the register as it is now.</summary>
public sealed record ReportsAssetHeadline(int TotalAssets, double? ActivePercent, int Critical);

/// <param name="Assets">Only for reports of the Assets module.</param>
/// <param name="ViewUrl">Where to open it.</param>
/// <param name="DownloadUrl">Null when its service has no download.</param>
public sealed record ReportsPreview(ReportsRow Report, DateTime? GeneratedAt, ReportsAssetHeadline? Assets, string ViewUrl, string? DownloadUrl);

public sealed record ReportsOverviewResponse(
    DateTime From,
    DateTime To,
    DateTime GeneratedAt,
    ReportsCards Cards,
    IReadOnlyList<ReportsActivityPoint> Activity,
    IReadOnlyList<ReportsSlice> ByModule,
    IReadOnlyList<ReportsInsight> Insights,
    IReadOnlyList<ReportsScheduleRow> Schedules,
    ReportsPreview? Preview,
    IReadOnlyList<ReportsMostViewed> MostViewed,
    ReportsDelivery Delivery,
    IReadOnlyList<ReportsActivityRow> RecentActivity);
