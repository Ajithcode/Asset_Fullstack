using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;

namespace A360.SharedPlatform.Api.SlaEngine.Reporting;

/// <summary>
/// Generate Report: a standard report (see <see cref="SlaStandardReports"/>) or a custom one (grouped your way), for a
/// period and optionally some business services / one priority, as CSV, Excel or PDF.
/// </summary>
/// <param name="Type">A standard report's key or name, or "custom".</param>
/// <param name="From">First day (default: 30 days before <paramref name="To"/>).</param>
/// <param name="To">Last day (default: today).</param>
/// <param name="Format">CSV (default), Excel or PDF.</param>
/// <param name="GroupBy">Custom report only: service, priority, definition, module, recordType, day, week or month.</param>
/// <param name="BusinessServices">Several business services (none: all).</param>
/// <param name="Name">The report's name in Recent Reports (default: its type and period).</param>
public sealed record GenerateSlaReportRequest(
    string? Type, DateTime? From, DateTime? To, string? Format, string? BusinessService, string? Priority, string? GroupBy, string? Name,
    List<string>? BusinessServices = null);

public sealed record SlaReportTable(string Title, IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<object?>> Rows);

/// <summary>Builds the tables behind the Reporting screen's reports and writes them as CSV, Excel or PDF.</summary>
public sealed class SlaReportBuilder(SlaTrackerRepository trackers, SlaBreachRepository breaches, PlatformUsers users, SlaEngineSettings settings)
{
    public const int MaxBreachRows = 20000;
    public const int MaxPdfRows = 2000;
    public const int MaxFileBytes = 10 * 1024 * 1024;

    public static readonly string[] CustomGroups =
    [
        SlaReportGroups.Service, SlaReportGroups.Priority, SlaReportGroups.Definition, SlaReportGroups.Module, SlaReportGroups.RecordType,
        SlaReportGroups.Day, SlaReportGroups.Week, SlaReportGroups.Month
    ];

    private static readonly string[] CountHeaders = ["Records", "Within SLA", "At Risk", "Breached", "Compliance %", "Avg. Resolution (hrs)", "Avg. Resolution, Breached (hrs)"];

