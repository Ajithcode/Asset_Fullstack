using System.Globalization;
using System.Text;
using A360.Financial.Api.Ledger;
using A360.Financial.Api.Registers;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace A360.Financial.Api.Reports;

/// <summary>A title, a few "label: value" lines and one table. Cells are string, decimal, DateTime or null.</summary>
public sealed record ReportTable(string Title, IReadOnlyList<(string Label, string Value)> Details, IReadOnlyList<Field> Columns, IReadOnlyList<IReadOnlyList<object?>> Rows);

public sealed record ReportFile(string FileName, string ContentType, byte[] Content);

/// <summary>Writes a <see cref="ReportTable"/> as PDF, Excel or CSV.</summary>
public static class ReportFiles
{
    public static readonly string[] Formats = ["PDF", "XLSX", "CSV"];

    /// <summary>A PDF this long is already hard to read; Excel and CSV have every row.</summary>
    private const int MaxPdfRows = 3000;

    public static ReportTable Table(FinancialLedger ledger, string title, string slug, IReadOnlyCollection<string>? columns, string scope)
    {
        List<(string, string)> details = [("Period", ledger.Period.Label), ("Currency", ledger.Rates.Currency), ("Sites", scope), ("Generated", $"{ledger.Now:yyyy-MM-dd HH:mm} UTC")];
        if (RegisterCatalog.Find(slug) is not { } definition)
        {
            var totals = LedgerSummaries.Totals(ledger);
            (string, decimal?)[] figures =
            [
                ("Total Cost of Ownership", totals.Tco), ("Acquisition (Capex)", totals.Capex), ("Total Opex", totals.Opex), ("Other Maintenance", totals.Maintenance),
                ("Spare Parts", totals.Parts), ("Labor", totals.Labor), ("Energy", totals.Energy), ("Downtime", totals.Downtime)
            ];
            Notes(ledger, details);
            return new ReportTable(title, details, [new("item", "Item"), new("value", "Amount", FieldType.Money)], figures.Select(f => (IReadOnlyList<object?>)[f.Item1, f.Item2]).ToList());
        }

        var fields = definition.Fields.Where(f => columns is not { Count: > 0 } || columns.Contains(f.Key, StringComparer.OrdinalIgnoreCase)).ToList();
        var rows = ledger.InPeriod(slug);
        if (definition.DateField is null && slug is RegisterCatalog.AccumulatedDepreciation or RegisterCatalog.NetBookValue) details[0] = ("As of", $"{ledger.AsOf:yyyy-MM-dd}");
        details.Add(("Records", rows.Count.ToString(CultureInfo.InvariantCulture)));
        Notes(ledger, details);
        return new ReportTable(title, details, fields, rows.Select(r => (IReadOnlyList<object?>)fields.Select(f => r[f.Key]).ToList()).ToList());
    }

    private static void Notes(FinancialLedger ledger, List<(string, string)> details)
    {
        if (ledger.Rates.Unconverted is { Count: > 0 } missing) details.Add(("Left out (no exchange rate)", string.Join(", ", missing.Select(m => $"{m.Count} amounts in {m.Currency}"))));
    }

    public static ReportFile Build(ReportTable table, string format, string baseName) => format switch
    {
        "PDF" => new($"{baseName}.pdf", "application/pdf", Pdf(table)),
        "CSV" => new($"{baseName}.csv", "text/csv", Csv(table)),
        _ => new($"{baseName}.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", Xlsx(table))
    };

    public static string FileName(string name, DateTime at) =>
        $"{string.Join('-', new string(name.Select(c => char.IsAsciiLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries))}-{at:yyyyMMdd-HHmm}";

