using System.Globalization;
using Microsoft.AspNetCore.Mvc;

namespace A360.Dashboard.Api.Contracts;

/// <summary>
/// The Organization / Site / period dropdowns of the Executive, Maintenance, Inspection and Compliance Overview dashboards. Empty or "all" means no filter. The period is the
/// last <c>days</c> whole UTC days ending today (default 30), or <c>from</c> … <c>to</c> (both days included).
/// </summary>
public sealed class DashboardFilterQuery
{
    public const int DefaultDays = 30;
    public const int MaxDays = 366;

    /// <summary>Master Data organization, by id or name.</summary>
    [FromQuery(Name = "organizationId")]
    public string? OrganizationId { get; init; }

    /// <summary>A site from the dashboard's /filters, by id, code or name.</summary>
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
        if (From.Value.Year < 2000 || To?.Year is < 2000 or > 2100) return new() { ["from"] = ["The period must be between the years 2000 and 2100."] };

        var period = Period(DateTime.UtcNow);
        if (period.To <= period.From) return new() { ["to"] = ["'to' cannot be before 'from', and 'from' cannot be in the future."] };
        return period.Days > MaxDays ? new() { ["to"] = [$"The period cannot be longer than {MaxDays} days."] } : null;
    }

    public DashboardPeriod Period(DateTime now)
    {
        var tomorrow = now.Date.AddDays(1);
        if (From is not { } from) return new DashboardPeriod(tomorrow.AddDays(-(Days ?? DefaultDays)), tomorrow);

        return new DashboardPeriod(Day(from), To is { } to ? Day(to).AddDays(1) : tomorrow);
    }

    private static DateTime Day(DateTime value) =>
        DateTime.SpecifyKind((value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : value).Date, DateTimeKind.Utc);

    private static string? Value(string? value) =>
        value?.Trim() is { Length: > 0 } text && !text.Equals("all", StringComparison.OrdinalIgnoreCase) ? text : null;
}

/// <summary>[From, To) in UTC, whole days; the previous period is the same length just before it.</summary>
public sealed record DashboardPeriod(DateTime From, DateTime To)
{
    public int Days => (int)(To - From).TotalDays;

    public DashboardPeriod Previous => new(From - (To - From), From);

    public bool Contains(DateTime? at) => at >= From && at < To;

    /// <summary>The points of a trend: one per day up to 14 days, else about ten equal intervals, each labelled with its last day.</summary>
    public List<(string Label, DateTime From, DateTime To)> Intervals()
    {
        var step = Days <= 14 ? 1 : (int)Math.Ceiling(Days / 10d);
        var intervals = new List<(string, DateTime, DateTime)>();

        // Counted back from the end, so the last interval is always complete.
        for (var to = To; to > From; to = to.AddDays(-step))
        {
            intervals.Add((to.AddDays(-1).ToString("d MMM", CultureInfo.InvariantCulture), to.AddDays(-step) > From ? to.AddDays(-step) : From, to));
        }

        intervals.Reverse();
        return intervals;
    }
}

public sealed record DashboardOrganizationOption(string Id, string Name, IReadOnlyList<string> SiteIds);

public sealed record DashboardSiteOption(string Id, string Name, string? Code);

public sealed record DashboardFiltersResponse(
    IReadOnlyList<DashboardOrganizationOption> Organizations,
    IReadOnlyList<DashboardSiteOption> Sites,
    IReadOnlyList<int> Days,
    int DefaultDays);

/// <summary>One page of a "View All" list.</summary>
public sealed record DashboardPage<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);
