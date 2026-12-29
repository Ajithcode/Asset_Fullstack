using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ClosedXML.Excel;
using A360.ReportAnalytics.Api.Analytics.Pages;
using A360.ReportAnalytics.Api.Contracts;
using A360.ReportAnalytics.Api.Scheduling;
using A360.ReportAnalytics.Domain.Entities;
using A360.ReportAnalytics.Repository.Repositories;

namespace A360.ReportAnalytics.Api.DataExport;

/// <summary>Builds an export's file, delivers it and records the run.</summary>
public sealed class ExportRunner(
    DataExportRepository exports, IAnalyticsSourceRepository source, IDashboardDataRepository data, IReportMailer mailer, ILogger<ExportRunner> logger)
{
    public const int MaxRows = 100_000;
    private const int MaxAttachmentBytes = 15 * 1024 * 1024;

    public AnalyticsPageContext Context(string? tenantId, string? clientId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return new AnalyticsPageContext(source, data, tenantId, clientId, new Dictionary<string, string?>(),
            DashboardPeriods.Resolve("This year", null, null, ExportSchedule.Zone, ExportSchedule.ZoneId, now), now, ct);
    }

    public async Task<(ReportFile File, int Rows)> BuildAsync(ExportJob job, CancellationToken ct)
    {
        var dataset = ExportDatasets.Find(job.DatasetId) ?? throw new InvalidOperationException($"Dataset {job.DatasetId} no longer exists");
        var rows = await ExportDatasets.RowsAsync(dataset, job.Filters, Context(job.TenantId, job.ClientId, ct));
        return rows.Count > MaxRows
            ? throw new InvalidOperationException($"The export has {rows.Count:N0} rows; the limit is {MaxRows:N0}. Add a filter to narrow it.")
            : (ExportFiles.Write(job, dataset, rows), rows.Count);
    }

    /// <summary>The caller has already claimed the job (TryStartAsync), so it is always released here.</summary>
    public async Task<ExportRun> RunAsync(ExportJob job, string trigger, CancellationToken ct)
    {
        var run = new ExportRun
        {
            JobId = job.JobId, JobName = job.Name, TenantId = job.TenantId, ClientId = job.ClientId, StartedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, Trigger = trigger, Result = "Failed"
        };
        try
        {
            if (ExportRules.DeliveryProblem(job.Delivery, mailer) is { } problem)
            {
                throw new InvalidOperationException(problem);
            }

            var (file, rows) = await BuildAsync(job, ct);
            await SendAsync(job, file, rows, ct);
            (run.Result, run.Rows, run.SizeBytes) = ("Success", rows, file.Content.LongLength);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Data export {JobId} failed", job.JobId);
            run.Error = exception is OperationCanceledException ? "The server stopped before the export finished"
                : exception is InvalidOperationException ? exception.Message : "The export could not be delivered. See the Reports service log for details.";
        }

        run.FinishedAt = DateTime.UtcNow;
        await exports.FinishAsync(job, run, CancellationToken.None);
        return run;
    }

    private async Task SendAsync(ExportJob job, ReportFile file, int rows, CancellationToken ct)
    {
        if (!job.Encrypted && file.Content.Length > MaxAttachmentBytes)
        {
            throw new InvalidOperationException("The file is too large to email. Add a filter, or download it from Data Export.");
        }

        // An attachment cannot carry AES-256 without a password to share, so encrypted exports stay on the server.
        var how = job.Encrypted
            ? $"<p>It is marked as encrypted, so it is not attached. Sign in to Asset360 and download <b>{WebUtility.HtmlEncode(job.JobId)}</b> from Reports &amp; Analytics &gt; Data Export.</p>"
            : $"<p>The file <b>{WebUtility.HtmlEncode(file.FileName)}</b> is attached.</p>";
        await mailer.SendAsync(ExportRules.Recipients(job.Target), $"Data export: {job.Name}",
            $"<p>Hello,</p><p>The data export <b>{WebUtility.HtmlEncode(job.Name)}</b> is ready with {rows:N0} rows.</p>{how}<p>This email was sent automatically by Asset360 Reports.</p>",
            job.Encrypted ? null : file, ct);
    }
}

