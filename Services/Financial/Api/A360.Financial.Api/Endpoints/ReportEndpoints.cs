using A360.Domain.Entities;
using A360.Financial.Api.Registers;
using A360.Financial.Api.Reports;
using A360.Financial.Domain.Entities;
using A360.Financial.Repository.Repositories;
using A360.Repository.Activity;
using MimeKit;
using static A360.Financial.Api.Endpoints.EndpointSupport;

namespace A360.Financial.Api.Endpoints;

/// <param name="Slug">The screen whose register the report shows; financial-reports for the cost overview.</param>
/// <param name="Columns">Custom report: only these columns.</param>
/// <param name="Keys">Only these rows, in this order: what the screen shows after its search and filters.</param>
/// <param name="GroupBy">Totals per value of this text column instead of the rows.</param>
/// <param name="Year">One year of the replacement plan.</param>
public sealed record RunReportRequest(
    string? Name, string? Slug, string? Format, string? Site, string? From, string? To, string? Period, string? AsOf, List<string>? Columns,
    List<string>? Keys = null, string? GroupBy = null, int? Year = null);

/// <param name="Recipients">Email addresses.</param>
/// <param name="Start">Date of the first run, yyyy-MM-dd.</param>
public sealed record ScheduleReportRequest(string? Name, string? Slug, string? Format, string? Frequency, List<string>? Recipients, string? Start, string? Site);

/// <summary>Financial Reports: generate, history with the files as they were, and schedules sent by email.</summary>
public static class ReportEndpoints
{
    private const int MaxRecipients = 50;

    /// <summary>Scheduled reports go out early in the day (UTC).</summary>
    private const int RunHour = 6;

    /// <summary>The names on the Available Reports list and what they show.</summary>
    private static readonly (string Name, string Slug)[] Standard =
    [
        ("Asset Financial Summary", RegisterCatalog.NetBookValue), ("Maintenance Cost Report", RegisterCatalog.MaintenanceCost), ("Spare Parts Cost Report", RegisterCatalog.SparePartsCosts),
        ("Labor Cost Report", RegisterCatalog.LaborCost), ("Energy Cost Report", RegisterCatalog.EnergyCost), ("Downtime Cost Report", RegisterCatalog.DowntimeCost),
        ("Depreciation & Book Value Report", RegisterCatalog.AccumulatedDepreciation), ("Disposal & Gain/Loss Report", RegisterCatalog.DisposalValue),
        ("TCO Report", RegisterCatalog.Tco), ("Budget vs. Actual Report", RegisterCatalog.Budget)
    ];

