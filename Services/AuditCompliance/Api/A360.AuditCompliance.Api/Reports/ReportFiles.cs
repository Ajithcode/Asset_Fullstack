using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Domain.AssetAudit;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;

namespace A360.AuditCompliance.Api.Reports;

/// <param name="Rows">Cells as text; null for what isn't known.</param>
/// <param name="Numbers">The columns that hold numbers.</param>
/// <param name="Total">How many rows there were, when that is more than are kept.</param>
public sealed record ReportTable(List<string> Columns, List<List<string?>> Rows, List<int> Numbers, int Total);

/// <summary>Builds the table of a report and writes it as PDF, Excel or CSV.</summary>
public static class ReportFiles
{
    public const int MaxRows = 20_000;

    /// <summary>A longer PDF can't be read any more; Excel and CSV have every row.</summary>
    private const int MaxPdfRows = 2000;

    /// <summary>Summary counts per category and kind, Detail lists everything, Alert only what isn't in order (first due first), Trend the six months.</summary>
    public static ReportTable Table(string type, ReportFigures figures, IReadOnlyList<DateTime> months)
    {
        static string Number(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);
        static string Tag(ReportItem item) => ReportRules.GroupOf(item.Group).Tag;
        switch (type)
        {
            case ReportRules.Summary:
                var groups = figures.Items.GroupBy(i => (Tag: Tag(i), Kind: i.Kind ?? "–")).OrderBy(g => g.Key.Tag, StringComparer.Ordinal).ThenBy(g => g.Key.Kind, StringComparer.OrdinalIgnoreCase);
                return Keep(["Category", "Group", "Total", "Compliant", "In Progress", "Non-Compliant", "Not Applicable", "Compliance %"], groups.Select(g =>
                {
                    int Of(Outcome outcome) => g.Count(i => i.Outcome == outcome);
                    return new List<string?>
                    {
                        g.Key.Tag, g.Key.Kind, Number(g.Count()), Number(Of(Outcome.Compliant)), Number(Of(Outcome.InProgress)), Number(Of(Outcome.NonCompliant)), Number(Of(Outcome.NotApplicable)),
                        ReportRules.PercentOf(Of(Outcome.Compliant), Of(Outcome.NonCompliant))?.ToString(CultureInfo.InvariantCulture)
                    };
                }), [2, 3, 4, 5, 6, 7]);

            case ReportRules.Trend:
                return Keep(["Month", "Checked", "Compliance %"], months.Select(m => new List<string?>
                {
                    m.ToString("MMM yyyy", CultureInfo.InvariantCulture), Number(figures.Trend.Count(p => p.Month == m)), PercentIn(figures, m) is { } percent ? Number(percent) : null
                }), [1, 2]);

            default:
                var items = type == ReportRules.Alert
                    ? figures.Items.Where(i => i.Outcome is Outcome.NonCompliant or Outcome.InProgress || (i.Outcome is null && i.State != FindingStatuses.Resolved) || i.State.StartsWith("Expiring", StringComparison.Ordinal)).OrderBy(i => i.Due ?? DateTime.MaxValue)
                    : figures.Items.OrderBy(i => Tag(i), StringComparer.Ordinal);
                return Keep(["Category", "ID", "Name", "Type", "Site", "Status", "Date", "Due / Valid Until", "Owner"], items.ThenBy(i => i.Id, StringComparer.Ordinal).Select(i => new List<string?>
                {
                    Tag(i), i.Id, i.Name, i.Kind, i.Site, i.State, i.Date is { } date ? AuditText.Day(date) : null, i.Due is { } due ? AuditText.Day(due) : null, i.Owner
                }), []);
        }

        static ReportTable Keep(List<string> columns, IEnumerable<List<string?>> rows, List<int> numbers)
        {
            var all = rows.ToList();
            return new ReportTable(columns, all.Count > MaxRows ? all[..MaxRows] : all, numbers, all.Count);
        }
    }

    public static double? PercentIn(ReportFigures figures, DateTime month) =>
        figures.Trend.Where(p => p.Month == month).Select(p => (double?)p.Compliant).Average() is { } share ? Math.Round(100 * share, 1) : null;

