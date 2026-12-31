using System.Globalization;
using System.Text;

namespace A360.AuditCompliance.Api.AssetAudit.Shared;

internal static class AuditText
{
    public const int MaxText = 500;
    public const int MaxNotes = 2000;

    /// <summary>Trimmed; null for blank and for the dashes the screens show for "nothing".</summary>
    public static string? Clean(string? text) => text?.Trim() is { Length: > 0 } value && value is not ("–" or "-" or "—") ? value : null;

    public static bool Same(string? a, string? b) => string.Equals(Clean(a), Clean(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>The option spelled as listed, or null when it isn't one.</summary>
    public static string? Option(IEnumerable<string> options, string? value) => options.FirstOrDefault(o => Same(o, value));

    /// <summary>A filter's value; null for blank and "All".</summary>
    public static string? Wanted(string? value) => Clean(value) is { } text && !text.Equals("All", StringComparison.OrdinalIgnoreCase) ? text : null;

    public static DateTime? Date(string? text, string field, Dictionary<string, string[]> errors)
    {
        if (Clean(text) is not { } value) return null;
        if (DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date)
            && date.Year is >= 2000 and <= 2200) return date;
        errors[field] = ["Give a date as yyyy-MM-dd"];
        return null;
    }

    public static string Day(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Count(int n, string one, string? many = null) => $"{n} {(n == 1 ? one : many ?? one + "s")}";

    public static HashSet<string> Set(string? commaSeparated) =>
        (commaSeparated ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static (IReadOnlyList<T> Rows, int Page, int Size) Page<T>(IReadOnlyList<T> rows, int? page, int? pageSize, int defaultSize)
    {
        var size = Math.Clamp(pageSize ?? defaultSize, 1, 5000);
        var current = Math.Clamp(page ?? 1, 1, Math.Max(1, (rows.Count + size - 1) / size));
        return ([.. rows.Skip((current - 1) * size).Take(size)], current, size);
    }

    /// <summary>A CSV download Excel opens as UTF-8; text that a spreadsheet would run as a formula is made plain.</summary>
    public static IResult Csv(string name, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<object?>> rows)
    {
        var text = new StringBuilder().AppendJoin(',', headers.Select(Cell)).Append("\r\n");
        foreach (var row in rows) text.AppendJoin(',', row.Select(Cell)).Append("\r\n");
        return Results.File([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())], "text/csv; charset=utf-8", name + ".csv");
    }

    private static string Cell(object? value)
    {
        var text = value switch
        {
            null => "",
            DateTime date when date.TimeOfDay == TimeSpan.Zero => Day(date),
            DateTime date => date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? ""
        };
        if (value is string && text.Length > 1 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r') text = "'" + text;
        return text.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
    }
}
