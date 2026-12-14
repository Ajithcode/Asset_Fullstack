using A360.Security;

namespace A360.SharedPlatform.Api.ReportingEngine.ExportApi;

public sealed record ExportFile(byte[] Content, string ContentType, string FileName, int Rows, bool LimitReached);

/// <summary>One page of a report through the export API.</summary>
public sealed record ApiPage(
    ReportRef Report, IReadOnlyList<ReportResultColumn> Columns, IReadOnlyList<Dictionary<string, object?>> Rows, int Page, int PageSize, bool HasMore,
    bool LimitReached, long? Total, IReadOnlyDictionary<string, string> Parameters, string TimeZone, DateTime GeneratedAt);

/// <summary>
/// Taking data out: files (CSV, Excel, JSON) and pages for other systems (BI tools, ERP, data warehouse). Needs the
/// data's module "export" permission (setting RequireExportPermission); every export is logged.
/// </summary>
public sealed class ExportService(
    ReportService reports,
    ReportRunner runner,
    ReportExportRepository log,
    ReportingEngineSettings settings)
{
    public Task<ExportFile> ReportFileAsync(
        string idOrCode, string? format, IReadOnlyDictionary<string, string?>? parameters, PlatformCaller caller, string? ip, CancellationToken cancellationToken) =>
        FileAsync(() => reports.GetAsync(idOrCode, caller, cancellationToken), format, parameters, caller, ip, cancellationToken);

    public Task<ExportFile> QueryFileAsync(
        SaveReportCommand query, string? format, IReadOnlyDictionary<string, string?>? parameters, PlatformCaller caller, string? ip, CancellationToken cancellationToken) =>
        FileAsync(() => Task.FromResult(reports.Draft(query, caller)), format, parameters, caller, ip, cancellationToken);

    public Task<ApiPage> ReportPageAsync(
        string idOrCode, int? page, int? pageSize, bool includeTotal, IReadOnlyDictionary<string, string?>? parameters, PlatformCaller caller, string? ip,
        CancellationToken cancellationToken) =>
        PageAsync(() => reports.GetAsync(idOrCode, caller, cancellationToken), page, pageSize, includeTotal, parameters, caller, ip, cancellationToken);

    public Task<ApiPage> QueryPageAsync(
        SaveReportCommand query, int? page, int? pageSize, bool includeTotal, IReadOnlyDictionary<string, string?>? parameters, PlatformCaller caller, string? ip,
        CancellationToken cancellationToken) =>
        PageAsync(() => Task.FromResult(reports.Draft(query, caller)), page, pageSize, includeTotal, parameters, caller, ip, cancellationToken);

    /// <summary>The caller's own exports; everyone's of the client with the Shared Platform Services view permission (unless <paramref name="mine"/>).</summary>
    public Task<IReadOnlyList<ReportExport>> HistoryAsync(
        bool mine, string? report, string? channel, DateTime? from, DateTime? to, int? limit, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var everyone = !mine && (caller.Actor.FullAccess || caller.Allows(A360Actions.View));
        return log.SearchAsync(caller.ClientId, everyone ? null : caller.Actor.Keys, report, channel, from, to, limit ?? 200, cancellationToken);
    }

    private async Task<ExportFile> FileAsync(
        Func<Task<ReportDefinition>> load, string? format, IReadOnlyDictionary<string, string?>? parameters, PlatformCaller caller, string? ip,
        CancellationToken cancellationToken)
    {
        var chosen = Format(format);
        var definition = await load();
        var result = await runner.RunAsync(definition, parameters, caller, new RunOptions(Export: true), cancellationToken);
        var (content, contentType, extension) = ReportFileWriter.Write(result, chosen, definition.Name);
        await LogAsync(definition, result, chosen, ExportChannels.Download, null, caller, ip, cancellationToken);
        return new ExportFile(content, contentType, ReportFileWriter.FileName(result.Report.Code, extension, result.GeneratedAt), result.Rows.Count, result.LimitReached);
    }

    private async Task<ApiPage> PageAsync(
        Func<Task<ReportDefinition>> load, int? page, int? pageSize, bool includeTotal, IReadOnlyDictionary<string, string?>? parameters, PlatformCaller caller,
        string? ip, CancellationToken cancellationToken)
    {
        var number = page ?? 1;
        if (number < 1) throw PlatformException.Invalid("page starts at 1");
        var size = pageSize ?? Math.Min(100, settings.ApiMaxPageSize);
        if (size < 1 || size > settings.ApiMaxPageSize) throw PlatformException.Invalid($"pageSize is 1 to {settings.ApiMaxPageSize}");

        var definition = await load();
        var result = await runner.RunAsync(definition, parameters, caller,
            new RunOptions((int)Math.Min(int.MaxValue, (long)(number - 1) * size), size, includeTotal, IncludeId: true, Export: true), cancellationToken);
        await LogAsync(definition, result, ExportFormats.Json, ExportChannels.Api, number, caller, ip, cancellationToken);
        return new ApiPage(result.Report, result.Columns, result.Rows, number, size, result.HasMore, result.LimitReached, result.Total, result.Parameters,
            result.TimeZone, result.GeneratedAt);
    }

    private Task LogAsync(
        ReportDefinition definition, ReportResult result, string format, string channel, int? page, PlatformCaller caller, string? ip, CancellationToken cancellationToken) =>
        log.CreateAsync(new ReportExport
        {
            ClientId = caller.ClientId, TenantId = caller.TenantId, ReportId = definition.Id, ReportCode = result.Report.Code, ReportName = definition.Name,
            Source = result.Report.Source, Format = format, Channel = channel, Parameters = result.Parameters.ToDictionary(), Rows = result.Rows.Count,
            Truncated = result.LimitReached, Page = page, TookMs = result.TookMs, ExportedBy = caller.Actor.Name, ExportedByKeys = caller.Actor.Keys.ToList(),
            IsService = caller.Actor.IsService, ExportedAt = result.GeneratedAt, IpAddress = ip, CreatedAt = result.GeneratedAt, CreatedBy = caller.Actor.Name
        }, cancellationToken);

    private static string Format(string? format) =>
        string.IsNullOrWhiteSpace(format) ? ExportFormats.Csv
            : ReportText.Pick(format, ExportFormats.All) ?? throw PlatformException.Invalid($"format is one of {string.Join(", ", ExportFormats.All)}");
}
