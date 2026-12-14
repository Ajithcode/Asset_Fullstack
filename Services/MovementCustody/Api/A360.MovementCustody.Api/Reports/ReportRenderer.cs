using System.Globalization;
using System.Text;
using A360.MovementCustody.Domain.Entities;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace A360.MovementCustody.Api.Reports;

public sealed record RenderedReport(byte[] Content, string ContentType, string FileName);

/// <summary>Writes a report table as PDF (QuestPDF), Excel (ClosedXML) or CSV.</summary>
public static class ReportRenderer
{
    static ReportRenderer()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public static RenderedReport Render(ReportTable table, string format, DateTime generatedAt, string? generatedBy)
    {
        var stem = $"{table.Report.Code}-{Slug(table.Report.Name)}-{generatedAt:yyyyMMdd-HHmm}";
        return format switch
        {
            ReportFormat.Pdf => new RenderedReport(Pdf(table, generatedAt, generatedBy), "application/pdf", stem + ".pdf"),
            ReportFormat.Excel => new RenderedReport(Excel(table, generatedAt, generatedBy), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", stem + ".xlsx"),
            _ => new RenderedReport(Csv(table), "text/csv", stem + ".csv")
        };
    }

    public static string Describe(ReportTable table) =>
        string.Join(" · ", new[]
        {
            table.Report.Snapshot ? "Snapshot" : $"{table.Filter.From:dd MMM yyyy} – {table.Filter.To:dd MMM yyyy}",
            table.SiteName ?? (table.Filter.SiteId is null ? "All sites" : table.Filter.SiteId),
            table.Filter.Category ?? "All categories",
            table.Filter.Custodian ?? "All custodians"
        });

    private static byte[] Csv(ReportTable table)
    {
        var builder = new StringBuilder();
        builder.AppendLine(string.Join(",", table.Report.Columns.Select(column => Cell(column.Label))));
        foreach (var row in table.Rows)
        {
            builder.AppendLine(string.Join(",", table.Report.Columns.Select(column => Cell(row[column.Key]))));
        }

        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(builder.ToString())).ToArray();
    }

    private static byte[] Excel(ReportTable table, DateTime generatedAt, string? generatedBy)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(table.Report.Code);
        sheet.Cell(1, 1).Value = $"{table.Report.Code} {table.Report.Name}";
        sheet.Cell(1, 1).Style.Font.Bold = true;
        sheet.Cell(1, 1).Style.Font.FontSize = 14;
        sheet.Cell(2, 1).Value = Describe(table);
        sheet.Cell(3, 1).Value = $"Generated {generatedAt:dd MMM yyyy HH:mm} UTC{(generatedBy is null ? "" : $" by {generatedBy}")} · {table.Rows.Count} rows";

        const int header = 5;
        for (var index = 0; index < table.Report.Columns.Count; index++)
        {
            var cell = sheet.Cell(header, index + 1);
            cell.Value = table.Report.Columns[index].Label;
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#EDE7FB");
        }

        for (var rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            for (var index = 0; index < table.Report.Columns.Count; index++)
            {
                var text = table.Rows[rowIndex][table.Report.Columns[index].Key];
                var cell = sheet.Cell(header + 1 + rowIndex, index + 1);
                if (text is not null && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && !text.StartsWith('0'))
                {
                    cell.Value = number;
                }
                else
                {
                    cell.Value = Safe(text);
                }
            }
        }

        if (table.Rows.Count > 0)
        {
            sheet.Range(header, 1, header + table.Rows.Count, table.Report.Columns.Count).SetAutoFilter();
        }

        sheet.SheetView.FreezeRows(header);
        sheet.Columns(1, table.Report.Columns.Count).AdjustToContents(header, header + Math.Min(table.Rows.Count, 500), 8, 60);

        var summary = workbook.Worksheets.Add("Summary");
        var line = 1;
        foreach (var (key, value) in table.Summary)
        {
            summary.Cell(line, 1).Value = key;
            summary.Cell(line++, 2).Value = value;
        }

        summary.Columns(1, 2).AdjustToContents();
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static byte[] Pdf(ReportTable table, DateTime generatedAt, string? generatedBy)
    {
        var columns = table.Report.Columns;
        return Document.Create(container => container.Page(page =>
        {
            page.Size(columns.Count > 7 ? PageSizes.A4.Landscape() : PageSizes.A4);
            page.Margin(24);
            page.DefaultTextStyle(style => style.FontSize(columns.Count > 10 ? 7 : 8));
            page.Header().Column(header =>
            {
                header.Item().Row(row =>
                {
                    row.RelativeItem().Text($"{table.Report.Name}").FontSize(15).Bold().FontColor("#3B1F8C");
                    row.ConstantItem(90).AlignRight().Text(table.Report.Code).FontSize(9).FontColor(Colors.Grey.Darken1);
                });
                header.Item().Text(table.Report.Description).FontColor(Colors.Grey.Darken2);
                header.Item().PaddingTop(2).Text($"{Describe(table)} · Generated {generatedAt:dd MMM yyyy HH:mm} UTC{(generatedBy is null ? "" : $" by {generatedBy}")} · {table.Rows.Count} rows")
                    .FontSize(7).FontColor(Colors.Grey.Darken1);
                header.Item().PaddingVertical(4).LineHorizontal(0.5f).LineColor(Colors.Grey.Lighten1);
            });
            page.Content().Table(grid =>
            {
                grid.ColumnsDefinition(definition =>
                {
                    foreach (var _ in columns)
                    {
                        definition.RelativeColumn();
                    }
                });
                grid.Header(head =>
                {
                    foreach (var column in columns)
                    {
                        head.Cell().Background("#EDE7FB").Padding(3).Text(column.Label).Bold();
                    }
                });
                var shade = false;
                foreach (var row in table.Rows)
                {
                    foreach (var column in columns)
                    {
                        var cell = grid.Cell().Background(shade ? Colors.Grey.Lighten4 : Colors.White).BorderBottom(0.3f).BorderColor(Colors.Grey.Lighten2).Padding(3);
                        cell.Text(row[column.Key] ?? "—");
                    }

                    shade = !shade;
                }

                if (table.Rows.Count == 0)
                {
                    grid.Cell().ColumnSpan((uint)columns.Count).Padding(10).AlignCenter().Text("No data for these filters.").Italic();
                }
            });
            page.Footer().Row(row =>
            {
                row.RelativeItem().Text("Asset360 · Movement & Custody Reports").FontSize(7).FontColor(Colors.Grey.Darken1);
                row.RelativeItem().AlignRight().Text(text =>
                {
                    text.DefaultTextStyle(style => style.FontSize(7).FontColor(Colors.Grey.Darken1));
                    text.Span("Page ");
                    text.CurrentPageNumber();
                    text.Span(" of ");
                    text.TotalPages();
                });
            });
        })).GeneratePdf();
    }

    private static string Cell(string? value)
    {
        var text = Safe(value);
        return text.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
    }

    // Neutralises spreadsheet formulas.
    private static string Safe(string? value)
    {
        var text = value ?? "";
        return text.Length > 0 && "=+-@".Contains(text[0]) && !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? "'" + text : text;
    }

    private static string Slug(string name) =>
        string.Concat(name.ToLowerInvariant().Select(character => char.IsLetterOrDigit(character) ? character : '-')).Replace("--", "-").Trim('-');
}