    private static string Text(Field column, object? value, bool grouped) => value switch
    {
        null => string.Empty,
        decimal number => grouped && column.Key is not "year" ? number.ToString("#,##0.##", CultureInfo.InvariantCulture) : number.ToString("0.####", CultureInfo.InvariantCulture),
        DateTime date => date.ToString(column.Type == FieldType.DateTime ? "yyyy-MM-dd HH:mm" : "yyyy-MM-dd", CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty
    };

    private static byte[] Csv(ReportTable table)
    {
        var csv = new StringBuilder().AppendLine(string.Join(",", table.Columns.Select(c => Cell(c.Label, false))));
        foreach (var row in table.Rows) csv.AppendLine(string.Join(",", row.Select((value, i) => Cell(Text(table.Columns[i], value, false), value is string))));
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv.ToString())];

        // Text someone typed must not run as a formula when the file is opened in Excel.
        static string Cell(string value, bool typed)
        {
            if (typed && value.Length > 0 && "=+-@\t\r".Contains(value[0])) value = "'" + value;
            return value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
        }
    }

    private static byte[] Xlsx(ReportTable table)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Report");
        sheet.Cell(1, 1).SetValue(table.Title).Style.Font.SetBold().Font.SetFontSize(14);
        var line = 2;
        foreach (var (label, value) in table.Details)
        {
            sheet.Cell(line, 1).SetValue(label).Style.Font.SetBold();
            sheet.Cell(line++, 2).SetValue(value);
        }

        var header = ++line;
        for (var i = 0; i < table.Columns.Count; i++) sheet.Cell(header, i + 1).SetValue(table.Columns[i].Label);
        sheet.Range(header, 1, header, Math.Max(1, table.Columns.Count)).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#E9E5FF"));
        foreach (var row in table.Rows)
        {
            line++;
            for (var i = 0; i < row.Count; i++)
            {
                var cell = sheet.Cell(line, i + 1);
                switch (row[i])
                {
                    case decimal number:
                        cell.SetValue(number).Style.NumberFormat.SetFormat(table.Columns[i].Key == "year" ? "0" : "#,##0.##");
                        break;
                    case DateTime date:
                        cell.SetValue(date).Style.DateFormat.SetFormat(table.Columns[i].Type == FieldType.DateTime ? "yyyy-mm-dd hh:mm" : "yyyy-mm-dd");
                        break;
                    case { } text:
                        cell.SetValue(text.ToString());
                        break;
                }
            }
        }

        sheet.Columns().AdjustToContents(header, Math.Min(line, header + 200));
        sheet.SheetView.FreezeRows(header);
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static byte[] Pdf(ReportTable table) => Document.Create(container => container.Page(page =>
    {
        page.Size(table.Columns.Count > 6 ? PageSizes.A4.Landscape() : PageSizes.A4);
        page.Margin(24);
        page.DefaultTextStyle(style => style.FontSize(table.Columns.Count > 10 ? 6 : 8));
        page.Header().PaddingBottom(6).Column(column =>
        {
            column.Item().Text(table.Title).FontSize(14).Bold();
            foreach (var (label, value) in table.Details)
            {
                column.Item().Text(text =>
                {
                    text.Span($"{label}: ").SemiBold();
                    text.Span(value);
                });
            }

            if (table.Rows.Count > MaxPdfRows) column.Item().Text($"The first {MaxPdfRows} of {table.Rows.Count} records; Excel and CSV have them all.").Italic();
        });
        page.Content().Table(grid =>
        {
            grid.ColumnsDefinition(columns =>
            {
                foreach (var column in table.Columns) columns.RelativeColumn(column.Type == FieldType.Text ? 1.4f : 1);
            });
            grid.Header(header =>
            {
                foreach (var column in table.Columns) header.Cell().Background("#E9E5FF").Padding(3).Text(column.Label).SemiBold();
            });
            foreach (var row in table.Rows.Take(MaxPdfRows))
            {
                for (var i = 0; i < row.Count; i++)
                {
                    var cell = grid.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3);
                    (row[i] is decimal ? cell.AlignRight() : cell).Text(Text(table.Columns[i], row[i], true));
                }
            }
        });
        page.Footer().AlignRight().Text(text =>
        {
            text.Span("Page ");
            text.CurrentPageNumber();
            text.Span(" of ");
            text.TotalPages();
        });
    })).GeneratePdf();
}