/// <summary>What this server can write and deliver, and how the Export Builder's targets are checked.</summary>
public static class ExportRules
{
    public static readonly string[] Formats = ["CSV", "XLSX", "JSON", "Parquet", "API"];
    public static readonly string[] Deliveries = ["S3", "Secure FTP", "Email", "API"];
    public static readonly string[] Frequencies = ["On demand", "Hourly", "Daily", "Weekly", "Monthly", "Real-time"];
    private const int MaxRecipients = 20;

    public static List<string> Recipients(string target) =>
        target.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public static string? FormatProblem(string format) => format == "Parquet" ? "Parquet files are not supported yet. Use CSV, XLSX or JSON." : null;

    public static string? DeliveryProblem(string delivery, IReportMailer mailer) => delivery switch
    {
        "Email" => mailer.ConfigurationProblem,
        "S3" => "S3 delivery is not set up on this server. Use Email, or download the file.",
        "Secure FTP" => "Secure FTP delivery is not set up on this server. Use Email, or download the file.",
        _ => "Sending to an API connection is not set up on this server. Use Email, or download the file."
    };

    public static string? RecipientsProblem(string target)
    {
        var recipients = Recipients(target);
        return recipients.Count == 0 ? "Add at least one recipient"
            : recipients.Count > MaxRecipients ? $"Use at most {MaxRecipients} recipients"
            : recipients.FirstOrDefault(address => address.Length > 254 || !System.Text.RegularExpressions.Regex.IsMatch(address, @"^[^\s@,;<>""]+@[^\s@,;<>""]+\.[A-Za-z]{2,}$")) is { } wrong
                ? $"'{wrong}' is not an email address" : null;
    }
}

/// <summary>Reads the Export Builder's schedule. Times are Gulf Standard Time, as the screen states.</summary>
public static class ExportSchedule
{
    public const string ZoneId = "Asia/Dubai";
    private static readonly string[] Weekdays = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

    public static TimeZoneInfo Zone { get; } = ReportPeriods.TryGetTimeZone(ZoneId, out var zone) ? zone : TimeZoneInfo.CreateCustomTimeZone(ZoneId, TimeSpan.FromHours(4), ZoneId, ZoneId);

    public static string? Problem(string frequency, string time) => frequency switch
    {
        "On demand" => null,
        "Real-time" => "Real-time exports need a streaming connection, which is not set up on this server. Use Hourly.",
        _ => Parse(frequency, time) is null ? frequency switch { "Hourly" => "Time must be a minute from 00 to 59", "Weekly" => "Time must look like \"Mon 02:00\"", _ => "Time must look like \"02:00\"" } : null
    };

    /// <summary>The first run after now; null when it only runs by hand. Monthly runs on the 1st.</summary>
    public static DateTime? Next(string frequency, string time, DateTime nowUtc)
    {
        if (frequency is "On demand" or "Real-time" || Parse(frequency, time) is not { } at)
        {
            return null;
        }

        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), Zone);
        var next = frequency switch
        {
            "Hourly" => local.Date.AddHours(local.Hour).AddMinutes(at.Time.Minute),
            "Weekly" => local.Date.AddDays(((int)at.Day! - (int)local.DayOfWeek + 7) % 7) + at.Time.ToTimeSpan(),
            "Monthly" => new DateTime(local.Year, local.Month, 1) + at.Time.ToTimeSpan(),
            _ => local.Date + at.Time.ToTimeSpan()
        };
        if (next <= local)
        {
            next = frequency switch { "Hourly" => next.AddHours(1), "Weekly" => next.AddDays(7), "Monthly" => next.AddMonths(1), _ => next.AddDays(1) };
        }

        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(next, DateTimeKind.Unspecified), Zone);
    }

    private static (DayOfWeek? Day, TimeOnly Time)? Parse(string frequency, string time)
    {
        var text = time.Trim();
        DayOfWeek? day = null;
        if (frequency == "Hourly")
        {
            text = $"00:{text}";
        }
        else if (frequency == "Weekly")
        {
            var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var index = parts.Length == 2 ? Array.FindIndex(Weekdays, name => name.Equals(parts[0], StringComparison.OrdinalIgnoreCase)) : -1;
            if (index < 0)
            {
                return null;
            }

            (day, text) = ((DayOfWeek)index, parts[1]);
        }

        return TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? (day, at) : null;
    }
}

