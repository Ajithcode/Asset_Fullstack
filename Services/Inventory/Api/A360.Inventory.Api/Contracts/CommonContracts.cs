using System.Text.RegularExpressions;

namespace A360.Inventory.Api.Contracts;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, long Total, int Page, int PageSize)
{
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(Total / (double)PageSize);
}

public sealed record Option(string Value, string Label);

public static class Paging
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 200;

    public static (int Page, int PageSize, int Skip) Of(int? page, int? pageSize)
    {
        var p = page is > 0 ? page.Value : 1;
        var size = pageSize is > 0 ? Math.Min(pageSize.Value, MaxPageSize) : DefaultPageSize;
        return (p, size, (p - 1) * size);
    }

    public static PagedResult<T> Slice<T>(IReadOnlyList<T> rows, int? page, int? pageSize)
    {
        var (p, size, skip) = Of(page, pageSize);
        return new PagedResult<T>(rows.Skip(skip).Take(size).ToList(), rows.Count, p, size);
    }
}

public static class Text
{
    public static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>Case-insensitive "contains" pattern for a search box, with the user's text escaped.</summary>
    public static Regex? Search(string? text) =>
        Clean(text) is { } q ? new Regex(Regex.Escape(q), RegexOptions.IgnoreCase) : null;

    public static bool Matches(Regex? search, params string?[] values) =>
        search is null || values.Any(v => v is not null && search.IsMatch(v));

    public static bool Is(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    public static Dictionary<string, string[]> Errors() => new();

    public static void Require(this Dictionary<string, string[]> errors, string field, string? value, int max = 200)
    {
        if (string.IsNullOrWhiteSpace(value)) errors[field] = [$"{field} is required."];
        else if (value.Trim().Length > max) errors[field] = [$"{field} must be at most {max} characters."];
    }

    public static void NotNegative(this Dictionary<string, string[]> errors, string field, double? value)
    {
        if (value is < 0) errors[field] = [$"{field} cannot be negative."];
    }
}
