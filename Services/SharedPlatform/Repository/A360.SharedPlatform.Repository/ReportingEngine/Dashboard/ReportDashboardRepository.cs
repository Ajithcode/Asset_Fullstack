using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.ReportingEngine.Dashboard;

public sealed class ReportDashboardRepository(IMongoDatabase database)
    : ReportCatalogRepository<ReportDashboard>(database.GetCollection<ReportDashboard>(CollectionName), "ux_platform_report_dashboard_code")
{
    public const string CollectionName = "platform_report_dashboards";

    /// <summary>The client's dashboards showing a report (to warn before the report is deleted).</summary>
    public async Task<IReadOnlyList<ReportDashboard>> UsingReportAsync(string reportCode, string? clientId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Eq("widgets.report_code", reportCode)).Limit(50).ToListAsync(cancellationToken);
}