    public static void MapFinancialReportEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/financial/reports").WithTags("FinancialReports");
        group.MapGet("/available", () => Results.Ok(Standard.Select(r => new { r.Name, r.Slug }))).WithName("GetAvailableFinancialReports");
        group.MapGet("/runs", GetRunsAsync).WithName("GetFinancialReportRuns");
        group.MapPost("/runs", RunAsync).WithName("RunFinancialReport");
        group.MapGet("/runs/{id}/file", DownloadAsync).WithName("DownloadFinancialReport");
        group.MapGet("/runs/{id}/preview", PreviewAsync).WithName("PreviewFinancialReport");
        group.MapGet("/schedules", GetSchedulesAsync).WithName("GetFinancialReportSchedules");
        group.MapPost("/schedules", AddScheduleAsync).WithName("AddFinancialReportSchedule");
        group.MapDelete("/schedules/{id}", RemoveScheduleAsync).WithName("DeleteFinancialReportSchedule");
    }

    private static object Response(FinancialReportRun x) => new
    {
        x.Id, x.Name, x.Slug, x.Period, x.Format, GeneratedOn = x.CreatedAt, GeneratedBy = x.CreatedBy, x.RecordCount, x.Status, x.Error, x.FileName, x.Recipients, Scheduled = x.ScheduleId is not null
    };

    private static object Response(FinancialReportSchedule x) => new { x.Id, x.Name, x.Slug, x.Frequency, x.Recipients, x.Format, x.Start, x.NextRun, x.Site, x.CreatedBy };

    private static (string Name, string Slug, string Format) Check(string? name, string? slug, string? format, Dictionary<string, string[]> errors)
    {
        var title = name?.Trim() ?? string.Empty;
        if (title.Length is 0 or > 150) errors["name"] = ["Give the report a name of at most 150 characters"];
        var target = string.IsNullOrWhiteSpace(slug) ? Standard.FirstOrDefault(r => r.Name.Equals(title, StringComparison.OrdinalIgnoreCase)).Slug : slug.Trim().ToLowerInvariant();
        if (target is null || (RegisterCatalog.Find(target) is null && target != RegisterCatalog.Reports)) errors["slug"] = ["Choose the screen the report is about"];
        var type = (format ?? "PDF").Trim().ToUpperInvariant();
        if (!ReportFiles.Formats.Contains(type)) errors["format"] = [$"Choose one of: {string.Join(", ", ReportFiles.Formats)}"];
        return (title, target ?? string.Empty, type);
    }

    /// <summary>Someone limited to some sites sees only their own: others' reports may show more.</summary>
    private static bool MaySee(FinancialCaller caller, string? createdBy) => !caller.IsLimited || (createdBy is not null && createdBy == caller.UserName);

    private static async Task<IResult> GetRunsAsync(string? from, string? to, int? limit, FinancialCallerAccessor callers, IFinancialReportRepository reports, CancellationToken cancellationToken)
    {
        if (await callers.GetAsync(cancellationToken) is not { } caller) return AccessUnknown;
        var errors = new Dictionary<string, string[]>();
        var (start, end) = (Date(from, "from", errors), Date(to, "to", errors));
        if (errors.Count > 0) return Results.ValidationProblem(errors);
        var runs = await reports.GetRunsAsync(caller.ClientId, start, end?.AddDays(1), Math.Clamp(limit ?? 100, 1, 500), cancellationToken);
        return Results.Ok(runs.Where(r => MaySee(caller, r.CreatedBy)).Select(Response));
    }

    private static async Task<IResult> RunAsync(
        RunReportRequest request, FinancialCallerAccessor callers, ReportRunner runner, IEventLogger events, CancellationToken cancellationToken)
    {
        if (await callers.GetAsync(cancellationToken) is not { } caller) return AccessUnknown;
        var errors = new Dictionary<string, string[]>();
        var (name, slug, format) = Check(request.Name, request.Slug, request.Format, errors);
        var (period, wrong) = Period(slug, request.From, request.To, request.Period);
        foreach (var (field, messages) in wrong ?? []) errors[field] = messages;
        var asOf = AsOf(request.AsOf, errors);
        if (request.Columns is { Count: > 0 } columns && RegisterCatalog.Find(slug) is { } definition && columns.All(c => definition.Find(c ?? string.Empty) is null)) errors["columns"] = ["Choose at least one column of the register"];
        if (request.GroupBy is not null && RegisterCatalog.Find(slug)?.Find(request.GroupBy) is not { Type: FieldType.Text }) errors["groupBy"] = ["Name a text column to group by"];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var run = await runner.RunAsync(name, slug, format, caller.Scope(request.Site), period!, asOf, request.Columns, caller.UserName, caller.TenantId,
            new ReportSelection(request.Keys, request.GroupBy, request.Year), cancellationToken);
        await events.LogDetailedAsync("FinancialReport", run.Id, run.Name, EventAction.Exported, $"{run.Format}, {run.Period}, {run.RecordCount} records", cancellationToken);
        return Results.Created($"/api/financial/reports/runs/{run.Id}/file", Response(run));
    }

    private static async Task<IResult> DownloadAsync(string id, FinancialCallerAccessor callers, IFinancialReportRepository reports, CancellationToken cancellationToken)
    {
        if (await callers.GetAsync(cancellationToken) is not { } caller) return AccessUnknown;
        return await reports.GetRunAsync(id, caller.ClientId, cancellationToken) is { Content: { } content } run && MaySee(caller, run.CreatedBy)
            ? Results.File(content, run.ContentType, run.FileName)
            : Results.NotFound(new { message = "The report was not found or has no file." });
    }

    private static async Task<IResult> PreviewAsync(string id, FinancialCallerAccessor callers, IFinancialReportRepository reports, CancellationToken cancellationToken)
    {
        if (await callers.GetAsync(cancellationToken) is not { } caller) return AccessUnknown;
        return await reports.GetRunAsync(id, caller.ClientId, cancellationToken) is { } run && MaySee(caller, run.CreatedBy)
            ? Results.Ok(new { Columns = run.PreviewColumns, Rows = run.PreviewRows, run.RecordCount })
            : Results.NotFound(new { message = "The report was not found." });
    }

    private static async Task<IResult> GetSchedulesAsync(FinancialCallerAccessor callers, IFinancialReportRepository reports, CancellationToken cancellationToken)
    {
        if (await callers.GetAsync(cancellationToken) is not { } caller) return AccessUnknown;
        return Results.Ok((await reports.GetSchedulesAsync(caller.ClientId, cancellationToken)).Where(s => MaySee(caller, s.CreatedBy)).Select(Response));
    }

    private static async Task<IResult> AddScheduleAsync(
        ScheduleReportRequest request, FinancialCallerAccessor callers, IFinancialReportRepository reports, IEventLogger events, CancellationToken cancellationToken)
    {
        if (await callers.GetAsync(cancellationToken) is not { } caller) return AccessUnknown;
        var errors = new Dictionary<string, string[]>();
        var (name, slug, format) = Check(request.Name, request.Slug, request.Format, errors);
        var frequency = ReportFrequencies.All.FirstOrDefault(f => f.Equals(request.Frequency?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (frequency is null) errors["frequency"] = [$"Choose one of: {string.Join(", ", ReportFrequencies.All)}"];
        // The form has one text box, so "a@x.com, b@x.com" is accepted too.
        var recipients = (request.Recipients ?? []).SelectMany(r => (r ?? string.Empty).Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (recipients.Count is 0 or > MaxRecipients || recipients.Any(r => !MailboxAddress.TryParse(r, out var address) || address.Address != r || !r[(r.IndexOf('@') + 1)..].Contains('.') || !r.Contains('@')))
        {
            errors["recipients"] = [$"Give 1 to {MaxRecipients} email addresses"];
        }

        var start = Date(request.Start, "start", errors);
        if (start is null && !errors.ContainsKey("start")) errors["start"] = ["Give the date of the first run"];
        if (start < DateTime.UtcNow.Date) errors["start"] = ["The first run can't be in the past"];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var scope = caller.Scope(request.Site);
        var first = start!.Value.AddHours(RunHour);
        var schedule = new FinancialReportSchedule
        {
            Name = name, Slug = slug, Format = format, Frequency = frequency!, Recipients = recipients, Start = first, NextRun = first, Site = scope.Site,
            AllowedSites = scope.AllowedSites?.ToList(), AllowedCategories = scope.AllowedCategories?.ToList(), ClientId = caller.ClientId, TenantId = caller.TenantId,
            CreatedAt = DateTime.UtcNow, CreatedBy = caller.UserName, Status = "Active"
        };
        await reports.AddScheduleAsync(schedule, cancellationToken);
        await events.LogDetailedAsync("FinancialReportSchedule", schedule.Id, schedule.Name, EventAction.Created, $"{schedule.Frequency} to {string.Join(", ", recipients)}", cancellationToken);
        return Results.Created($"/api/financial/reports/schedules/{schedule.Id}", Response(schedule));
    }

    private static async Task<IResult> RemoveScheduleAsync(string id, FinancialCallerAccessor callers, IFinancialReportRepository reports, IEventLogger events, CancellationToken cancellationToken)
    {
        if (await callers.GetAsync(cancellationToken) is not { } caller) return AccessUnknown;
        var schedule = (await reports.GetSchedulesAsync(caller.ClientId, cancellationToken)).FirstOrDefault(s => s.Id == id);
        if (schedule is null || !MaySee(caller, schedule.CreatedBy) || await reports.RemoveScheduleAsync(id, caller.ClientId, caller.UserName, cancellationToken) is null)
        {
            return Results.NotFound(new { message = "Schedule not found." });
        }

        await events.LogAsync("FinancialReportSchedule", schedule.Id, schedule.Name, EventAction.Deleted, cancellationToken);
        return Results.NoContent();
    }
}
