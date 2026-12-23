using System.Globalization;
using A360.Security;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;

namespace A360.SharedPlatform.Api.ReportingEngine.ExportApi;

public sealed record ExportFile(byte[] Content, string ContentType, string FileName, int Rows, bool LimitReached);

/// <summary>One page of a report through the export API.</summary>
public sealed record ApiPage(
    ReportRef Report, IReadOnlyList<ReportResultColumn> Columns, IReadOnlyList<Dictionary<string, object?>> Rows, int Page, int PageSize, bool HasMore,
    bool LimitReached, long? Total, IReadOnlyDictionary<string, string> Parameters, string TimeZone, DateTime GeneratedAt);

/// <summary>
/// The Report Export form: Select Report*, Date Range, Export Format (PDF, Excel, CSV, Word, PowerPoint; JSON for
/// systems), Options (Include Charts &amp; Visuals, Include Summary, Export All Data (Detailed), Password Protect File).
/// <c>Report</c> is a report id or code; <c>Query</c> an unsaved report instead.
/// </summary>
public sealed record ExportRequest(
    string? Report = null,
    string? Format = null,
    DateTime? From = null,
    DateTime? To = null,
    string? DateField = null,
    bool? IncludeCharts = null,
    bool? IncludeSummary = null,
    bool? Detailed = null,
    bool? PasswordProtect = null,
    string? Password = null,
    Dictionary<string, string?>? Parameters = null,
    SaveReportCommand? Query = null);

/// <summary>Who an export is for besides the caller (a scheduled report's recipients) and how it came about.</summary>
public sealed record ExportContext(string Channel = ExportChannels.Download, string? ScheduleCode = null, IReadOnlyList<string>? SharedWith = null, string? ApiKeyId = null,
    string? Ip = null, bool KeepFile = true);

