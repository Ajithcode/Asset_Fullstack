using System.Globalization;
using A360.ReportAnalytics.Api.Contracts;
using A360.ReportAnalytics.Domain.Entities;
using A360.ReportAnalytics.Repository.Repositories;

namespace A360.ReportAnalytics.Api.Analytics;

/// <summary>
/// Rows of an Asset Movement standard report: one row per zone visit (ZoneVisit, written by the fast resolver) of a mapped asset
/// (zone, deciding device, zone in, zone out or Current, time spent, from zone), grouped by the zone-in date in the report's time zone.
/// </summary>
public static class AssetMovementReport
{
    private const int MaxRecords = 200_000;

    public sealed record Result(AssetMovementReportResponse? Data, Dictionary<string, string[]>? Errors);

    /// <summary>
    /// Uses the report's saved period unless the request names dates or times. Requested periods run from
    /// startDate + startTime (default 00:00) to endDate + endTime (default end of day), both inclusive; date sets both days,
    /// and a time without its date applies to the other date, or to today.
    /// </summary>
    public static async Task<Result> BuildAsync(
        StandardReport report,
        AssetMovementReportRequest request,
        IAssetMovementReportRepository repository,
        string? tenantId,
        string? clientId,
        CancellationToken cancellationToken)
    {
        var timeZoneId = string.IsNullOrWhiteSpace(request.TimeZone) ? report.TimeZone : request.TimeZone.Trim();
        if (!ReportPeriods.TryGetTimeZone(timeZoneId, out var timeZone))
        {
            return Problem("TimeZone", $"Unknown time zone '{timeZoneId}'");
        }

        var (fromUtc, toUtcExclusive) = request.NamesPeriod
            ? RequestedPeriod(request, timeZone)
            : SavedPeriod(report);

        if (fromUtc is not null && toUtcExclusive is not null && fromUtc >= toUtcExclusive)
        {
            return Problem("EndDate", "The end of the period must be after its start");
        }

        var result = await repository.GetAsync(
            new AssetMovementQuery(
                fromUtc,
                toUtcExclusive,
                tenantId,
                clientId,
                request.AssetId,
                request.Category,
                request.SubCategory,
                MaxRecords),
            cancellationToken);

        DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), timeZone);

        var dates = result.Visits
            .Select(visit =>
            {
                var spent = TimeSpan.FromSeconds(visit.DurationSeconds);
                var zoneIn = Local(visit.ZoneInUtc);
                return (Day: zoneIn.Date, Row: new AssetMovementRow(
                    visit.AssetId,
                    visit.AssetName,
                    visit.Category,
                    visit.SubCategory,
                    visit.TagId,
                    visit.ZoneName,
                    visit.DeviceId ?? string.Empty,
                    visit.DeviceName,
                    visit.DeviceType,
                    DateTime.SpecifyKind(visit.ZoneInUtc, DateTimeKind.Utc),
                    visit.ZoneOutUtc is { } outUtc ? DateTime.SpecifyKind(outUtc, DateTimeKind.Utc) : null,
                    zoneIn.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    visit.ZoneOutUtc is { } outAt ? Local(outAt).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : "Current",
                    (long)spent.TotalSeconds,
                    Duration(spent),
                    visit.ZoneOutUtc is null,
                    visit.FromZone));
            })
            .GroupBy(item => item.Day)
            .OrderBy(day => day.Key)
            .Select(day =>
            {
                var rows = day.Select(item => item.Row).ToList();
                return new AssetMovementDateGroup(day.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), rows.Count, rows);
            })
            .ToList();

        return new Result(
            new AssetMovementReportResponse(fromUtc, toUtcExclusive, timeZoneId, result.Visits.Count, result.Truncated, dates, result.Note),
            null);
    }

    /// <summary>HH:mm:ss, with hours past 24 kept as hours (26:05:00).</summary>
    public static string Duration(TimeSpan value) =>
        $"{(int)value.TotalHours:00}:{value.Minutes:00}:{value.Seconds:00}";

    private static (DateTime? From, DateTime? ToExclusive) RequestedPeriod(AssetMovementReportRequest request, TimeZoneInfo timeZone)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, timeZone));
        var requestStart = request.StartDate ?? request.Date;
        var requestEnd = request.EndDate ?? request.Date;
        var startDate = requestStart ?? (request.StartTime is null ? null : requestEnd ?? today);
        var endDate = requestEnd ?? (request.EndTime is null ? null : requestStart ?? today);

        DateTime? from = startDate is null
            ? null
            : ToUtc(startDate.Value.ToDateTime(request.StartTime ?? TimeOnly.MinValue), timeZone);

        DateTime? toExclusive = endDate is null
            ? null
            : request.EndTime is { } endTime
                ? ThroughEndOf(ToUtc(endDate.Value.ToDateTime(endTime), timeZone))
                : ToUtc(endDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue), timeZone);

        return (from, toExclusive);
    }

    /// <summary>The saved period is stored in UTC; whole-day periods end on the last millisecond of the day.</summary>
    private static (DateTime? From, DateTime? ToExclusive) SavedPeriod(StandardReport report)
    {
        DateTime? from = report.ReportPeriodFrom is null ? null : DateTime.SpecifyKind(report.ReportPeriodFrom.Value, DateTimeKind.Utc);
        DateTime? to = report.ReportPeriodTo is null ? null : DateTime.SpecifyKind(report.ReportPeriodTo.Value, DateTimeKind.Utc);
        return (from, to is null ? null : report.IncludeTime ? ThroughEndOf(to.Value) : to.Value.AddMilliseconds(1));
    }

    // An end time is inclusive: 18:00 covers up to 18:00:59.999, 18:00:30 up to 18:00:30.999.
    private static DateTime ThroughEndOf(DateTime value) =>
        value.Millisecond != 0 ? value.AddMilliseconds(1)
        : value.Second == 0 ? value.AddMinutes(1)
        : value.AddSeconds(1);

    private static DateTime ToUtc(DateTime local, TimeZoneInfo timeZone) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), timeZone);

    private static Result Problem(string field, string message) =>
        new(null, new Dictionary<string, string[]> { [field] = [message] });
}
