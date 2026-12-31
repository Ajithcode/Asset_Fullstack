using System.Globalization;
using System.Text;
using System.Text.Json;
using A360.AuditCompliance.Api.AssetAudit.Shared;
using ClosedXML.Excel;

namespace A360.AuditCompliance.Api.AssetAudit.Reconciliation;

/// <summary>One line of an audit file (.csv, .xlsx or .json), by column name; case, spaces and dots don't matter.</summary>
public sealed class AuditFileRow(int line, Dictionary<string, string> values)
{
    public int Line => line;

    public bool IsEmpty => values.Values.All(v => AuditText.Clean(v) is null);

    /// <summary>The first of these columns that has a value.</summary>
    public string? this[params string[] names] => names.Select(n => AuditText.Clean(values.GetValueOrDefault(Key(n)))).FirstOrDefault(v => v is not null);

    public static string Key(string name) => string.Concat(name.Where(char.IsLetterOrDigit)).ToLowerInvariant();
}

public static class AuditFile
{
    public const int MaxRows = 5000;
    public const long MaxBytes = 10 * 1024 * 1024;

    public static List<AuditFileRow> Read(string fileName, Stream content)
    {
        List<AuditFileRow> rows;
        try
        {
            rows = Path.GetExtension(fileName).ToLowerInvariant() switch
            {
                ".csv" => Table(Csv(new StreamReader(content, Encoding.UTF8, true).ReadToEnd())),
                ".xlsx" => Excel(content),
                ".json" => Json(content),
                ".xls" => throw AuditProblem.Invalid("File", "Old Excel files (.xls) can't be read. Save it as .xlsx and import it again."),
                _ => throw AuditProblem.Invalid("File", "Choose a .csv, .xlsx or .json file")
            };
        }
        catch (Exception exception) when (exception is not AuditProblem)
        {
            throw AuditProblem.Invalid("File", "The file can't be read. Check that it isn't damaged or password protected.");
        }

        rows.RemoveAll(r => r.IsEmpty);
        if (rows.Count == 0) throw AuditProblem.Invalid("File", "The file has no rows");
        if (rows.Count > MaxRows) throw AuditProblem.Invalid("File", $"The file has {rows.Count} rows; at most {MaxRows} can be imported at a time");
        return rows;
    }

    private static List<AuditFileRow> Table(List<(int Line, List<string> Cells)> lines)
    {
        if (lines.Count == 0) return [];
        var headers = lines[0].Cells.Select(AuditFileRow.Key).ToList();
        return [.. lines.Skip(1).Select(l =>
        {
            var values = new Dictionary<string, string>();
            for (var i = 0; i < Math.Min(headers.Count, l.Cells.Count); i++) values.TryAdd(headers[i], l.Cells[i]);
            return new AuditFileRow(l.Line, values);
        })];
    }

    private static List<AuditFileRow> Excel(Stream content)
    {
        using var book = new XLWorkbook(content);
        var used = book.Worksheets.First().RangeUsed();
        if (used is null) return [];
        if (used.RowCount() > MaxRows + 1) throw AuditProblem.Invalid("File", $"The file has more than {MaxRows} rows");
        return Table([.. used.Rows().Select(r => (r.WorksheetRow().RowNumber(), r.Cells().Select(c => c.Value.ToString(CultureInfo.InvariantCulture)).ToList()))]);
    }

    private static List<AuditFileRow> Json(Stream content)
    {
        using var document = JsonDocument.Parse(content);
        if (document.RootElement.ValueKind != JsonValueKind.Array) throw AuditProblem.Invalid("File", "The JSON file must be a list of rows");
        return [.. document.RootElement.EnumerateArray().Select((item, i) =>
        {
            var values = new Dictionary<string, string>();
            foreach (var field in item.EnumerateObject()) if (field.Value.ValueKind != JsonValueKind.Null) values.TryAdd(AuditFileRow.Key(field.Name), field.Value.ToString());
            return new AuditFileRow(i + 1, values);
        })];
    }

    /// <summary>Fields may be quoted, with "" for a quote and line breaks inside.</summary>
    private static List<(int, List<string>)> Csv(string text)
    {
        var (lines, cells, cell) = (new List<(int, List<string>)>(), new List<string>(), new StringBuilder());
        var (quoted, line, startLine) = (false, 1, 1);
        void EndLine()
        {
            cells.Add(cell.ToString());
            cell.Clear();
            lines.Add((startLine, cells));
            cells = [];
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\n') line++;
            if (quoted)
            {
                if (c != '"') cell.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') cell.Append(text[i++]);
                else quoted = false;
            }
            else if (c == '"' && cell.Length == 0) quoted = true;
            else if (c == ',')
            {
                cells.Add(cell.ToString());
                cell.Clear();
            }
            else if (c == '\n')
            {
                EndLine();
                startLine = line;
            }
            else if (c != '\r') cell.Append(c);
        }

        if (cell.Length > 0 || cells.Count > 0) EndLine();
        return lines;
    }
}
