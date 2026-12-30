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

/// <summary>Part of a register: these rows only, one year of the replacement plan, or totals per value of a column.</summary>
public sealed record ReportSelection(IReadOnlyList<string>? Keys = null, string? GroupBy = null, int? Year = null);

public sealed record ReportFile(string FileName, string ContentType, byte[] Content);

/// <summary>Writes a <see cref="ReportTable"/> as PDF, Excel or CSV.</summary>
public static class ReportFiles
{
    public static readonly string[] Formats = ["PDF", "XLSX", "CSV"];

    /// <summary>A PDF this long is already hard to read; Excel and CSV have every row.</summary>
    private const int MaxPdfRows = 3000;

    public static ReportTable Table(FinancialLedger ledger, string title, string slug, IReadOnlyCollection<string>? columns, string scope, ReportSelection? selection = null)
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
        var rows = selection?.Year is { } year && slug == RegisterCatalog.ReplacementPlanning ? LedgerSummaries.DueIn(ledger.Rows(slug), year) : ledger.InPeriod(slug);
        if (selection?.Keys is { } keys)
        {
            // Exactly the rows on the screen, in its order; one deleted meanwhile is left out.
            var known = rows.ToDictionary(r => r.Key, StringComparer.OrdinalIgnoreCase);
            rows = keys.Where(k => k is not null).Distinct(StringComparer.OrdinalIgnoreCase).Select(k => known.GetValueOrDefault(k)).OfType<FinancialRow>().ToList();
        }

        if (definition.DateField is null && slug is RegisterCatalog.AccumulatedDepreciation or RegisterCatalog.NetBookValue) details[0] = ("As of", $"{ledger.AsOf:yyyy-MM-dd}");
        details.Add(("Records", rows.Count.ToString(CultureInfo.InvariantCulture)));
        Notes(ledger, details);
        if (selection?.GroupBy is { } by && definition.Find(by) is { } group) return Grouped(title, details, definition, group, rows);
        return new ReportTable(title, details, fields, rows.Select(r => (IReadOnlyList<object?>)fields.Select(f => r[f.Key]).ToList()).ToList());
    }

    /// <summary>Amounts that can be added up: not the price of one hour or piece.</summary>
    public static List<Field> Amounts(RegisterDefinition definition) =>
        definition.Fields.Where(f => f.Type == FieldType.Money && f.Key is not ("unitCost" or "laborRate" or "costPerHour")).ToList();

    private static ReportTable Grouped(string title, IReadOnlyList<(string, string)> details, RegisterDefinition definition, Field by, IReadOnlyList<FinancialRow> rows)
    {
        var amounts = Amounts(definition);
        decimal? Total(IEnumerable<FinancialRow> of, Field field) => FinancialLedger.SumOrNull(of.Select(r => r.Number(field.Key)));
        var first = amounts.FirstOrDefault();
        var whole = first is null ? rows.Count : Total(rows, first);
        var groups = rows.GroupBy(r => r.Text(by.Key) ?? "-", StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Key, Count: g.Count(), Totals: amounts.Select(a => Total(g, a)).ToList()))
            .OrderByDescending(g => first is null ? g.Count : g.Totals[0] ?? 0).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);
        return new ReportTable(title, details, [by, new("records", "Records", FieldType.Int), .. amounts, new("share", "% of Total", FieldType.Percent)],
            groups.Select(g => (IReadOnlyList<object?>)[g.Key, (decimal)g.Count, .. g.Totals.Cast<object?>(), FinancialLedger.Percent(first is null ? g.Count : g.Totals[0], whole)]).ToList());
    }

    /// <summary>The headings and first rows as text.</summary>
    public static (List<string> Columns, List<List<string>> Rows) Preview(ReportTable table, int rows = 10) =>
        (table.Columns.Select(c => c.Label).ToList(), table.Rows.Take(rows).Select(r => r.Select((value, i) => Text(table.Columns[i], value, true)).ToList()).ToList());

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