    public static byte[] Pack(ReportTable table)
    {
        using var stream = new MemoryStream();
        using (var zip = new GZipStream(stream, CompressionLevel.Optimal)) JsonSerializer.Serialize(zip, table);
        return stream.ToArray();
    }

    public static ReportTable Unpack(byte[] data)
    {
        using var zip = new GZipStream(new MemoryStream(data), CompressionMode.Decompress);
        return JsonSerializer.Deserialize<ReportTable>(zip)!;
    }

    public static IResult Write(string format, string name, string title, IReadOnlyList<(string Label, string Value)> details, ReportTable table) => format switch
    {
        "CSV" => AuditText.Csv(name, table.Columns, table.Rows.Select(r => r.Select((cell, i) => table.Numbers.Contains(i) && cell is not null ? decimal.Parse(cell, CultureInfo.InvariantCulture) : (object?)cell).ToList())),
        "Excel" => Results.File(Excel(title, details, table), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name + ".xlsx"),
        _ => Results.File(Pdf(title, details, table), "application/pdf", name + ".pdf")
    };

    private static byte[] Excel(string title, IReadOnlyList<(string Label, string Value)> details, ReportTable table)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Report");
        sheet.Cell(1, 1).SetValue(title).Style.Font.SetBold().Font.SetFontSize(14);
        var line = 2;
        foreach (var (label, value) in details)
        {
            sheet.Cell(line, 1).SetValue(label).Style.Font.SetBold();
            sheet.Cell(line++, 2).SetValue(value);
        }

        var header = ++line;
        for (var i = 0; i < table.Columns.Count; i++) sheet.Cell(header, i + 1).SetValue(table.Columns[i]);
        sheet.Range(header, 1, header, table.Columns.Count).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#E9E5FF"));
        foreach (var row in table.Rows)
        {
            line++;
            for (var i = 0; i < row.Count; i++)
            {
                if (row[i] is not { } text) continue;
                if (table.Numbers.Contains(i)) sheet.Cell(line, i + 1).SetValue(decimal.Parse(text, CultureInfo.InvariantCulture));
                else sheet.Cell(line, i + 1).SetValue(text);
            }
        }

        sheet.Columns().AdjustToContents(header, Math.Min(line, header + 200));
        sheet.SheetView.FreezeRows(header);
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static byte[] Pdf(string title, IReadOnlyList<(string Label, string Value)> details, ReportTable table) => Document.Create(document => document.Page(page =>
    {
        page.Size(table.Columns.Count > 6 ? PageSizes.A4.Landscape() : PageSizes.A4);
        page.Margin(28);
        page.DefaultTextStyle(style => style.FontSize(8));
        page.Content().Column(column =>
        {
            column.Item().PaddingBottom(4).Text(title).FontSize(15).Bold();
            foreach (var (label, value) in details)
            {
                column.Item().Text(text =>
                {
                    text.Span($"{label}: ").SemiBold();
                    text.Span(value);
                });
            }

            if (table.Rows.Count > MaxPdfRows) column.Item().Text($"The first {MaxPdfRows} of {table.Rows.Count} rows; Excel and CSV have more.").Italic();
            if (table.Rows.Count == 0) column.Item().PaddingTop(10).Text("No records for this report.").Italic();
            else column.Item().PaddingTop(10).Table(grid =>
            {
                grid.ColumnsDefinition(columns =>
                {
                    foreach (var name in table.Columns) columns.RelativeColumn(name == "Name" ? 2 : 1);
                });
                grid.Header(header =>
                {
                    foreach (var name in table.Columns) header.Cell().Background("#E9E5FF").Padding(3).Text(name).SemiBold();
                });
                foreach (var row in table.Rows.Take(MaxPdfRows))
                {
                    for (var i = 0; i < row.Count; i++)
                    {
                        var cell = grid.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3);
                        (table.Numbers.Contains(i) ? cell.AlignRight() : cell).Text(row[i] ?? "–");
                    }
                }
            });
        });
        page.Footer().AlignRight().Text(text =>
        {
            text.Span("Generated by Asset360 – Audit & Compliance · Page ");
            text.CurrentPageNumber();
            text.Span(" of ");
            text.TotalPages();
        });
    })).GeneratePdf();
}
