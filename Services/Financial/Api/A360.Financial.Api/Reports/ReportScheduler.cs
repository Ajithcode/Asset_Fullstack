using A360.Financial.Api.Ledger;
using A360.Financial.Domain.Entities;
using A360.Financial.Repository.Repositories;

namespace A360.Financial.Api.Reports;

public static class ReportFrequencies
{
    public static readonly string[] All = ["Daily", "Weekly", "Monthly", "Quarterly"];

    /// <summary>Counted from the first run, so a schedule of the 31st comes back to it after a shorter month.</summary>
    public static DateTime Occurrence(DateTime start, string frequency, int number) => frequency switch
    {
        "Daily" => start.AddDays(number),
        "Weekly" => start.AddDays(7 * number),
        "Monthly" => start.AddMonths(number),
        _ => start.AddMonths(3 * number)
    };

    /// <summary>The first run after <paramref name="after"/>. Runs missed while the service was down are not repeated.</summary>
    public static DateTime Next(DateTime start, string frequency, DateTime after)
    {
        if (start > after) return start;
        var days = (after - start).TotalDays;
        var number = (int)(days / (frequency switch { "Daily" => 1, "Weekly" => 7, "Monthly" => 31, _ => 92 }));
        while (Occurrence(start, frequency, number) <= after) number++;
        return Occurrence(start, frequency, number);
    }

    /// <summary>What a run covers: the day, week, month or quarter before it.</summary>
    public static LedgerPeriod Covered(DateTime run, string frequency)
    {
        var before = run.Date;
        var from = Occurrence(before, frequency, -1);
        return new LedgerPeriod(from, before, $"{from:yyyy-MM-dd} to {before.AddDays(-1):yyyy-MM-dd}");
    }
}

/// <summary>Makes a report, keeps it in the history and, for a schedule, emails it.</summary>
public sealed class ReportRunner(LedgerLoader loader, IFinancialReportRepository reports, IFinancialReportMailer mailer, ILogger<ReportRunner> logger)
{
    /// <summary>MongoDB holds at most 16 MB in one record.</summary>
    private const int MaxFileBytes = 15 * 1024 * 1024;

    public async Task<FinancialReportRun> RunAsync(
        string name, string slug, string format, LedgerScope scope, LedgerPeriod period, DateTime? asOf, IReadOnlyCollection<string>? columns, string? by, string? tenantId,
        ReportSelection? selection, CancellationToken cancellationToken)
    {
        var (file, table, _) = await BuildAsync(name, slug, format, scope, period, asOf, columns, selection, cancellationToken);
        var run = NewRun(name, slug, format, scope, table.Details[0].Value, by, tenantId, "Completed");
        Attach(run, file, table);
        await reports.AddRunAsync(run, cancellationToken);
        return run;
    }

    public async Task RunScheduleAsync(FinancialReportSchedule schedule, DateTime due, CancellationToken cancellationToken)
    {
        var period = ReportFrequencies.Covered(due, schedule.Frequency);
        var scope = new LedgerScope(schedule.ClientId, schedule.Site, schedule.AllowedSites, schedule.AllowedCategories);
        var run = NewRun(schedule.Name, schedule.Slug, schedule.Format, scope, period.Label, schedule.CreatedBy, schedule.TenantId, "Sent");
        (run.ScheduleId, run.Recipients) = (schedule.Id, schedule.Recipients);
        try
        {
            var (file, table, currency) = await BuildAsync(schedule.Name, schedule.Slug, schedule.Format, scope, period, period.Before!.Value.AddTicks(-1), null, null, cancellationToken);
            Attach(run, file, table);
            await mailer.SendAsync(schedule.Recipients, $"{schedule.Name} ({period.Label})",
                $"The scheduled report {schedule.Name} is attached.\n\nPeriod: {period.Label}\nCurrency: {currency}\nRecords: {table.Rows.Count}\n\nSent automatically by Asset360 Financial.", file, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Scheduled financial report {Schedule} was not sent", schedule.Id);
            (run.Status, run.Error) = ("Failed", exception.Message);
        }

        await reports.AddRunAsync(run, CancellationToken.None);
    }

    private async Task<(ReportFile File, ReportTable Table, string Currency)> BuildAsync(
        string name, string slug, string format, LedgerScope scope, LedgerPeriod period, DateTime? asOf, IReadOnlyCollection<string>? columns,
        ReportSelection? selection, CancellationToken cancellationToken)
    {
        var ledger = await loader.LoadAsync(slug, scope, period, asOf, cancellationToken);
        var sites = scope.Site ?? (scope.AllowedSites is { } allowed ? string.Join(", ", allowed) : "All");
        var table = ReportFiles.Table(ledger, name, slug, columns, sites, selection);
        var file = ReportFiles.Build(table, format, ReportFiles.FileName(name, ledger.Now));
        return (file, table, ledger.Rates.Currency);
    }

    private static FinancialReportRun NewRun(string name, string slug, string format, LedgerScope scope, string period, string? by, string? tenantId, string status) => new()
    {
        Name = name, Slug = slug, Format = format, Period = period, Sites = scope.Site is { } site ? [site] : scope.AllowedSites?.ToList() ?? [], ClientId = scope.ClientId,
        TenantId = tenantId, CreatedAt = DateTime.UtcNow, CreatedBy = by, Status = status
    };

    private static void Attach(FinancialReportRun run, ReportFile file, ReportTable table)
    {
        (run.RecordCount, run.FileName, run.ContentType) = (table.Rows.Count, file.FileName, file.ContentType);
        (run.PreviewColumns, run.PreviewRows) = ReportFiles.Preview(table);
        if (file.Content.Length <= MaxFileBytes) run.Content = file.Content;
        else run.Error = "The file was too large to keep.";
    }
}

/// <summary>Looks every minute for schedules that are due.</summary>
public sealed class ReportScheduleWorker(IServiceScopeFactory scopes, ILogger<ReportScheduleWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await RunDueAsync(scopes, DateTime.UtcNow, stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "The check for due financial reports failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public static async Task<int> RunDueAsync(IServiceScopeFactory scopes, DateTime now, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var reports = scope.ServiceProvider.GetRequiredService<IFinancialReportRepository>();
        var runner = scope.ServiceProvider.GetRequiredService<ReportRunner>();
        var done = 0;
        foreach (var schedule in await reports.GetDueAsync(now, 20, cancellationToken))
        {
            var due = schedule.NextRun;
            if (!await reports.TryClaimAsync(schedule, ReportFrequencies.Next(schedule.Start, schedule.Frequency, now), cancellationToken)) continue; // another instance has it
            await runner.RunScheduleAsync(schedule, due, cancellationToken);
            done++;
        }

        return done;
    }
}