/// <summary>
/// Taking data out: files (PDF, Excel, CSV, Word, PowerPoint, JSON) and pages for other systems (BI tools, ERP, data
/// warehouse). Needs the data's module "export" permission (setting RequireExportPermission); every export is logged,
/// numbered (EXP-0001) and its file kept for KeepExportFilesDays for "Download history".
/// </summary>
public sealed class ExportService(
    ReportService reports,
    ReportRunner runner,
    ReportExportRepository log,
    ReportingEngineSettings settings,
    ReportingNumbers? numbers = null,
    ReportFileRepository? files = null,
    ReportingClientSettingsService? clientSettings = null)
{
    private static readonly string[] DocumentFormats = [ExportFormats.Pdf, ExportFormats.Docx, ExportFormats.Pptx];

    public async Task<ExportFile> ReportFileAsync(
        string idOrCode, string? format, IReadOnlyDictionary<string, string?>? parameters, PlatformCaller caller, string? ip, CancellationToken cancellationToken) =>
        (await ExportAsync(new ExportRequest(idOrCode, format, Parameters: parameters?.ToDictionary(p => p.Key, p => p.Value)), caller, new ExportContext(Ip: ip),
            cancellationToken)).File;

    public async Task<ExportFile> QueryFileAsync(
        SaveReportCommand query, string? format, IReadOnlyDictionary<string, string?>? parameters, PlatformCaller caller, string? ip, CancellationToken cancellationToken) =>
        (await ExportAsync(new ExportRequest(Format: format, Parameters: parameters?.ToDictionary(p => p.Key, p => p.Value), Query: query), caller,
            new ExportContext(Ip: ip), cancellationToken)).File;

    public Task<ApiPage> ReportPageAsync(
        string idOrCode, int? page, int? pageSize, bool includeTotal, IReadOnlyDictionary<string, string?>? parameters, PlatformCaller caller, string? ip,
        CancellationToken cancellationToken, string? apiKeyId = null) =>
        PageAsync(() => reports.GetAsync(idOrCode, caller, cancellationToken), page, pageSize, includeTotal, parameters, caller, ip, apiKeyId, cancellationToken);

    public Task<ApiPage> QueryPageAsync(
        SaveReportCommand query, int? page, int? pageSize, bool includeTotal, IReadOnlyDictionary<string, string?>? parameters, PlatformCaller caller, string? ip,
        CancellationToken cancellationToken) =>
        PageAsync(() => Task.FromResult(reports.Draft(query, caller)), page, pageSize, includeTotal, parameters, caller, ip, null, cancellationToken);

    /// <summary>The caller's own exports; everyone's of the client with the Shared Platform Services view permission (unless <paramref name="mine"/>).</summary>
    public Task<IReadOnlyList<ReportExport>> HistoryAsync(
        bool mine, string? report, string? channel, DateTime? from, DateTime? to, int? limit, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var everyone = !mine && (caller.Actor.FullAccess || caller.Allows(A360Actions.View));
        return log.SearchAsync(caller.ClientId, everyone ? null : caller.Actor.Keys, report, channel, from, to, limit ?? 200, cancellationToken);
    }

    /// <summary>Recent Exports: files the caller made or was sent; everyone's with the view permission unless <paramref name="mine"/>.</summary>
    public async Task<(IReadOnlyList<ReportExport> Items, long Total)> RecentAsync(
        bool mine, string? format, string? search, int skip, int take, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var visibleTo = !mine && (caller.Actor.FullAccess || caller.Allows(A360Actions.View)) ? null : caller.Actor.AssigneeKeys.Concat(caller.Actor.Keys).ToList();
        var items = await log.RecentFilesAsync(caller.ClientId, visibleTo, ExportFormats.Parse(format) ?? format, search, skip, take, cancellationToken);
        return (items, await log.CountFilesAsync(caller.ClientId, visibleTo, ExportFormats.Parse(format) ?? format, search, cancellationToken));
    }

    /// <summary>A kept file again: for its exporter, the people it was sent to, or anyone with the view permission.</summary>
    public async Task<(ReportExport Export, byte[] Content)> DownloadAsync(string idOrNumber, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var export = await log.GetAsync(idOrNumber, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound($"Export {idOrNumber} not found");
        var mine = export.ExportedByKeys.Intersect(caller.Actor.Keys, StringComparer.OrdinalIgnoreCase).Any()
                   || export.SharedWith.Intersect(caller.Actor.AssigneeKeys.Concat(caller.Actor.Keys), StringComparer.OrdinalIgnoreCase).Any();
        if (!mine && !(caller.Actor.FullAccess || caller.Allows(A360Actions.View))) throw PlatformException.NotFound($"Export {idOrNumber} not found");
        if (!mine && ReportSources.Find(export.Source) is { } source && !(source.CanView(caller) && source.CanExport(caller, settings.RequireExportPermission)))
        {
            throw PlatformException.Forbidden($"You may not download {source.Name} data; ask for access to {export.Module ?? source.Library}");
        }

        if (!export.FileStored || files is null) throw PlatformException.Conflict($"{export.Number ?? export.Id}'s file wasn't kept; export the report again");
        var file = await files.ForExportAsync(export.Id, cancellationToken)
                   ?? throw PlatformException.Conflict($"{export.Number}'s file has expired; export the report again");
        return (export, file.Data);
    }

    /// <summary>Makes, logs and keeps an export file.</summary>
    public async Task<(ReportExport Export, ExportFile File)> ExportAsync(ExportRequest request, PlatformCaller caller, ExportContext context, CancellationToken cancellationToken)
    {
        var own = clientSettings is null ? null : await clientSettings.GetAsync(caller.ClientId, cancellationToken);
        var format = Format(string.IsNullOrWhiteSpace(request.Format) ? own?.DefaultFormat : request.Format);
        var keepDays = own?.RetentionDays ?? settings.KeepExportFilesDays;
        var protect = request.PasswordProtect == true || !string.IsNullOrEmpty(request.Password);
        if (protect)
        {
            if (!ExportFormats.Protectable.Contains(format))
            {
                throw PlatformException.Invalid($"Password protection is available for {string.Join(", ", ExportFormats.Protectable.Select(f => f.ToUpperInvariant()))} files; choose PDF or turn it off");
            }

            if (request.Password is not { Length: >= 6 and <= 64 }) throw PlatformException.Invalid("Give a password of 6 to 64 characters to protect the file");
        }

        if (request.From is { } f && request.To is { } t && t < f) throw PlatformException.Invalid("The date range ends before it starts");
        var options = new ExportOptions
        {
            IncludeCharts = request.IncludeCharts ?? true, IncludeSummary = request.IncludeSummary ?? true, Detailed = request.Detailed == true, PasswordProtected = protect
        };

        ReportDefinition definition;
        if (request.Query is not null) definition = reports.Draft(request.Query, caller);
        else if (!string.IsNullOrWhiteSpace(request.Report))
            definition = BsonSerializer.Deserialize<ReportDefinition>((await reports.GetAsync(request.Report.Trim(), caller, cancellationToken)).ToBson());
        else throw PlatformException.Invalid("Select a report");

        var parameters = new Dictionary<string, string?>(request.Parameters ?? [], StringComparer.OrdinalIgnoreCase);
        var plan = runner.Plan(definition);
        ApplyRange(definition, plan.Source, parameters, request.From, request.To, request.DateField);
        var summaryPlan = runner.Plan(definition);
        if (options.Detailed && summaryPlan.IsGrouped) Detail(definition, summaryPlan.Source);

        var document = DocumentFormats.Contains(format);
        var result = await runner.RunAsync(definition, parameters, caller,
            new RunOptions(Take: document ? Math.Max(1, settings.MaxDocumentRows) : null, Export: true), cancellationToken);
        var extras = Extras(definition, summaryPlan.Source, result, options, request.From, request.To);
        var (content, contentType, extension) = format switch
        {
            ExportFormats.Pdf => (ReportDocumentWriter.Pdf(extras, protect ? request.Password : null, own?.Watermark == true ? "CONFIDENTIAL" : null), "application/pdf", "pdf"),
            ExportFormats.Docx => (ReportDocumentWriter.Docx(extras), "application/vnd.openxmlformats-officedocument.wordprocessingml.document", "docx"),
            ExportFormats.Pptx => (ReportDocumentWriter.Pptx(extras), "application/vnd.openxmlformats-officedocument.presentationml.presentation", "pptx"),
            ExportFormats.Xlsx => (ReportFileWriter.Xlsx(result, definition.Name, options.IncludeSummary || options.IncludeCharts ? extras : null),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "xlsx"),
            _ => ReportFileWriter.Write(result, format, definition.Name)
        };

        if (request.Query is null) await reports.CountRunAsync(result.Report.Code, caller.ClientId, cancellationToken);
        var number = numbers is null || !context.KeepFile ? null : await numbers.ExportAsync(caller.ClientId, cancellationToken);
        var fileName = ReportFileWriter.FileName(number ?? result.Report.Code, extension, result.GeneratedAt);
        var keep = context.KeepFile && files is not null && keepDays > 0 && content.Length <= settings.KeepExportFileMaxMb * 1024L * 1024L;
        var export = new ReportExport
        {
            ClientId = caller.ClientId, TenantId = caller.TenantId, Number = number, ReportId = definition.Id, ReportCode = result.Report.Code,
            ReportName = definition.Name, Module = ReportService.ModuleOf(definition.Module, summaryPlan.Source), Source = result.Report.Source, Format = format,
            Channel = context.Channel, Parameters = result.Parameters.ToDictionary(), Rows = result.Rows.Count, Truncated = result.LimitReached || result.HasMore,
            TookMs = result.TookMs, ExportedBy = caller.Actor.Name, ExportedByKeys = caller.Actor.Keys.ToList(), IsService = caller.Actor.IsService,
            ExportedAt = result.GeneratedAt, IpAddress = context.Ip, CreatedAt = result.GeneratedAt, CreatedBy = caller.Actor.Name, Options = options,
            From = request.From, To = request.To, FileName = fileName, ContentType = contentType, Size = content.Length, FileStored = keep,
            FileExpiresAt = keep ? result.GeneratedAt.AddDays(keepDays) : null, SharedWith = context.SharedWith?.ToList() ?? [],
            ScheduleCode = context.ScheduleCode, ApiKeyId = context.ApiKeyId
        };
        await log.CreateAsync(export, cancellationToken);
        if (keep)
        {
            await files!.CreateAsync(new ReportFile
            {
                ClientId = caller.ClientId, ExportId = export.Id, Data = content, ExpiresAt = export.FileExpiresAt!.Value, CreatedAt = result.GeneratedAt
            }, cancellationToken);
        }

        return (export, new ExportFile(content, contentType, fileName, result.Rows.Count, result.LimitReached || (document && result.HasMore)));
    }

    /// <summary>
    /// Date Range: into the report's "from" / "to" date parameters when it has them (and no field is named), else as a
    /// filter on <paramref name="dateField"/> or the data source's date field.
    /// </summary>
    public static void ApplyRange(ReportDefinition definition, ReportSource source, Dictionary<string, string?> parameters, DateTime? from, DateTime? to, string? dateField)
    {
        if (from is null && to is null) return;
        static string Day(DateTime value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        bool HasDate(string name) => definition.Parameters.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && p.Type == ReportFieldTypes.Date);
        if (dateField is null && HasDate("from") && HasDate("to"))
        {
            if (from is { } start) parameters["from"] = Day(start);
            if (to is { } end) parameters["to"] = Day(end);
            return;
        }

        var field = source.Field(dateField ?? source.DateField);
        if (field is null || field.Type != ReportFieldTypes.Date)
        {
            throw PlatformException.Invalid(dateField is null
                ? $"{source.Name} has no date to apply a date range to"
                : $"'{dateField}' is not a date field of {source.Name}");
        }

        if (from is { } a) definition.Filters.Add(new ReportFilter { Field = field.Key, Operator = ReportOperators.GreaterOrEqual, Value = Day(a) });
        if (to is { } b) definition.Filters.Add(new ReportFilter { Field = field.Key, Operator = ReportOperators.LessOrEqual, Value = Day(b) });
    }

    /// <summary>"Export All Data (Detailed)": the rows behind the totals, with the report's columns or the source's main fields.</summary>
    internal static void Detail(ReportDefinition definition, ReportSource source)
    {
        var groupKeys = definition.GroupBy.Select(g => g.Split(':')[0]).ToList();
        definition.GroupBy = [];
        definition.Measures = [];
        definition.Chart = null;
        definition.ReportType = null;
        if (definition.Columns.Count == 0)
        {
            definition.Columns = groupKeys.Concat(source.Fields.Where(x => !x.IsList).Select(x => x.Key)).Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(ReportDefinitions.MaxColumns).Select(k => new ReportColumn { Field = k }).ToList();
        }

        definition.Sort = definition.Sort.Where(s => source.Field(s.Field) is not null).ToList();
    }

    /// <summary>The title, summary block and chart of a document export.</summary>
    private static ReportDocument Extras(ReportDefinition definition, ReportSource source, ReportResult result, ExportOptions options, DateTime? from, DateTime? to)
    {
        var zone = ReportText.Zone(result.TimeZone).Zone;
        var summary = new List<(string, string)>();
        var groups = result.Columns.Where(c => c.Role == "group").ToList();
        var measures = result.Columns.Where(c => c.Role == "measure").ToList();
        var period = from is null && to is null ? null : $"{from?.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) ?? "…"} – {to?.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) ?? "…"}";
        if (options.IncludeSummary)
        {
            summary.Add(("Report", $"{result.Report.Code} · {definition.Name}"));
            summary.Add(("Module", ReportService.ModuleOf(definition.Module, source)));
            summary.Add(("Data", source.Name));
            if (period is not null) summary.Add(("Date range", period));
            summary.Add(("Rows", result.Rows.Count.ToString("#,0", CultureInfo.InvariantCulture) + (result.LimitReached || result.HasMore ? " (more rows exist; see Excel or CSV)" : "")));
            foreach (var measure in measures.Where(m => m.Type == ReportFieldTypes.Number))
            {
                var values = result.Rows.Select(r => r.GetValueOrDefault(measure.Key)).OfType<IConvertible>().Select(v => v.ToDouble(CultureInfo.InvariantCulture)).ToList();
                if (values.Count > 0 && (measure.Key.StartsWith("count", StringComparison.OrdinalIgnoreCase) || measure.Key.StartsWith("sum", StringComparison.OrdinalIgnoreCase)))
                {
                    summary.Add(($"Total {measure.Label}", values.Sum().ToString("#,0.##", CultureInfo.InvariantCulture)));
                }
            }

            foreach (var (name, value) in result.Parameters) summary.Add(($"Parameter {name}", value));
            summary.Add(("Generated", TimeZoneInfo.ConvertTimeFromUtc(result.GeneratedAt, zone).ToString("dd MMM yyyy HH:mm", CultureInfo.InvariantCulture) + $" ({result.TimeZone})"));
        }

        var chart = new List<ReportChartBar>();
        string? chartTitle = null;
        if (options.IncludeCharts && groups.Count > 0 && measures.Count > 0)
        {
            var x = groups[0];
            var y = measures.FirstOrDefault(m => definition.Chart?.Y?.Contains(m.Key) == true) ?? measures[0];
            chartTitle = $"{y.Label} by {x.Label}";
            foreach (var row in result.Rows.Take(20))
            {
                var value = row.GetValueOrDefault(y.Key) is IConvertible v ? v.ToDouble(CultureInfo.InvariantCulture) : 0;
                chart.Add(new ReportChartBar(ReportFileWriter.Format(row.GetValueOrDefault(x.Key), zone) is { Length: > 0 } label ? label : "(none)", value));
            }
        }

        var rows = result.Rows.Select(r => result.Columns.Select(c => ReportFileWriter.Format(r.GetValueOrDefault(c.Key), zone)).ToArray()).ToList();
        var note = result.LimitReached || result.HasMore ? $"Showing the first {rows.Count:#,0} rows. Export to Excel or CSV for every row." : null;
        var subtitle = string.Join(" · ", new[] { ReportService.ModuleOf(definition.Module, source), source.Name, period }.Where(s => !string.IsNullOrEmpty(s)));
        return new ReportDocument(definition.Name, subtitle, summary, chartTitle, chart, result.Columns.Select(c => c.Label).ToList(), rows, note, result.GeneratedAt);
    }

    private async Task<ApiPage> PageAsync(
        Func<Task<ReportDefinition>> load, int? page, int? pageSize, bool includeTotal, IReadOnlyDictionary<string, string?>? parameters, PlatformCaller caller,
        string? ip, string? apiKeyId, CancellationToken cancellationToken)
    {
        var number = page ?? 1;
        if (number < 1) throw PlatformException.Invalid("page starts at 1");
        var size = pageSize ?? Math.Min(100, settings.ApiMaxPageSize);
        if (size < 1 || size > settings.ApiMaxPageSize) throw PlatformException.Invalid($"pageSize is 1 to {settings.ApiMaxPageSize}");

        var definition = await load();
        if (number == 1 && definition.Id is not null) await reports.CountRunAsync(definition.Code, caller.ClientId, cancellationToken);
        var result = await runner.RunAsync(definition, parameters, caller,
            new RunOptions((int)Math.Min(int.MaxValue, (long)(number - 1) * size), size, includeTotal, IncludeId: true, Export: true), cancellationToken);
        await log.CreateAsync(new ReportExport
        {
            ClientId = caller.ClientId, TenantId = caller.TenantId, ReportId = definition.Id, ReportCode = result.Report.Code, ReportName = definition.Name,
            Source = result.Report.Source, Format = ExportFormats.Json, Channel = ExportChannels.Api, Parameters = result.Parameters.ToDictionary(), Rows = result.Rows.Count,
            Truncated = result.LimitReached, Page = number, TookMs = result.TookMs, ExportedBy = caller.Actor.Name, ExportedByKeys = caller.Actor.Keys.ToList(),
            IsService = caller.Actor.IsService, ExportedAt = result.GeneratedAt, IpAddress = ip, CreatedAt = result.GeneratedAt, CreatedBy = caller.Actor.Name,
            ApiKeyId = apiKeyId
        }, cancellationToken);
        return new ApiPage(result.Report, result.Columns, result.Rows, number, size, result.HasMore, result.LimitReached, result.Total, result.Parameters,
            result.TimeZone, result.GeneratedAt);
    }

    private static string Format(string? format) =>
        string.IsNullOrWhiteSpace(format) ? ExportFormats.Csv
            : ExportFormats.Parse(format) ?? throw PlatformException.Invalid($"Format is one of {string.Join(", ", ExportFormats.Cards.Select(c => c.Label))} or JSON");
}