public static class ExportFiles
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static ReportFile Write(ExportJob job, ExportDataset dataset, IReadOnlyList<Dictionary<string, object?>> rows)
    {
        var fields = dataset.Fields.Where(field => job.Fields.Contains(field.Name)).ToList();
        var name = $"{new string(job.Name.Select(ch => char.IsAsciiLetterOrDigit(ch) ? ch : '-').ToArray()).Trim('-')}-{DateTime.UtcNow:yyyyMMddHHmmss}";
        return ExportRules.FormatProblem(job.Format) is { } problem ? throw new InvalidOperationException(problem) : job.Format switch
        {
            "XLSX" => new ReportFile($"{name}.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", Xlsx(fields, rows)),
            "CSV" => new ReportFile($"{name}.csv", "text/csv", Csv(fields, rows)),
            _ => new ReportFile($"{name}.json", "application/json", JsonSerializer.SerializeToUtf8Bytes(Project(fields, rows), Json))
        };
    }

    public static List<Dictionary<string, object?>> Project(IReadOnlyList<ExportField> fields, IEnumerable<Dictionary<string, object?>> rows) =>
        rows.Select(row => fields.ToDictionary(field => field.Name, field => row.GetValueOrDefault(field.Name))).ToList();

    private static byte[] Csv(IReadOnlyList<ExportField> fields, IReadOnlyList<Dictionary<string, object?>> rows)
    {
        var csv = new StringBuilder();
        csv.AppendLine(string.Join(',', fields.Select(field => Cell(field.Name))));
        foreach (var row in rows)
        {
            csv.AppendLine(string.Join(',', fields.Select(field => Cell(row.GetValueOrDefault(field.Name)))));
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv.ToString())];
    }

    /// <summary>Text a spreadsheet would run as a formula gets a leading apostrophe; names typed by users end up in these files.</summary>
    internal static string Cell(object? value)
    {
        var text = value switch
        {
            null => string.Empty,
            DateTime date => date.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            double number => number.ToString("0.####", CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty
        };
        if (value is string && text.Length > 0 && "=+-@\t\r".Contains(text[0]))
        {
            text = "'" + text;
        }

        return text.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
    }

    private static byte[] Xlsx(IReadOnlyList<ExportField> fields, IReadOnlyList<Dictionary<string, object?>> rows)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Export");
        for (var column = 0; column < fields.Count; column++)
        {
            sheet.Cell(1, column + 1).Value = fields[column].Name;
            for (var row = 0; row < rows.Count; row++)
            {
                sheet.Cell(row + 2, column + 1).Value = XLCellValue.FromObject(rows[row].GetValueOrDefault(fields[column].Name));
            }
        }

        sheet.Row(1).Style.Font.Bold = true;
        sheet.SheetView.FreezeRows(1);
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }
}

/// <summary>Every minute, runs the exports that are due.</summary>
public sealed class ExportScheduleWorker(IServiceScopeFactory scopes, ILogger<ExportScheduleWorker> logger) : BackgroundService
{
    private const int BatchSize = 20;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await RunDueAsync(scope.ServiceProvider.GetRequiredService<DataExportRepository>(), scope.ServiceProvider.GetRequiredService<ExportRunner>(), DateTime.UtcNow, stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "Data export schedule check failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>The next run counts from now, so a server that was down catches up once, not once per missed run.</summary>
    internal static async Task<int> RunDueAsync(DataExportRepository exports, ExportRunner runner, DateTime now, CancellationToken ct)
    {
        var ran = 0;
        foreach (var job in await exports.DueJobsAsync(now, BatchSize, ct))
        {
            if (await exports.TryStartAsync(job, now, job.NextRunAt, ExportSchedule.Next(job.Frequency, job.Time, now), ct))
            {
                await runner.RunAsync(job, "Schedule", ct);
                ran++;
            }
        }

        return ran;
    }
}