    public async Task<SlaReportTable> BuildAsync(
        SlaStandardReports.Kind kind, SlaPeriod period, string? clientId, string? businessService, string? priority, string? groupBy, DateTime now,
        CancellationToken cancellationToken, IReadOnlyCollection<string>? businessServices = null)
    {
        var query = new SlaTrackerQuery(clientId, BusinessService: businessService, PriorityLevel: priority, BusinessServices: businessServices);
        Task<IReadOnlyList<SlaTracker>> InPeriodAsync() =>
            trackers.ForStatisticsAsync(query with { StartedFrom = period.From, StartedTo = period.To }, settings.MaxStatisticsRecords, cancellationToken);

        switch (kind.Key)
        {
            case SlaStandardReports.Compliance:
            {
                var list = await InPeriodAsync();
                var rows = new List<IReadOnlyList<object?>> { CountRow("Overall", SlaStatistics.Count("all", "Overall", list)) };
                rows.AddRange(SlaStatistics.ByDay(list).Select(g => CountRow(g.Label, g)));
                return new SlaReportTable(kind.Name, ["Period", .. CountHeaders], rows);
            }

            case SlaStandardReports.ServiceWise:
                return Grouped(kind.Name, "Business Service", SlaStatistics.ByService(await InPeriodAsync()));

            case SlaStandardReports.PriorityWise:
                return Grouped(kind.Name, "Priority", SlaStatistics.ByPriority(await InPeriodAsync()));

            case SlaStandardReports.Custom:
            {
                var group = groupBy ?? SlaReportGroups.Service;
                var list = await InPeriodAsync();
                var counts = group switch
                {
                    SlaReportGroups.Service => SlaStatistics.ByService(list),
                    SlaReportGroups.Priority => SlaStatistics.ByPriority(list),
                    SlaReportGroups.Definition => SlaStatistics.By(list, t => $"{t.DefinitionCode} {t.DefinitionName}"),
                    SlaReportGroups.Module => SlaStatistics.By(list, t => t.SourceModule),
                    SlaReportGroups.RecordType => SlaStatistics.By(list, t => t.RecordType),
                    _ => SlaStatistics.By(list, t => PeriodKey(group, t.StartedAt)).OrderBy(g => g.Key, StringComparer.Ordinal).ToList()
                };
                return Grouped($"{kind.Name} by {group}", GroupLabel(group), counts);
            }

            case SlaStandardReports.Performance:
            {
                var rows = (await InPeriodAsync())
                    .Where(t => t.Status != SlaTrackerStatus.Cancelled)
                    .SelectMany(t => t.Timers.Where(x => x.Outcome != SlaOutcomes.Cancelled).Select(x => (Tracker: t, Timer: x)))
                    .GroupBy(x => (x.Tracker.DefinitionCode, x.Tracker.DefinitionName, x.Timer.Key, x.Timer.Name, x.Timer.TargetMinutes))
                    .OrderBy(g => g.Key.DefinitionCode).ThenBy(g => g.Key.Key)
                    .Select(g =>
                    {
                        var met = g.Count(x => x.Timer.Outcome == SlaOutcomes.Met || (x.Timer.Outcome == SlaOutcomes.Breached && x.Timer.Excluded));
                        var late = g.Count(x => x.Timer.Outcome == SlaOutcomes.Breached && !x.Timer.Excluded);
                        var actual = g.Where(x => x.Timer.ElapsedMinutes is not null).Select(x => x.Timer.ElapsedMinutes!.Value).ToList();
                        double? average = actual.Count == 0 ? null : Math.Round(actual.Average(), 1);
                        var (value, unit) = SlaTimeUnits.FromMinutes(g.Key.TargetMinutes);
                        return (IReadOnlyList<object?>)
                        [
                            g.Key.DefinitionCode, g.Key.DefinitionName, g.Key.Name, SlaTimeUnits.Label(value, unit), g.Count(), met, late, g.Count() - met - late,
                            met + late == 0 ? null : Math.Round(100.0 * met / (met + late), 1), average,
                            average is null ? null : Math.Round(100 * average.Value / Math.Max(1, g.Key.TargetMinutes), 1)
                        ];
                    }).ToList();
                return new SlaReportTable(kind.Name,
                    ["SLA", "SLA Name", "Target", "Target Time", "Records", "Met", "Breached", "Pending", "Compliance %", "Avg. Actual (min)", "Actual vs Target %"], rows);
            }

            case SlaStandardReports.BreachAnalysis:
            {
                var list = await breaches.ForReportAsync(new SlaBreachQuery(clientId, Kind: SlaBreachKinds.Breached, From: period.From, To: period.To,
                    BusinessService: businessService, PriorityLevel: priority, BusinessServices: businessServices), MaxBreachRows, cancellationToken);
                var names = await users.NamesAsync(list.Select(b => b.AssignedTo), cancellationToken);
                var rows = list.Select(b =>
                {
                    var row = SlaBreachSummary.From(b, now);
                    return (IReadOnlyList<object?>)
                    [
                        b.Number, b.RaisedAt, row.BusinessService, b.RecordType, b.Reference ?? b.RecordId, b.Title, b.DefinitionCode, row.SlaTarget, b.DueAt,
                        row.BreachByMinutes, row.Priority, row.BoardStatus, b.AssignedToName ?? (b.AssignedTo is { } key ? names.GetValueOrDefault(key, key) : null),
                        b.Excluded ? "Yes" : "No", b.ExclusionReason, b.Resolution
                    ];
                }).ToList();
                return new SlaReportTable(kind.Name,
                [
                    "Alert ID", "Raised At (UTC)", "Business Service", "Record Type", "Related Record", "Title", "SLA", "SLA Target", "Due At (UTC)",
                    "Breach By (min)", "Priority", "Status", "Assigned To", "Excluded", "Exclusion Reason", "Resolution / Root Cause"
                ], rows);
            }

            case SlaStandardReports.Aging:
            {
                var open = await trackers.ForStatisticsAsync(query with { OpenOnly = true }, settings.MaxStatisticsRecords, cancellationToken);
                var names = await users.NamesAsync(open.Select(t => t.AssignedUsers.FirstOrDefault()), cancellationToken);
                var rows = open.OrderBy(t => t.StartedAt).Select(t =>
                {
                    var next = t.Timers.Where(x => x.Status == SlaTimerStatus.Running).OrderBy(x => x.DueAt).FirstOrDefault();
                    var owner = t.AssignedUsers.FirstOrDefault();
                    return (IReadOnlyList<object?>)
                    [
                        t.Reference ?? t.Number, t.Title, SlaStatistics.ServiceOf(t), t.RecordType, t.PriorityLevel, t.StartedAt, Math.Round((now - t.StartedAt).TotalHours, 1),
                        next is null ? null : Math.Round((next.DueAt - now).TotalMinutes), t.Status, SlaStatistics.StatusOf(t),
                        owner is null ? null : names.GetValueOrDefault(owner, owner)
                    ];
                }).ToList();
                return new SlaReportTable(kind.Name,
                    ["Ref. No.", "Title", "Business Service", "Record Type", "Priority", "Started (UTC)", "Open For (hrs)", "Time Left (min)", "Clock", "SLA Status", "Owner"],
                    rows);
            }

            default:
                throw PlatformException.Invalid($"Unknown report {kind.Key}.");
        }
    }

    /// <param name="subtitle">Printed under the title of a PDF, e.g. the period.</param>
    public static byte[] Write(SlaReportTable table, string format, string? subtitle = null) =>
        format == SlaReportFormats.Excel ? Excel(table) : format == SlaReportFormats.Pdf ? Pdf(table, subtitle) : Csv(table);

    public static string ContentTypeOf(string format) =>
        format == SlaReportFormats.Excel ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
        : format == SlaReportFormats.Pdf ? "application/pdf" : "text/csv";

