using System.Globalization;
using System.Text;

namespace A360.MovementCustody.Api.Board;

/// <summary>Builds the CSV files of the board Export buttons.</summary>
internal static class CsvFile
{
    public static IResult Result(string fileName, IEnumerable<string> header, IEnumerable<IEnumerable<string?>> rows)
    {
        var csv = new StringBuilder();
        csv.AppendLine(string.Join(",", header.Select(Cell)));

        foreach (var row in rows)
        {
            csv.AppendLine(string.Join(",", row.Select(Cell)));
        }

        // BOM so Excel opens the file as UTF-8 (the location separator is not ASCII).
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
        return Results.File(bytes, "text/csv", fileName);
    }

    public static string? Date(DateTime? value) => value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string? DateTime(DateTime? value) => value?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Quotes a value when needed; a leading = + - @ is prefixed with ' so spreadsheets do not run it as a formula.</summary>
    private static string Cell(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if ("=+-@".Contains(value[0]))
        {
            value = "'" + value;
        }

        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }
}
