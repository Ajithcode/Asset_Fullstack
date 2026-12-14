using System.Text;
using A360.Security;

namespace A360.Wip.Api.Endpoints;

/// <summary>Plumbing shared by the WIP screens built on in-memory filtering.</summary>
internal static class WipEndpointHelpers
{
    public static string? ClientOf(ICurrentUserAccessor currentUser) => currentUser.GetCurrentUser()?.ClientId;

    public static string? UserOf(ICurrentUserAccessor currentUser, string? fallback = null) => currentUser.GetCurrentUser()?.UserName ?? fallback;

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    public static bool Has(string? value, string text) => value?.Contains(text, StringComparison.OrdinalIgnoreCase) == true;

    public static bool IsDescending(string? sortDir) => string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);

    public static (int Page, int PageSize) Paging(int page, int pageSize, int defaultSize = 10, int max = 200) =>
        (page < 1 ? 1 : page, pageSize is < 1 || pageSize > max ? defaultSize : pageSize);

    public static List<T> PageOf<T>(IReadOnlyList<T> rows, int page, int pageSize) => rows.Skip((page - 1) * pageSize).Take(pageSize).ToList();

    /// <summary>The defaults followed by the values in use, de-duplicated (case ignored).</summary>
    public static List<string> Merge(IEnumerable<string> defaults, IEnumerable<string?> inUse) =>
        defaults
            .Concat(inUse.OfType<string>().Where(v => v.Trim().Length > 0).Select(v => v.Trim()))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    public static IOrderedEnumerable<T> Order<T, TKey>(IEnumerable<T> rows, Func<T, TKey> key, IComparer<TKey> comparer, bool descending) =>
        descending ? rows.OrderByDescending(key, comparer) : rows.OrderBy(key, comparer);

    /// <summary>A UTF-8 CSV file (with BOM, so Excel reads it) from a header line and rows of already-escaped cells.</summary>
    public static IResult CsvFile(string fileStem, string header, IEnumerable<IEnumerable<string>> rows)
    {
        var text = new StringBuilder();
        text.AppendLine(header);

        foreach (var row in rows)
        {
            text.AppendLine(string.Join(',', row));
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text.ToString())).ToArray();
        return Results.File(bytes, "text/csv", $"{fileStem}-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    public static string Csv(string? value) => JobMasterEndpoints.Csv(value);

    public static string Num(double? value, string format = "0.##") =>
        value?.ToString(format, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;

    public static string Date(DateTime? value, string format = "yyyy-MM-dd HH:mm") =>
        value?.ToString(format, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;

    public static IResult Invalid(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    /// <summary>Resolves a period name to a [from, to) window: today, yesterday, thisWeek (Monday start), lastWeek, thisMonth, lastMonth, last7Days, last30Days, last90Days; or from/to (to inclusive of its day).</summary>
    public static (DateTime? From, DateTime? To) Window(string? period, DateTime? from, DateTime? to, DateTime now)
    {
        var today = now.Date;
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var month = new DateTime(today.Year, today.Month, 1, 0, 0, 0, DateTimeKind.Utc);

        return period?.Trim().Replace(" ", string.Empty).ToLowerInvariant() switch
        {
            "today" => (today, today.AddDays(1)),
            "yesterday" => (today.AddDays(-1), today),
            "thisweek" => (monday, monday.AddDays(7)),
            "lastweek" => (monday.AddDays(-7), monday),
            "thismonth" => (month, month.AddMonths(1)),
            "lastmonth" => (month.AddMonths(-1), month),
            "last7days" => (today.AddDays(-6), today.AddDays(1)),
            "last30days" => (today.AddDays(-29), today.AddDays(1)),
            "last90days" => (today.AddDays(-89), today.AddDays(1)),
            _ => (from, to?.Date.AddDays(1))
        };
    }

    public static bool InWindow(DateTime? value, (DateTime? From, DateTime? To) window) =>
        (window.From is null || value >= window.From) && (window.To is null || value < window.To);
}