    public static string ExtensionOf(string format) => format == SlaReportFormats.Excel ? "xlsx" : format == SlaReportFormats.Pdf ? "pdf" : "csv";

    /// <summary>A landscape A4 table; the first <see cref="MaxPdfRows"/> rows (a note says so when there are more).</summary>
    public static byte[] Pdf(SlaReportTable table, string? subtitle) =>
        Document.Create(document => document.Page(page =>
        {
            page.Size(table.Headers.Count > 6 ? PageSizes.A4.Landscape() : PageSizes.A4);
            page.Margin(24);
            page.DefaultTextStyle(text => text.FontSize(8));
            page.Header().PaddingBottom(8).Column(column =>
            {
                column.Item().Text(table.Title).FontSize(14).Bold();
                if (subtitle is not null) column.Item().Text(subtitle);
                if (table.Rows.Count > MaxPdfRows)
                    column.Item().Text($"The first {MaxPdfRows} of {table.Rows.Count} rows; choose Excel or CSV for all of them.").Italic();
            });
            page.Content().Table(grid =>
            {
                grid.ColumnsDefinition(columns =>
                {
                    foreach (var _ in table.Headers) columns.RelativeColumn();
                });
                grid.Header(header =>
                {
                    foreach (var title in table.Headers) header.Cell().Background(Colors.Grey.Lighten3).Padding(3).Text(title).SemiBold();
                });
                foreach (var value in table.Rows.Take(MaxPdfRows).SelectMany(row => row))
                {
                    grid.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(Shown(value));
                }
            });
            page.Footer().AlignRight().Text(text =>
            {
                text.CurrentPageNumber();
                text.Span(" / ");
                text.TotalPages();
            });
        })).GeneratePdf();

    public static byte[] Csv(SlaReportTable table)
    {
        var csv = new StringBuilder();
        csv.Append(string.Join(",", table.Headers.Select(h => Cell(h)))).Append("\r\n");
        foreach (var row in table.Rows)
        {
            csv.Append(string.Join(",", row.Select(Cell))).Append("\r\n");
        }

        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
    }

    public static byte[] Excel(SlaReportTable table)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(new string(table.Title.Where(c => !"[]:*?/\\".Contains(c)).Take(31).ToArray()));
        for (var c = 0; c < table.Headers.Count; c++)
        {
            sheet.Cell(1, c + 1).Value = table.Headers[c];
        }

        sheet.Row(1).Style.Font.Bold = true;
        for (var r = 0; r < table.Rows.Count; r++)
        {
            var row = table.Rows[r];
            for (var c = 0; c < row.Count; c++)
            {
                var cell = sheet.Cell(r + 2, c + 1);
                switch (row[c])
                {
                    case null: break;
                    case DateTime date:
                        cell.Value = date;
                        cell.Style.DateFormat.Format = "dd MMM yyyy HH:mm";
                        break;
                    case int number: cell.Value = number; break;
                    case long number: cell.Value = number; break;
                    case double number: cell.Value = number; break;
                    case var other: cell.Value = Convert.ToString(other, CultureInfo.InvariantCulture); break;
                }
            }
        }

        sheet.SheetView.FreezeRows(1);
        sheet.Columns().AdjustToContents(1, Math.Min(table.Rows.Count + 1, 200));
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static SlaReportTable Grouped(string title, string groupHeader, IEnumerable<SlaRecordCounts> counts) =>
        new(title, [groupHeader, .. CountHeaders], counts.Select(g => CountRow(g.Label, g)).ToList());

    private static IReadOnlyList<object?> CountRow(string label, SlaRecordCounts g) =>
        [label, g.Total, g.WithinSla, g.AtRisk, g.Breached, g.CompliancePercent, g.AverageResolutionHours, g.AverageBreachedResolutionHours];

    private static string PeriodKey(string group, DateTime at) => group switch
    {
        SlaReportGroups.Week => $"{ISOWeek.GetYear(at)}-W{ISOWeek.GetWeekOfYear(at):D2}",
        SlaReportGroups.Month => at.ToString("yyyy-MM", CultureInfo.InvariantCulture),
        _ => at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
    };

    private static string GroupLabel(string group) => group switch
    {
        SlaReportGroups.Service => "Business Service",
        SlaReportGroups.Priority => "Priority",
        SlaReportGroups.Definition => "SLA",
        SlaReportGroups.Module => "Module",
        SlaReportGroups.RecordType => "Record Type",
        SlaReportGroups.Week => "Week",
        SlaReportGroups.Month => "Month",
        _ => "Day"
    };

    private static string Shown(object? value) => value switch
    {
        null => "",
        DateTime date => date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        double number => number.ToString("0.#", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? ""
    };

    /// <summary>A CSV cell: text that a spreadsheet would run as a formula is prefixed with ', quotes doubled.</summary>
    private static string Cell(object? value)
    {
        var text = Shown(value);
        if (value is string && text.Length > 0 && "=+-@".Contains(text[0])) text = "'" + text;
        return text.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
    }
}
