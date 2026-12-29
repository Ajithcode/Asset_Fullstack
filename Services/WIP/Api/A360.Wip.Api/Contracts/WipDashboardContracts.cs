using A360.Wip.Api.Endpoints;
using Microsoft.AspNetCore.Mvc;

namespace A360.Wip.Api.Contracts;

/// <summary>
/// The Organization / Site / period dropdowns of Dashboard › WIP / Operations Overview, sent as query parameters to every
/// widget endpoint. Empty or "all" means no filter. The period is the last <c>days</c> whole UTC days ending today
/// (default 30), or <c>from</c> … <c>to</c> (both days included).
/// </summary>
public sealed class WipDashboardQuery
{
    public const int DefaultDays = 30;
    public const int MaxDays = 366;

    /// <summary>Master Data organization, by id or name.</summary>
    [FromQuery(Name = "organizationId")]
    public string? OrganizationId { get; init; }

    /// <summary>A site from GET /api/wip-dashboard/filters, by id, code or name.</summary>
    [FromQuery(Name = "siteId")]
    public string? SiteId { get; init; }

    [FromQuery(Name = "days")]
    public int? Days { get; init; }

    [FromQuery(Name = "from")]
    public DateTime? From { get; init; }

    [FromQuery(Name = "to")]
    public DateTime? To { get; init; }

    public string? Organization => Value(OrganizationId);

    public string? Site => Value(SiteId);

    /// <summary>Null when valid; otherwise the errors per query parameter.</summary>
    public Dictionary<string, string[]>? Validate()
    {
        if (Days is < 1 or > MaxDays) return new() { ["days"] = [$"days must be between 1 and {MaxDays}."] };
        if (To is not null && From is null) return new() { ["from"] = ["'from' is required with 'to'."] };
        if (From is null) return null;

        var period = Period(DateTime.UtcNow);
        if (period.To <= period.From) return new() { ["to"] = ["'to' cannot be before 'from'."] };
        return period.Length.TotalDays > MaxDays ? new() { ["to"] = [$"The period cannot be longer than {MaxDays} days."] } : null;
    }

    public WipDashboardPeriod Period(DateTime now)
    {
        var tomorrow = now.Date.AddDays(1);
        if (From is not { } from) return new WipDashboardPeriod(tomorrow.AddDays(-(Days ?? DefaultDays)), tomorrow);

        return new WipDashboardPeriod(
            WipScreenSupport.Utc(from).Date,
            To is { } to ? WipScreenSupport.Utc(to).Date.AddDays(1) : tomorrow);
    }

    private static string? Value(string? value) =>
        WipScreenSupport.Clean(value) is { } text && !WipScreenSupport.Same(text, "all") ? text : null;
}

/// <summary>[From, To) in UTC; the previous period is the same length just before it.</summary>
public sealed record WipDashboardPeriod(DateTime From, DateTime To)
{
    public TimeSpan Length => To - From;

    public WipDashboardPeriod Previous => new(From - Length, From);

    public bool Contains(DateTime? at) => at >= From && at < To;
}

public sealed record WipDashboardOrganizationOption(string Id, string Name, IReadOnlyList<string> SiteIds);

public sealed record WipDashboardSiteOption(string Id, string Name, string? Code);

public sealed record WipDashboardFiltersResponse(
    IReadOnlyList<WipDashboardOrganizationOption> Organizations,
    IReadOnlyList<WipDashboardSiteOption> Sites,
    IReadOnlyList<int> Days,
    int DefaultDays);

/// <param name="Value">The headline number; null when there is no data to work it out from.</param>
/// <param name="Percent">The card's share of all jobs, e.g. Active Jobs 10 (40%).</param>
/// <param name="Change">Against the previous period of the same length; null when that has no data.</param>
/// <param name="ChangeUnit">"%" (relative change) or "pts" (percentage points, for values that are percentages).</param>
/// <param name="HigherIsBetter">False when a fall is good news (cycle time, aging), so the arrow can be coloured.</param>
public sealed record WipDashboardKpi(double? Value, string Unit, double? Percent = null, double? Change = null, string? ChangeUnit = null, bool HigherIsBetter = true);

public sealed record WipDashboardCards(
    WipDashboardKpi TotalJobs,
    WipDashboardKpi ActiveJobs,
    WipDashboardKpi CompletedJobs,
    WipDashboardKpi DelayedJobs,
    WipDashboardKpi OverallProgress,
    WipDashboardKpi OnTimeCompletion);

public sealed record WipDashboardSlice(string Name, int Count, double Percent);

public sealed record WipDashboardStatusWidget(int Total, IReadOnlyList<WipDashboardSlice> Items);

public sealed record WipDashboardOutputPoint(string Label, DateTime From, DateTime To, double Actual, double Target, double? Achievement);

/// <param name="Interval">Day, Week or Month, by the length of the period.</param>
public sealed record WipDashboardOutputWidget(string Interval, double Actual, double Target, double? Achievement, IReadOnlyList<WipDashboardOutputPoint> Points);

/// <param name="Utilization">Productive ÷ available hours × 100; null when there are no such resources.</param>
public sealed record WipDashboardUtilization(string Name, string ResourceType, int Resources, double ProductiveHours, double AvailableHours, double? Utilization);

public sealed record WipDashboardStage(string Name, int Count);

/// <param name="Status">The job's status, or "Delayed" when it is open and past its due date.</param>
public sealed record WipDashboardJob(
    string Id,
    string JobOrderNo,
    string JobName,
    string Product,
    string? Stage,
    double Progress,
    string Status,
    string Priority,
    DateTime? DueDate,
    string ScheduleHealth);

public sealed record WipDashboardQuality(string Name, double Quantity, double? Percent);

public sealed record WipDashboardQualityWidget(double? Score, double Total, IReadOnlyList<WipDashboardQuality> Items);

public sealed record WipDashboardOperationalKpis(WipDashboardKpi Throughput, WipDashboardKpi CycleTime, WipDashboardKpi WipAging, WipDashboardKpi Oee);

/// <param name="Key">delayed, on-hold, at-risk, over-utilized or re-inspection.</param>
public sealed record WipDashboardAlert(string Key, string Severity, int Count, string Message);

public sealed record WipDashboardResponse(
    DateTime From,
    DateTime To,
    DateTime GeneratedAt,
    WipDashboardCards Cards,
    WipDashboardStatusWidget WipStatus,
    WipDashboardOutputWidget ProductionOutput,
    IReadOnlyList<WipDashboardUtilization> ResourceUtilization,
    IReadOnlyList<WipDashboardStage> ProcessStages,
    IReadOnlyList<WipDashboardJob> JobProgress,
    WipDashboardQualityWidget Quality,
    WipDashboardOperationalKpis OperationalKpis,
    IReadOnlyList<WipDashboardJob> AtRiskJobs,
    IReadOnlyList<WipDashboardAlert> Alerts);
