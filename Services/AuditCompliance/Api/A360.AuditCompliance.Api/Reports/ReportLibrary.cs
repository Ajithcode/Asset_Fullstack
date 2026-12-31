using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.ComplianceManagement.Shared;
using A360.AuditCompliance.Domain.Reports;
using A360.AuditCompliance.Repository.Reports;
using A360.Repository.Repositories;

namespace A360.AuditCompliance.Api.Reports;

/// <summary>Finds and makes reports. A report holds what its maker could see, so people limited to some sites or categories only get their own.</summary>
public sealed class ReportLibrary(ComplianceStore<ComplianceReport> store, ReportData data, ReportContentRepository contents)
{
    /// <summary>MongoDB holds at most 16 MB in one record.</summary>
    private const int MaxBytes = 15 * 1024 * 1024;

    public ComplianceStore<ComplianceReport> Store => store;

    private bool Sees(ComplianceReport report) => !store.Caller.IsLimited || report.LimitedTo == store.Caller.UserName;

    public async Task<List<ComplianceReport>> ListAsync(CancellationToken cancellationToken) => (await store.ListAsync(cancellationToken)).FindAll(Sees);

    public async Task<ComplianceReport> GetAsync(string key, CancellationToken cancellationToken) =>
        await store.GetAsync(key, cancellationToken) is var report && Sees(report) ? report : throw AuditProblem.NotFound($"There is no record {key}.");

    public async Task CreateAsync(ComplianceReport report, CancellationToken cancellationToken)
    {
        if (store.Caller.IsLimited)
        {
            report.LimitedTo = store.Caller.UserName;
            // One of the maker's own sites, since a record without one counts as the whole company's.
            if (store.Caller.Access.Scope?.Sites is { Count: > 0 } sites) report.SiteId = report.SiteName = sites.First();
        }

        await RunAsync(report, cancellationToken);
        try
        {
            await store.AddAsync(report, await store.NumberAsync("audit_compliance.report", "RPT-", 4, cancellationToken), "Generated", cancellationToken);
        }
        catch
        {
            await contents.DeleteAsync(report.ContentId, CancellationToken.None);
            throw;
        }
    }

    /// <summary>Makes the report again with today's records. A run that was due is done with that, and the next one follows from the frequency.</summary>
    public async Task GenerateAsync(ComplianceReport report, CancellationToken cancellationToken)
    {
        if (report.LimitedTo is { } maker && maker != store.Caller.UserName)
            throw AuditProblem.Conflict($"This report only has what {maker} may see. Only they can generate it again; generate a new one instead.");
        var before = report.ContentId;
        await RunAsync(report, cancellationToken);
        report.Status = ReportRules.Generated;
        var today = store.Clock.Today;
        if (report is { Schedule: { } frequency, FirstDue: { } first, NextDue: { } due } && due <= today) report.NextDue = ReportRules.NextRun(first, frequency, today);
        try
        {
            await store.SaveAsync(report, "Generated", cancellationToken);
        }
        catch
        {
            await contents.DeleteAsync(report.ContentId, CancellationToken.None);
            throw;
        }

        await contents.DeleteAsync(before, CancellationToken.None);
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        var report = await GetAsync(key, cancellationToken);
        await store.DeleteAsync(report.Id, cancellationToken);
        await contents.DeleteAsync(report.ContentId, CancellationToken.None);
    }

    public async Task<ReportTable> TableAsync(ComplianceReport report, CancellationToken cancellationToken) =>
        await contents.GetAsync(report.ContentId, cancellationToken) is { } content ? ReportFiles.Unpack(content.Data) : throw AuditProblem.Conflict("The file of this report is gone. Generate it again.");

    private async Task RunAsync(ComplianceReport report, CancellationToken cancellationToken)
    {
        var figures = await data.LoadAsync(report.Group, report.From, report.To, cancellationToken);
        var months = ReportData.MonthsOf(report.To, store.Clock.Today);
        int Of(Outcome outcome) => figures.Items.Count(i => i.Outcome == outcome);
        (report.Compliant, report.InProgress, report.NonCompliant, report.NotApplicable) = (Of(Outcome.Compliant), Of(Outcome.InProgress), Of(Outcome.NonCompliant), Of(Outcome.NotApplicable));
        report.Trend = [.. months.Select(m => new ReportMonth { Month = m.ToString("yyyy-MM"), Percent = ReportFiles.PercentIn(figures, m) })];
        report.GeneratedAt = store.Clock.UtcNow;
        report.LastGenerated = store.Clock.Today;
        var content = new ReportContent { Id = MongoObjectId.Create(), Data = ReportFiles.Pack(ReportFiles.Table(report.Type, figures, months)) };
        if (content.Data.Length > MaxBytes) throw AuditProblem.Invalid("From", "The report is too large to keep. Choose a shorter period or the type Summary.");
        await contents.AddAsync(content, cancellationToken);
        report.ContentId = content.Id;
    }
}
