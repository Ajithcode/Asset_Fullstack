using System.Globalization;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;

namespace A360.SharedPlatform.Api.ReportingEngine.ExportApi;

/// <summary>Report rows as CSV (UTF-8, Excel-safe), Excel (.xlsx) or JSON files. Dates are written in the report's time zone.</summary>
public static class ReportFileWriter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    public static (byte[] Content, string ContentType, string Extension) Write(ReportResult result, string format, string reportName) => format switch
    {
        ExportFormats.Xlsx => (Xlsx(result, reportName), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "xlsx"),
        ExportFormats.Json => (JsonFile(result), "application/json", "json"),
        _ => (Csv(result), "text/csv; charset=utf-8", "csv")
    };

    public static string FileName(string code, string extension, DateTime nowUtc)
    {
        var safe = new string(code.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
        return $"{safe}-{nowUtc:yyyyMMdd-HHmm}.{extension}";
    }

    public static byte[] Csv(ReportResult result)
    {
        var zone = ReportText.Zone(result.TimeZone).Zone;
        var text = new StringBuilder();
        text.AppendLine(string.Join(',', result.Columns.Select(c => Quote(Guard(c.Label)))));
        foreach (var row in result.Rows)
        {
            text.AppendLine(string.Join(',', result.Columns.Select(c => Quote(Guard(Format(row.GetValueOrDefault(c.Key), zone))))));
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())];
    }

    public static byte[] Xlsx(ReportResult result, string reportName, ReportDocument? extras = null)
    {
        var zone = ReportText.Zone(result.TimeZone).Zone;
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(SheetName(reportName));
        for (var c = 0; c < result.Columns.Count; c++)
        {
            sheet.Cell(1, c + 1).Value = result.Columns[c].Label;
        }

        sheet.Row(1).Style.Font.Bold = true;
        for (var r = 0; r < result.Rows.Count; r++)
        {
            for (var c = 0; c < result.Columns.Count; c++)
            {
                var cell = sheet.Cell(r + 2, c + 1);
                switch (result.Rows[r].GetValueOrDefault(result.Columns[c].Key))
                {
                    case null:
                        break;
                    case DateTime date:
                        cell.Value = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(date, DateTimeKind.Utc), zone);
                        cell.Style.DateFormat.Format = "yyyy-mm-dd hh:mm";
                        break;
                    case bool flag:
                        cell.Value = flag;
                        break;
                    case int or long or double or decimal:
                        cell.Value = Convert.ToDouble(result.Rows[r][result.Columns[c].Key], CultureInfo.InvariantCulture);
                        break;
                    case var other:
                        cell.Value = Format(other, zone); // text, never a formula
                        break;
                }
            }
        }

        sheet.SheetView.FreezeRows(1);
        if (result.Rows.Count > 0) sheet.Range(1, 1, result.Rows.Count + 1, Math.Max(1, result.Columns.Count)).SetAutoFilter();
        sheet.Columns(1, Math.Max(1, result.Columns.Count)).AdjustToContents(1, Math.Min(result.Rows.Count + 1, 200), 8, 60);

        if (extras is not null && (extras.Summary.Count > 0 || extras.Chart.Count > 0))
        {
            var summary = workbook.Worksheets.Add("Summary");
            var row = 1;
            summary.Cell(row++, 1).Value = extras.Title;
            summary.Cell(1, 1).Style.Font.Bold = true;
            summary.Cell(1, 1).Style.Font.FontSize = 14;
            foreach (var (label, value) in extras.Summary)
            {
                summary.Cell(row, 1).Value = label;
                summary.Cell(row++, 2).Value = Guard(value);
            }

            if (extras.Chart.Count > 0)
            {
                row++;
                summary.Cell(row, 1).Value = extras.ChartTitle ?? "Chart";
                summary.Cell(row++, 1).Style.Font.Bold = true;
                var first = row;
                foreach (var bar in extras.Chart)
                {
                    summary.Cell(row, 1).Value = Guard(bar.Label);
                    summary.Cell(row++, 2).Value = bar.Value;
                }

                summary.Range(first, 2, row - 1, 2).AddConditionalFormat().DataBar(XLColor.FromHtml("#4318FF")).LowestValue().HighestValue();
            }

            summary.Column(1).Style.Font.Bold = true;
            summary.Columns(1, 2).AdjustToContents(8, 60);
        }

        var about = workbook.Worksheets.Add("About");
        var lines = new List<(string, string)>
        {
            ("Report", $"{result.Report.Code} {result.Report.Name}"), ("Data", result.Report.SourceName),
            ("Generated", TimeZoneInfo.ConvertTimeFromUtc(result.GeneratedAt, zone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + $" ({result.TimeZone})"),
            ("Rows", result.Rows.Count.ToString(CultureInfo.InvariantCulture) + (result.LimitReached ? " (row limit reached)" : ""))
        };
        lines.AddRange(result.Parameters.Select(p => ($"Parameter {p.Key}", p.Value)));
        for (var i = 0; i < lines.Count; i++)
        {
            about.Cell(i + 1, 1).Value = lines[i].Item1;
            about.Cell(i + 1, 2).Value = lines[i].Item2;
        }

        about.Column(1).Style.Font.Bold = true;
        about.Columns(1, 2).AdjustToContents();
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    public static byte[] JsonFile(ReportResult result) =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            result.Report, result.Columns, result.Rows, RowCount = result.Rows.Count, result.LimitReached, result.Parameters, result.TimeZone, result.GeneratedAt
        }, Json);

    /// <summary>A cell value as text: dates in the report's zone, lists joined by "; ".</summary>
    public static string Format(object? value, TimeZoneInfo zone) => value switch
    {
        null => "",
        DateTime date => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(date, DateTimeKind.Utc), zone).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        bool flag => flag ? "true" : "false",
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
        IEnumerable<object?> list => string.Join("; ", list.Select(v => Format(v, zone))),
        _ => value.ToString() ?? ""
    };

    /// <summary>Spreadsheet programs run cells starting with = + - @ as formulas: such text is prefixed with an apostrophe.</summary>
    public static string Guard(string value) =>
        value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' && !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _)
            ? "'" + value
            : value;

    private static string Quote(string value) =>
        value.IndexOfAny([',', '"', '\n', '\r']) >= 0 || value != value.Trim() ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;

    private static string SheetName(string name)
    {
        var clean = new string(name.Where(c => !"[]:*?/\\".Contains(c)).ToArray()).Trim();
        return clean.Length == 0 ? "Report" : clean.Length > 31 ? clean[..31] : clean;
    }
}
