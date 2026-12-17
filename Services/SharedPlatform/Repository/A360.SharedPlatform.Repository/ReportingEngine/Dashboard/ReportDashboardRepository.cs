using A360.Repository.Repositories;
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

public sealed class LibraryWidgetRepository(IMongoDatabase database)
    : ReportCatalogRepository<LibraryWidget>(database.GetCollection<LibraryWidget>(CollectionName), "ux_platform_report_widget_code")
{
    public const string CollectionName = "platform_report_widgets";
}

public sealed class ReportKpiRepository(IMongoDatabase database)
    : ReportCatalogRepository<ReportKpi>(database.GetCollection<ReportKpi>(CollectionName), "ux_platform_report_kpi_code")
{
    public const string CollectionName = "platform_report_kpis";

    /// <summary>The client's widgets or KPIs that use a KPI (to warn before it is deleted).</summary>
    public async Task<bool> UsedByAsync(string kpiCode, string? clientId, IMongoDatabase database, CancellationToken cancellationToken = default) =>
        await database.GetCollection<ReportDashboard>(ReportDashboardRepository.CollectionName)
            .Find(Builders<ReportDashboard>.Filter.Eq(x => x.IsDeleted, false) & Builders<ReportDashboard>.Filter.Eq(x => x.ClientId, clientId)
                  & Builders<ReportDashboard>.Filter.Eq("widgets.kpi_codes", kpiCode)).AnyAsync(cancellationToken);
}

/// <summary>KPI values per client and day (one per day, the latest wins).</summary>
public sealed class KpiSnapshotRepository(IMongoDatabase database)
    : MongoRepository<KpiSnapshot>(database.GetCollection<KpiSnapshot>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_report_kpi_snapshots";

    private static FilterDefinitionBuilder<KpiSnapshot> F => Builders<KpiSnapshot>.Filter;

    public Task PutAsync(string? clientId, string kpiCode, string day, double value, DateTime at, CancellationToken cancellationToken = default) =>
        Collection.UpdateOneAsync(F.Eq(x => x.ClientId, clientId) & F.Eq(x => x.KpiCode, kpiCode) & F.Eq(x => x.Day, day),
            Builders<KpiSnapshot>.Update.Set(x => x.Value, value).Set(x => x.TakenAt, at).Set(x => x.IsDeleted, false)
                .SetOnInsert(x => x.CreatedAt, at),
            new UpdateOptions { IsUpsert = true }, cancellationToken);

    /// <summary>The latest value kept on or before <paramref name="day"/>.</summary>
    public async Task<KpiSnapshot?> OnOrBeforeAsync(string? clientId, string kpiCode, string day, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.ClientId, clientId) & F.Eq(x => x.KpiCode, kpiCode) & F.Lte(x => x.Day, day))
            .SortByDescending(x => x.Day).FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<KpiSnapshot>> HistoryAsync(string? clientId, string kpiCode, string fromDay, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.ClientId, clientId) & F.Eq(x => x.KpiCode, kpiCode) & F.Gte(x => x.Day, fromDay)).SortBy(x => x.Day).Limit(400).ToListAsync(cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<KpiSnapshot>(
            Builders<KpiSnapshot>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.KpiCode).Ascending(x => x.Day),
            new CreateIndexOptions { Name = "ux_platform_report_kpi_snapshot", Unique = true }), cancellationToken: cancellationToken);
}
