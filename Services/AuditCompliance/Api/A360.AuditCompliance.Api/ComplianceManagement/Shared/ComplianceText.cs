using System.Globalization;
using A360.AuditCompliance.Api.AssetAudit.Reconciliation;
using A360.AuditCompliance.Api.AssetAudit.Shared;

namespace A360.AuditCompliance.Api.ComplianceManagement.Shared;

internal static class ComplianceText
{
    public const string AllSites = "All Sites";

    /// <summary>"1.2 MB", as the screens show it.</summary>
    public static string? Size(long? bytes) => bytes switch
    {
        null => null,
        >= 1_048_576 => (bytes.Value / 1_048_576d).ToString("0.0", CultureInfo.InvariantCulture) + " MB",
        _ => Math.Max(1, (long)Math.Round(bytes.Value / 1024d)).ToString(CultureInfo.InvariantCulture) + " KB"
    };

    public static bool Has(string? search, params string?[] values) =>
        AuditText.Clean(search) is not { } text || string.Join(' ', values).Contains(text, StringComparison.OrdinalIgnoreCase);

    public static bool Is(string? wanted, string? value) => AuditText.Wanted(wanted) is not { } text || AuditText.Same(text, value);

    public static double Share(int part, int total) => total == 0 ? 0 : Math.Round(100.0 * part / total, 1);

    public static string NewId() => Guid.NewGuid().ToString("N")[..8];

    public static object Rows<TRow>(IReadOnlyList<TRow> all, int? page, int? pageSize, Func<TRow, object> show)
    {
        var (rows, current, size) = AuditText.Page(all, page, pageSize, 6);
        return new { Rows = rows.Select(show), Total = all.Count, Page = current, PageSize = size };
    }

    /// <summary>The ticked rows, or all of the filtered ones when none are ticked.</summary>
    /// <param name="codesOf">What a row can be ticked by; a record id does for codes that may hold a comma.</param>
    public static IEnumerable<TRow> Ticked<TRow>(IEnumerable<TRow> rows, string? codes, params Func<TRow, string>[] codesOf)
    {
        var wanted = AuditText.Set(codes);
        return wanted.Count == 0 ? rows : rows.Where(r => codesOf.Any(codeOf => wanted.Contains(codeOf(r))));
    }

    /// <summary>A date of an import file as yyyy-MM-dd: as written, "30 Nov 2026", or as Excel keeps dates. "01/02/2027" is refused, since it can mean two days.</summary>
    public static string? ImportDay(string? text) => ImportDate(text) is { } date ? AuditText.Day(date) : text;

    public static string? ImportMoment(string? text) => ImportDate(text) is { } date ? ComplianceClock.Minute(date) : text;

    private static DateTime? ImportDate(string? text)
    {
        string[] formats = ["yyyy-MM-dd", "yyyy-MM-dd HH:mm", "yyyy-MM-dd'T'HH:mm", "d MMM yyyy", "d MMM yyyy, hh:mm tt", "MM/dd/yyyy HH:mm:ss"];
        return DateTime.TryParseExact(AuditText.Clean(text), formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date) ? date : null;
    }

    /// <summary>Adds the rows of a file one by one; a row that can't be added is reported and doesn't stop the rest.</summary>
    public static async Task<object> ImportAsync(IFormFile? file, Func<AuditFileRow, Task> add)
    {
        if (file is null || file.Length == 0) throw AuditProblem.Invalid("File", "Choose a file");
        if (file.Length > AuditFile.MaxBytes) throw AuditProblem.Invalid("File", "The file can be at most 10 MB");
        await using var content = file.OpenReadStream();
        var (imported, failed) = (0, new List<object>());
        foreach (var row in AuditFile.Read(file.FileName, content))
        {
            try
            {
                await add(row);
                imported++;
            }
            catch (AuditProblem problem)
            {
                failed.Add(new { Row = row.Line, problem.Message });
            }
        }

        return new { Imported = imported, Failed = failed.Count, Errors = failed };
    }
}
